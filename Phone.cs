using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

/// Recebe pela rede da casa o controle ligado ao celular e o entrega aos jogos por um controle virtual.
/// É o PC que chama e o celular que responde: assim o firewall do Windows não precisa de nenhuma porta aberta.
/// A primeira vez pede um código. Dele e de uma troca de chaves sai uma chave que só os dois têm: ela assina cada comando e cifra o que é digitado.
sealed class Phone : IDisposable
{
    public const int Port = 47801; // onde o aplicativo do celular escuta
    const int Quiet = 1500, Gone = 6000, Tries = 5, CodeMs = 180000;
    const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // sem as que se confundem

    readonly List<PhoneLink> links;
    readonly Action<List<PhoneLink>> save;
    readonly Action changed;
    readonly byte[] pc;
    readonly AutoResetEvent wake = new(false);
    readonly object gate = new();
    volatile bool stop;

    // código na tela
    string code = "", note = "";
    long codeUntil;
    int wrong;
    ECDiffieHellman? pair;
    byte[] join = [], answer = []; // o celular repete o pedido até ouvir a resposta: a mesma pergunta recebe a mesma resposta

    // celular conectado
    byte[] nonce = RandomNumberGenerator.GetBytes(16), session = [], open = [], opened = [];
    EndPoint? peer;
    PhoneLink? on;
    VirtualPad? pad;
    bool failed; // o controle virtual não pôde ser criado
    ulong seen, sent, typed; // typed: último lote do mouse e do teclado que valeu
    internal Action<byte[]> Act = Hands.Do;
    long heard, beat;
    bool idle;
    (byte Big, byte Small) shake; // vibração que o jogo pediu
    readonly Socket socket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { EnableBroadcast = true };

    /// save recebe uma cópia da lista: a original muda na linha de execução da rede.
    public Phone(IEnumerable<PhoneLink> links, string id, Action<List<PhoneLink>> save, Action changed, bool listen = true)
    {
        (this.links, this.save, this.changed, pc) = ([.. links], save, changed, Convert.FromHexString(id));
        if (listen) new Thread(Run) { IsBackground = true, Name = "celular", Priority = ThreadPriority.AboveNormal }.Start();
    }

    internal string? Works { get { lock (gate) return pad != null ? "" : failed ? note : null; } } // null: ainda preparando
    internal string Code { get { lock (gate) return code; } }
    public object View() { lock (gate) return new { driver = VirtualPad.Installed, code, note, on = on?.Name ?? "", known = links.Select(l => new { l.Id, l.Name }) }; }

    /// Mostra um código novo, que vale por 3 minutos e 5 tentativas.
    public void Pair()
    {
        lock (gate)
        {
            End();
            code = RandomNumberGenerator.GetString(Letters, 8);
            (note, wrong, codeUntil, join) = ("", 0, Environment.TickCount64 + CodeMs, []);
            pair?.Dispose();
            pair = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        }
        wake.Set();
    }

    public void Cancel() { lock (gate) StopPairing(""); }

    public void Forget(string id)
    {
        lock (gate)
        {
            links.RemoveAll(l => l.Id == id);
            if (on?.Id == id) End();
            save([.. links]);
        }
    }

    public void Dispose()
    {
        stop = true;
        wake.Set();
        lock (gate) End();
    }

    void StopPairing(string why)
    {
        (code, note) = ("", why);
        pair?.Dispose();
        pair = null;
    }

    void End()
    {
        if (peer != null) Hands.Free();
        pad?.Dispose();
        (pad, peer, on, session, opened, shake, failed) = (null, null, null, [], [], default, false);
        nonce = RandomNumberGenerator.GetBytes(16);
    }

