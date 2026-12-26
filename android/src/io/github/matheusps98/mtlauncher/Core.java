package io.github.matheusps98.mtlauncher;

import android.content.Context;
import android.hardware.input.InputManager;
import android.net.wifi.WifiManager;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.PowerManager;
import android.os.SystemClock;
import android.os.VibrationEffect;
import android.os.Vibrator;
import android.provider.Settings;
import android.view.InputDevice;
import android.view.KeyEvent;
import android.view.MotionEvent;

/** O controle e a conversa com o PC. Vivem enquanto a tela estiver aberta ou a notificação estiver ativa. */
final class Core implements Link.Events, InputManager.InputDeviceListener {
    interface Face { void show(); void moved(); }

    private static final int AWAKE = 120000, LINGER = 600000;
    private static Core one;
    static Core of(Context c) { return one == null ? one = new Core(c.getApplicationContext()) : one; }

    final Pad pad = new Pad();
    final Link link;
    Face face; // a tela, quando existe
    boolean focused; // a tela está recebendo os botões
    private final Handler ui = new Handler(Looper.getMainLooper());
    private final InputManager inputs;
    private final WifiManager.MulticastLock hear;
    private final WifiManager.WifiLock fast, steady;
    private final PowerManager.WakeLock cpu, dim;
    private final Runnable rest = this::rest;
    private boolean open, kept, running, shaking;
    private long lit;

    @SuppressWarnings("deprecation") // apagar menos a tela não tem substituto fora de uma janela
    private Core(Context app) {
        String name = Settings.Global.getString(app.getContentResolver(), "device_name");
        if (name == null || name.trim().isEmpty()) name = Build.MODEL;
        link = new Link(app.getSharedPreferences("mt", Context.MODE_PRIVATE), name.length() > 40 ? name.substring(0, 40) : name, this);
        inputs = app.getSystemService(InputManager.class);
        WifiManager wifi = app.getSystemService(WifiManager.class);
        hear = wifi.createMulticastLock("MT Launcher");
        fast = wifi.createWifiLock(Build.VERSION.SDK_INT >= 29 ? WifiManager.WIFI_MODE_FULL_LOW_LATENCY : WifiManager.WIFI_MODE_FULL_HIGH_PERF, "MT Launcher"); // só vale com a tela do aplicativo aberta
        steady = wifi.createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "MT Launcher"); // e esta, fora dela
        PowerManager power = app.getSystemService(PowerManager.class);
        cpu = power.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "MT Launcher:rede");
        dim = power.newWakeLock(PowerManager.SCREEN_DIM_WAKE_LOCK, "MT Launcher:tela");
        hear.setReferenceCounted(false); fast.setReferenceCounted(false); steady.setReferenceCounted(false); cpu.setReferenceCounted(false); dim.setReferenceCounted(false);
    }

    void open(boolean yes) { open = yes; turn(); }
    void keep(boolean yes) { kept = yes; turn(); }
    boolean live() { return running && link.on; } // encerrado, o controle volta a servir ao celular

    private void turn() {
        boolean on = open || kept;
        if (on != running) {
            running = on;
            if (on) {
                inputs.registerInputDeviceListener(this, null);
                find();
                link.start();
            } else {
                inputs.unregisterInputDeviceListener(this);
                pad.clear();
                push();
                link.stop();
                shake(0, 0);
            }
        }
        stay();
        if (Reach.it != null) Reach.it.tune();
    }

    /** Só segura o Wi-Fi e o processador enquanto há um PC, ou por alguns minutos depois que ele some. */
    private void stay() {
        ui.removeCallbacks(rest);
        if (!running) { rest(); return; }
        if (open || link.on) {
            hear.acquire(); fast.acquire(); steady.acquire(); cpu.acquire();
        } else ui.postDelayed(rest, LINGER);
    }

    private void rest() {
        hear.release(); fast.release(); steady.release(); cpu.release(); dim.release();
    }

    // ---- controle

    private void find() {
        pad.device = -1;
        pad.clear();
        for (int id : InputDevice.getDeviceIds()) if (Pad.is(InputDevice.getDevice(id))) { pad.device = id; break; }
        push();
        told();
    }

    InputDevice now() { return pad.device < 0 ? null : InputDevice.getDevice(pad.device); } // -1, no Android, é um teclado interno

    @Override public void onInputDeviceAdded(int id) { if (pad.device < 0) find(); }
    @Override public void onInputDeviceChanged(int id) { if (pad.device < 0 || id == pad.device) find(); }
    @Override public void onInputDeviceRemoved(int id) { if (id == pad.device) find(); }

    /** O evento é de um controle? Se for de outro, passa a valer o que está sendo usado. */
    private boolean ours(InputDevice d) {
        if (!Pad.is(d)) {
            InputDevice now = now(); // alguns controles mandam parte dos botões por um segundo dispositivo
            return d != null && now != null && d.getVendorId() != 0 && d.getVendorId() == now.getVendorId() && d.getProductId() == now.getProductId();
        }
        if (d.getId() != pad.device) {
            pad.clear();
            pad.device = d.getId();
            told();
        }
        return true;
    }

    boolean key(KeyEvent e) {
        if (!ours(e.getDevice()) || !pad.key(e)) return false;
        push();
        return true;
    }

    boolean motion(MotionEvent e) {
        if (!e.isFromSource(InputDevice.SOURCE_JOYSTICK) || e.getAction() != MotionEvent.ACTION_MOVE || !ours(e.getDevice())) return false;
        pad.motion(e);
        push();
        return true;
    }

    void release() { pad.clear(); push(); }

    private void push() {
        link.set(pad.report());
        if (face != null) face.moved();
        long t = SystemClock.elapsedRealtime();
        if (!focused && live() && t - lit > AWAKE / 4) { lit = t; dim.acquire(AWAKE); } // jogando fora do aplicativo, a tela escurece, mas não bloqueia
    }

    // ---- o que vem do PC, em outra linha de execução

    @Override public void changed() { ui.post(this::told); }

    private void told() {
        stay();
        if (face != null) face.show();
        if (Hub.it != null) Hub.it.tell();
        if (Reach.it != null) Reach.it.tune();
    }

    /** O PC repete a cada meio segundo enquanto o jogo quiser vibração; se ele sumir, ela acaba sozinha. */
    @Override public void shake(int big, int small) {
        ui.post(() -> {
            int force = Math.max(big, small);
            InputDevice d = now();
            if (d == null || force == 0 && !shaking) return;
            Vibrator motor = d.getVibrator();
            shaking = force > 0;
            if (shaking) motor.vibrate(VibrationEffect.createOneShot(1000, force)); else motor.cancel();
        });
    }
}
