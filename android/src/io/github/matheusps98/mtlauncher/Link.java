package io.github.matheusps98.mtlauncher;

import android.content.SharedPreferences;
import android.util.Base64;
import java.io.ByteArrayOutputStream;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetSocketAddress;
import java.net.SocketAddress;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.KeyFactory;
import java.security.KeyPair;
import java.security.KeyPairGenerator;
import java.security.MessageDigest;
import java.security.SecureRandom;
import java.security.spec.ECGenParameterSpec;
import java.security.spec.X509EncodedKeySpec;
import java.util.Arrays;
import javax.crypto.Cipher;
import javax.crypto.KeyAgreement;
import javax.crypto.Mac;
import javax.crypto.SecretKeyFactory;
import javax.crypto.spec.GCMParameterSpec;
import javax.crypto.spec.PBEKeySpec;
import javax.crypto.spec.SecretKeySpec;

/** A conversa com o PC: o outro lado de Phone.cs. O PC chama, o celular responde e passa a mandar o controle, com cada comando assinado. */
final class Link {
    interface Events { void changed(); void shake(int big, int small); }

    static final int PORT = 47801;
    private static final byte[] MARK = "MTL1".getBytes(StandardCharsets.US_ASCII);
    private static final int GONE = 6000, WAIT = 8000, AGAIN = 30, DEAF = 1500;

    private final SharedPreferences store;
    private final Events events;
    private final String name;
    private final byte[] me;
    private final Object gate = new Object();
    private DatagramSocket socket;

    // o que a tela mostra
    volatile String pc = "", note = "";
    volatile boolean on, noDriver, pairing, deaf; // deaf: o PC não responde ao mouse e ao teclado

    // entrar com o código
    private boolean away; // a pessoa está digitando um código: não voltar sozinho ao PC de antes
    private String code;
    private long asked;
    private byte[] offer, join, proof, fresh;
    private String offerName = "";

    // conectado
    private byte[] nonce = {}, enter, welcome, next, session;
    private SocketAddress peer;
    private long count, seen, heard;
    private int unheard;
    private byte[] report = new byte[12];
    private int again;

    // mouse e teclado: em ordem e uma vez só. O próximo lote sai quando o PC confirma este
    private final java.util.ArrayDeque<byte[]> hands = new java.util.ArrayDeque<>();
    private int slideX, slideY, wheel;
    private byte[] batch;
    private long batches, made, went;

    Link(SharedPreferences store, String name, Events events) {
        this.store = store;
        this.events = events;
        this.name = name;
        if (!store.contains("me")) store.edit().putString("me", hex(random(8))).apply();
        me = bytes(store.getString("me", ""));
        pc = store.getString("last", "");
    }

    void start() {
        synchronized (gate) {
            if (socket != null) return;
            try {
                socket = new DatagramSocket(null);
                socket.setReuseAddress(true);
                socket.bind(new InetSocketAddress(PORT));
            } catch (java.io.IOException e) {
                socket = null;
                note = "Outro aplicativo está usando a rede do MT Launcher. Feche-o e abra este de novo.";
                events.changed();
                return;
            }
            DatagramSocket s = socket;
            new Thread(() -> hear(s), "ouvir").start();
            Thread t = new Thread(() -> talk(s), "mandar");
            t.setPriority(Thread.MAX_PRIORITY);
            t.start();
            Thread h = new Thread(() -> type(s), "digitar");
            h.setPriority(Thread.MAX_PRIORITY);
            h.start();
        }
    }

    /** Solta tudo no PC e fecha a rede. */
    void stop() {
        DatagramSocket s;
        synchronized (gate) {
            s = socket;
            socket = null;
            gate.notifyAll();
        }
        if (s != null) new Thread(() -> { try { Thread.sleep(60); } catch (InterruptedException e) { } s.close(); }).start(); // dá tempo de sair o "tudo solto"
    }

    void set(byte[] now) {
        synchronized (gate) {
            if (Arrays.equals(now, report)) return;
            report = now;
            again = 4; // repete logo em seguida: um pacote perdido não deixa um botão preso
            gate.notifyAll();
        }
    }