    void Run()
    {
        if (OperatingSystem.IsWindows()) socket.IOControl(unchecked((int)0x9800000C), [0, 0, 0, 0], null); // sem isto, um celular desligado derruba a escuta
        var box = new byte[65536]; // um pacote maior que o espaço daria erro
        long hello = 0;
        while (!stop)
        {
            bool busy;
            var news = false;
            lock (gate) busy = pair != null || links.Count > 0;
            if (!busy) { wake.WaitOne(); hello = 0; continue; }
            var now = Environment.TickCount64;
            try
            {
                lock (gate)
                {
                    if (pair != null && now > codeUntil) { StopPairing("O código venceu. Gere outro."); news = true; }
                    if (peer != null && now - heard > Gone) { End(); news = true; }
                    if (peer != null)
                    {
                        if (now - heard > Quiet && !idle) { idle = pad?.Set(default) ?? true; Hands.Free(); } // a rede parou com um botão apertado
                        if (now >= beat) { beat = now + 500; Beat(); }
                    }
                    else if (now >= hello)
                    {
                        hello = now + (pair != null ? 1000 : 2500);
                        var call = Hello();
                        foreach (var to in Everyone()) try { socket.SendTo(call, to); } catch (SocketException) { } // uma placa sem rede não impede as outras
                    }
                }
                if (news) changed();
                if (socket.LocalEndPoint == null || !socket.Poll(peer != null ? 50000 : 200000, SelectMode.SelectRead)) { if (socket.LocalEndPoint == null) wake.WaitOne(1000); continue; }
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                var n = socket.ReceiveFrom(box, ref from);
                byte[]? reply;
                lock (gate) (reply, news) = Hear(box.AsSpan(0, n), from);
                if (reply != null) socket.SendTo(reply, from);
                if (news) { hello = 0; changed(); }
            }
            catch (SocketException) { wake.WaitOne(500); }
        }
    }

    /// Sinal de vida, com a vibração. Quem chama segura a trava.
    void Beat() => socket.SendTo(Signed('K', ++sent, [(byte)(failed ? 1 : 0), shake.Big, shake.Small]), peer!);

    void Shake(byte big, byte small)
    {
        lock (gate)
        {
            if (peer == null) return;
            shake = (big, small);
            try { Beat(); } catch (SocketException) { } // o próximo sinal de vida leva de novo
        }
    }

    /// O pedido que chegou, a resposta e se algo mudou na tela. O que não confere é ignorado, sem resposta.
    internal (byte[]? Reply, bool News) Hear(ReadOnlySpan<byte> p, EndPoint from)
    {
        try { return Answer(p, from); }
        catch (Exception) { return default; } // qualquer um na rede pode mandar qualquer coisa: nada disso pode fechar o launcher
    }

    (byte[]? Reply, bool News) Answer(ReadOnlySpan<byte> p, EndPoint from)
    {
        if (p.Length < 5 || !p[..4].SequenceEqual("MTL1"u8)) return default;
        byte[] shared;
        switch ((char)p[4])
        {
            case 'I': Take(p, from); return default;
            case 'T': return (Type(p, from), false);

            case 'C' when p.Length == 45:
                if (p.SequenceEqual(opened)) return (open, false);
                var who = Convert.ToHexString(p.Slice(5, 8));
                if (peer != null || pair != null || links.Find(l => l.Id == who) is not { } link) return default;
                var key = ProtectedData.Unprotect(Convert.FromBase64String(link.Key), null, DataProtectionScope.CurrentUser);
                byte[] both = [.. nonce, .. p.Slice(13, 16)];
                if (!Same(p[29..], Sign(key, 'c', both))) return default;
                (opened, open, session) = (p.ToArray(), [.. "MTL1O"u8, .. Sign(key, 'o', both).AsSpan(0, 16)], Sign(key, 's', both));
                (peer, on, seen, sent, typed, heard, idle, beat, note) = (from, link, 0, 0, 0, Environment.TickCount64, false, 0, "");
                var mine = session;
                Task.Run(() => Plug(mine));
                return (open, true);

            case 'J' when p.Length > 46 && p.Length > 46 + p[45] && (pair != null || p.SequenceEqual(join)):
                if (p.SequenceEqual(join)) return (answer, false);
                var talk = SHA256.HashData([.. Hello(), .. p.Slice(5, 8), .. p[45..]]);
                using (var other = ECDiffieHellman.Create())
                {
                    other.ImportSubjectPublicKeyInfo(p[(46 + p[45])..], out _);
                    shared = pair!.DeriveRawSecretAgreement(other.PublicKey);
                }
                join = p.ToArray();
                var secret = HMACSHA256.HashData(Rfc2898DeriveBytes.Pbkdf2(code, talk, 100000, HashAlgorithmName.SHA256, 32), shared);
                if (!Same(p.Slice(13, 32), Sign(secret, 'j', talk)))
                {
                    answer = [.. "MTL1N"u8, (byte)(Tries - ++wrong)];
                    if (wrong >= Tries) StopPairing("Foram 5 códigos errados. Gere outro.");
                    return (answer, wrong >= Tries);
                }
                answer = [.. "MTL1A"u8, .. Sign(secret, 'a', talk)];
                var id = Convert.ToHexString(p.Slice(5, 8));
                links.RemoveAll(l => l.Id == id);
                links.Add(new PhoneLink { Id = id, Name = Encoding.UTF8.GetString(p.Slice(46, p[45])), Key = Convert.ToBase64String(ProtectedData.Protect(Sign(secret, 'k', talk), null, DataProtectionScope.CurrentUser)) });
                StopPairing("");
                save([.. links]);
                return (answer, true);
        }
        return default;
    }