    /** Um clique, um texto ou uma tecla, depois do movimento que veio antes. */
    void hand(byte[] what) {
        synchronized (gate) {
            if (!on) return;
            settle();
            hands.add(what);
            gate.notifyAll();
        }
    }

    /** Movimento e rolagem se somam enquanto o lote anterior não volta. */
    void slide(int x, int y, int turn) {
        synchronized (gate) {
            if (!on) return;
            slideX += x;
            slideY += y;
            wheel += turn;
            gate.notifyAll();
        }
    }

    void pair(String typed) {
        synchronized (gate) {
            code = typed;
            away = false;
            asked = now();
            join = null;
            pairing = true;
            note = "";
        }
        events.changed();
    }

    /** Larga o PC atual, até a pessoa digitar um código ou desistir. */
    void leave(boolean away) {
        synchronized (gate) {
            this.away = away;
            if (away) { on = false; session = null; }
        }
    }

    // ---- mandar

    private void talk(DatagramSocket s) {
        while (true) {
            byte[] out = null;
            SocketAddress to = null;
            boolean news = false;
            synchronized (gate) {
                if (socket != s && again == 0) return;
                try {
                    if (again == 0) gate.wait(on && !Arrays.equals(report, new byte[12]) ? 40 : 250);
                    else if (again < 4) gate.wait(12);
                } catch (InterruptedException e) { return; }
                if (again > 0) again--;
                if (on && now() - heard > GONE) { on = false; session = null; news = true; events.shake(0, 0); }
                if (code != null && now() - asked > WAIT) { quit(join == null ? "Nenhum PC mostrando o código nesta rede. Confira se o celular e o PC estão na mesma rede e se o código ainda está na tela do PC." : "O PC não respondeu. Gere outro código e tente de novo."); news = true; }
                if (session != null) {
                    out = signed('I', ++count, report);
                    to = peer;
                } else again = 0;
            }
            if (out != null) try { s.send(new DatagramPacket(out, out.length, to)); } catch (java.io.IOException | IllegalArgumentException e) { if (s.isClosed()) return; }
            if (news) events.changed();
        }
    }

    private void settle() {
        if (slideX != 0 || slideY != 0) hands.add(ByteBuffer.allocate(5).put((byte) 1).putShort(fit(slideX)).putShort(fit(slideY)).array());
        if (wheel != 0) hands.add(ByteBuffer.allocate(3).put((byte) 3).putShort(fit(wheel)).array());
        slideX = slideY = wheel = 0;
    }

    private static short fit(int v) { return (short) Math.max(-32768, Math.min(32767, v)); }

    private void type(DatagramSocket s) {
        while (true) {
            byte[] out;
            SocketAddress to;
            boolean news = false;
            synchronized (gate) {
                if (socket != s) return;
                boolean idle = batch == null && hands.isEmpty() && slideX == 0 && slideY == 0 && wheel == 0;
                long rest = batch == null ? 0 : AGAIN - (now() - went);
                try { if (idle) gate.wait(); else if (rest > 0) gate.wait(rest); } catch (InterruptedException e) { return; }
                if (socket != s) return;
                if (!on || session == null) { hands.clear(); batch = null; slideX = slideY = wheel = 0; continue; } // o que não chegou não aparece depois, em outro lugar
                if (batch != null && now() - went < AGAIN) continue;
                if (batch != null && now() - made > DEAF) { hands.clear(); batch = null; news = !deaf; deaf = true; }
                if (batch == null) {
                    settle();
                    ByteArrayOutputStream all = new ByteArrayOutputStream();
                    while (!hands.isEmpty() && all.size() + hands.peek().length < 1000) { byte[] h = hands.poll(); all.write(h, 0, h.length); }
                    if (all.size() > 0) try { batch = sealed(++batches, all.toByteArray()); } catch (GeneralSecurityException e) { continue; }
                    made = now();
                }
                went = now();
                out = batch;
                to = peer;
            }
            if (out != null) try { s.send(new DatagramPacket(out, out.length, to)); } catch (java.io.IOException | IllegalArgumentException e) { if (s.isClosed()) return; }
            if (news) events.changed();
        }
    }