    /// Cria o controle virtual sem parar a conversa com o celular.
    void Plug(byte[] mine)
    {
        VirtualPad? made = null;
        var why = "";
        try { made = new VirtualPad(Shake); } catch (InvalidOperationException e) { why = e.Message; }
        lock (gate)
        {
            if (session != mine) { made?.Dispose(); return; } // o celular saiu nesse meio-tempo
            (pad, note, failed) = (made, why, made == null);
        }
        if (made == null) changed();
    }

    /// Um comando do controle. Só vale do celular conectado, assinado e mais novo que o último.
    internal bool Take(ReadOnlySpan<byte> p, EndPoint from)
    {
        if (p.Length != 41 || peer == null || !from.Equals(peer)) return false;
        var count = BinaryPrimitives.ReadUInt64BigEndian(p[5..]);
        if (count <= seen || !Same(p[25..], HMACSHA256.HashData(session, p[..25]))) return false;
        (seen, heard, idle) = (count, Environment.TickCount64, false);
        pad?.Set(Read(p[13..25])); // se o driver perder este, o celular repete em seguida
        return true;
    }

    /// Um lote do touchpad e do teclado, cifrado. O celular repete até ouvir a resposta e só então manda o próximo: nada se perde nem entra duas vezes.
    byte[]? Type(ReadOnlySpan<byte> p, EndPoint from)
    {
        if (p.Length <= 29 || peer == null || !from.Equals(peer)) return null;
        var count = BinaryPrimitives.ReadUInt64BigEndian(p[5..]);
        if (count < typed) return null;
        var plain = new byte[p.Length - 29];
        using (var box = new AesGcm(Sign(session, 'x', []), 16)) box.Decrypt([0, 0, 0, 0, .. p.Slice(5, 8)], p[13..^16], p[^16..], plain, p[..13]);
        if (count > typed) { Act(plain); typed = count; }
        (heard, idle) = (Environment.TickCount64, false);
        return Signed('R', count, []);
    }

    /// "Estou aqui": quem já conhece este PC responde, e quem tem o código pode pedir para entrar.
    internal byte[] Hello()
    {
        var name = Encoding.UTF8.GetBytes(Environment.MachineName);
        return [.. "MTL1H"u8, .. pc, .. nonce, (byte)(pair != null ? 1 : 0), (byte)name.Length, .. name, .. pair?.ExportSubjectPublicKeyInfo() ?? []];
    }

    byte[] Signed(char what, ulong count, ReadOnlySpan<byte> body)
    {
        var at = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(at, count);
        byte[] all = [.. "MTL1"u8, (byte)what, .. at, .. body];
        return [.. all, .. HMACSHA256.HashData(session, all).AsSpan(0, 16)];
    }

    static byte[] Sign(byte[] key, char what, byte[] body) => HMACSHA256.HashData(key, (byte[])[(byte)what, .. body]);

    /// O celular pode mandar só o começo da assinatura; comparar leva sempre o mesmo tempo.
    static bool Same(ReadOnlySpan<byte> got, ReadOnlySpan<byte> right) => got.Length >= 16 && got.Length <= right.Length && CryptographicOperations.FixedTimeEquals(got, right[..got.Length]);

    static VirtualPad.Report Read(ReadOnlySpan<byte> p) => new(BinaryPrimitives.ReadUInt16BigEndian(p), p[2], p[3],
        BinaryPrimitives.ReadInt16BigEndian(p[4..]), BinaryPrimitives.ReadInt16BigEndian(p[6..]), BinaryPrimitives.ReadInt16BigEndian(p[8..]), BinaryPrimitives.ReadInt16BigEndian(p[10..]));

    /// O endereço de "todos" em cada rede ligada: o geral sairia só pela placa principal, que pode ser uma virtual.
    static IEnumerable<IPEndPoint> Everyone() =>
        from n in NetworkInterface.GetAllNetworkInterfaces()
        where n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
        from a in n.GetIPProperties().UnicastAddresses
        where a.Address.AddressFamily == AddressFamily.InterNetwork && a.PrefixLength is > 0 and < 31
        select new IPEndPoint(new IPAddress(MemoryMarshal.Read<uint>(a.Address.GetAddressBytes()) | ~MemoryMarshal.Read<uint>(a.IPv4Mask.GetAddressBytes())), Port);
}

/// Um celular que já entrou com o código. A chave fica cifrada pela conta do Windows.
class PhoneLink
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Key { get; set; } = "";
}