    /** Cifrado, porque aqui passam senhas. O número do lote nunca se repete na mesma conexão. */
    private byte[] sealed(long n, byte[] plain) throws GeneralSecurityException {
        byte[] head = cat(MARK, new byte[] {'T'}, ByteBuffer.allocate(8).putLong(n).array());
        Cipher c = Cipher.getInstance("AES/GCM/NoPadding");
        c.init(Cipher.ENCRYPT_MODE, new SecretKeySpec(mac(session, new byte[] {'x'}), "AES"), new GCMParameterSpec(128, ByteBuffer.allocate(12).putInt(0).putLong(n).array()));
        c.updateAAD(head);
        return cat(head, c.doFinal(plain));
    }

    // ---- ouvir

    private void hear(DatagramSocket s) {
        byte[] box = new byte[512];
        while (true) {
            DatagramPacket in = new DatagramPacket(box, box.length);
            try {
                s.receive(in);
                byte[] p = Arrays.copyOf(box, in.getLength()), out;
                boolean was = on, lack = noDriver, dumb = deaf;
                String said = note;
                synchronized (gate) { out = answer(p, in.getSocketAddress()); }
                if (out != null) s.send(new DatagramPacket(out, out.length, in.getSocketAddress()));
                if (was != on || lack != noDriver || dumb != deaf || !said.equals(note)) events.changed();
            } catch (java.io.IOException e) {
                if (s.isClosed()) return;
            } catch (GeneralSecurityException | RuntimeException e) {
                // pacote torto ou de outro programa: ignora
            }
        }
    }

    private byte[] answer(byte[] p, SocketAddress from) throws GeneralSecurityException {
        if (p.length < 6 || !Arrays.equals(Arrays.copyOf(p, 4), MARK)) return null;
        switch (p[4]) {
            case 'H': return p[29] == 1 ? ask(p) : code == null && !away ? enter(p) : null;

            case 'N':
                if (code == null || join == null) return null;
                quit(p[5] > 0 ? "Código errado. Confira na tela do PC: restam " + p[5] + " tentativas." : "Foram 5 códigos errados. Gere outro no PC.");
                return null;

            case 'A':
                if (code == null || join == null || !MessageDigest.isEqual(Arrays.copyOfRange(p, 5, p.length), proof)) return null;
                store.edit().putString("pc:" + hex(Arrays.copyOfRange(offer, 5, 13)), Base64.encodeToString(fresh, Base64.NO_WRAP)).apply();
                pc = offerName;
                session = enter = null;
                on = false;
                quit("");
                unheard = 0;
                return null;

            case 'O':
                if (welcome == null || !MessageDigest.isEqual(Arrays.copyOfRange(p, 5, p.length), welcome)) return null;
                welcome = null;
                session = next;
                peer = from;
                count = seen = unheard = 0;
                batches = 0;
                batch = null;
                deaf = false;
                heard = now();
                on = true;
                note = "";
                store.edit().putString("last", pc).apply();
                return null;

            case 'R':
                if (session == null || batch == null || p.length != 29 || !from.equals(peer) || ByteBuffer.wrap(p).getLong(5) != batches
                    || !MessageDigest.isEqual(Arrays.copyOfRange(p, 13, 29), Arrays.copyOf(mac(session, Arrays.copyOf(p, 13)), 16))) return null;
                heard = now();
                batch = null;
                deaf = false;
                gate.notifyAll();
                return null;

            case 'K':
                if (session == null || p.length != 32 || !from.equals(peer)) return null;
                byte[] body = Arrays.copyOf(p, 16);
                long n = ByteBuffer.wrap(p).getLong(5);
                if (n <= seen || !MessageDigest.isEqual(Arrays.copyOfRange(p, 16, 32), Arrays.copyOf(mac(session, body), 16))) return null;
                seen = n;
                heard = now();
                noDriver = p[13] == 1;
                events.shake(p[14] & 255, p[15] & 255);
                return null;
        }
        return null;
    }

    /** Um PC conhecido chamou: responde com a chave que os dois guardaram. */
    private byte[] enter(byte[] p) throws GeneralSecurityException {
        String kept = store.getString("pc:" + hex(Arrays.copyOfRange(p, 5, 13)), null);
        if (kept == null || on && now() - heard < GONE / 2) return null; // já está com outro PC
        byte[] key = Base64.decode(kept, Base64.NO_WRAP), theirs = Arrays.copyOfRange(p, 13, 29);
        if (!Arrays.equals(theirs, nonce) || enter == null) {
            nonce = theirs;
            byte[] both = cat(theirs, random(16));
            enter = cat(MARK, new byte[] {'C'}, me, Arrays.copyOfRange(both, 16, 32), Arrays.copyOf(sign(key, 'c', both), 16));
            welcome = Arrays.copyOf(sign(key, 'o', both), 16);
            next = sign(key, 's', both);
        }
        pc = nameOf(p);
        if (++unheard == 5) note = "O PC chama, mas não aceita este celular. Se continuar assim, conecte de novo com um código.";
        return enter;
    }

    /** Um PC está mostrando um código: se a pessoa digitou um, pede para entrar. */
    private byte[] ask(byte[] p) throws GeneralSecurityException {
        if (code == null) return null;
        if (join != null && Arrays.equals(p, offer)) return join;
        int n = p[30] & 255;
        KeyPairGenerator maker = KeyPairGenerator.getInstance("EC");
        maker.initialize(new ECGenParameterSpec("secp256r1"));
        KeyPair mine = maker.generateKeyPair();
        KeyAgreement deal = KeyAgreement.getInstance("ECDH");
        deal.init(mine.getPrivate());
        deal.doPhase(KeyFactory.getInstance("EC").generatePublic(new X509EncodedKeySpec(Arrays.copyOfRange(p, 31 + n, p.length))), true);
        byte[] called = name.getBytes(StandardCharsets.UTF_8);
        byte[] end = cat(new byte[] {(byte) called.length}, called, mine.getPublic().getEncoded());
        byte[] talk = MessageDigest.getInstance("SHA-256").digest(cat(p, me, end));
        byte[] slow = SecretKeyFactory.getInstance("PBKDF2WithHmacSHA256").generateSecret(new PBEKeySpec(code.toCharArray(), talk, 100000, 256)).getEncoded();
        byte[] secret = mac(slow, deal.generateSecret());
        offer = p;
        offerName = nameOf(p);
        proof = sign(secret, 'a', talk);
        fresh = sign(secret, 'k', talk);
        asked = now();
        return join = cat(MARK, new byte[] {'J'}, me, sign(secret, 'j', talk), end);
    }

    private void quit(String why) {
        code = null;
        join = null;
        pairing = false;
        note = why;
    }

    private static String nameOf(byte[] p) { return new String(p, 31, p[30] & 255, StandardCharsets.UTF_8); }

    private byte[] signed(char what, long n, byte[] body) {
        byte[] all = cat(MARK, new byte[] {(byte) what}, ByteBuffer.allocate(8).putLong(n).array(), body);
        try { return cat(all, Arrays.copyOf(mac(session, all), 16)); } catch (GeneralSecurityException e) { throw new IllegalStateException(e); }
    }

    private static byte[] sign(byte[] key, char what, byte[] body) throws GeneralSecurityException { return mac(key, cat(new byte[] {(byte) what}, body)); }

    private static byte[] mac(byte[] key, byte[] body) throws GeneralSecurityException {
        Mac m = Mac.getInstance("HmacSHA256");
        m.init(new SecretKeySpec(key, "HmacSHA256"));
        return m.doFinal(body);
    }

    private static byte[] cat(byte[]... parts) {
        ByteArrayOutputStream all = new ByteArrayOutputStream();
        for (byte[] part : parts) all.write(part, 0, part.length);
        return all.toByteArray();
    }

    private static byte[] random(int n) { byte[] b = new byte[n]; new SecureRandom().nextBytes(b); return b; }
    private static long now() { return android.os.SystemClock.elapsedRealtime(); }
    private static String hex(byte[] b) { StringBuilder s = new StringBuilder(); for (byte x : b) s.append(String.format("%02x", x)); return s.toString(); }
    private static byte[] bytes(String s) { byte[] b = new byte[s.length() / 2]; for (int i = 0; i < b.length; i++) b[i] = (byte) Integer.parseInt(s.substring(2 * i, 2 * i + 2), 16); return b; }
}
