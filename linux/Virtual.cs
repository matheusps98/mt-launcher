using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

/// Um aparelho de entrada criado pelo uinput do Linux: para os jogos, é um de verdade, ligado por cabo.
sealed unsafe class Virtual : IDisposable
{
    const string Door = "/dev/uinput";
    [DllImport("libc")] static extern int open(string path, int how);
    [DllImport("libc")] static extern int close(int f);
    [DllImport("libc")] static extern int access(string path, int how);
    [DllImport("libc")] static extern nint write(int f, void* data, nint size);
    [DllImport("libc")] static extern nint read(int f, void* data, nint size);
    [DllImport("libc")] static extern int ioctl(int f, nuint what, nint value);
    [DllImport("libc")] static extern int poll(Watch* all, nuint count, int ms);

    [StructLayout(LayoutKind.Sequential)] struct Watch { public int File; public short Want, Got; }
    [StructLayout(LayoutKind.Sequential)] internal struct Event { public long Sec, Micro; public ushort Type, Code; public int Value; }
    [StructLayout(LayoutKind.Sequential)] internal struct Setup { public ushort Bus, Vendor, Product, Version; public fixed byte Name[80]; public int Effects; }
    [StructLayout(LayoutKind.Sequential)] internal struct Axis { public ushort Code; public int Value, Min, Max, Fuzz, Flat, Step; }
    /// struct uinput_ff_upload: dela só interessam o número do efeito, a duração e a força dos dois motores.
    [StructLayout(LayoutKind.Explicit, Size = 104)] internal struct Upload { [FieldOffset(0)] public int Ask; [FieldOffset(4)] public int Result; [FieldOffset(8)] public ushort Kind; [FieldOffset(10)] public short Id; [FieldOffset(18)] public ushort Length; [FieldOffset(24)] public ushort Big; [FieldOffset(26)] public ushort Small; }
    [StructLayout(LayoutKind.Sequential)] internal struct Erase { public int Ask, Result, Id; }

    public const ushort Key = 1, Rel = 2, Abs = 3, Force = 0x15;
    const nuint Create = 0x5501, Destroy = 0x5502, SetSetup = 0x405C5503, SetAxis = 0x401C5504, EvBit = 0x40045564, KeyBit = 0x40045565, RelBit = 0x40045566, AbsBit = 0x40045567, ForceBit = 0x4004556B,
        BeginUpload = 0xC06855C8, EndUpload = 0x406855C9, BeginErase = 0xC00C55CA, EndErase = 0x400C55CB;

    public static bool Allowed => OperatingSystem.IsLinux() && access(Door, 2) == 0;

    readonly int file;
    readonly Lock gate = new();
    readonly Dictionary<int, (byte Big, byte Small, int Ms)> effects = [];
    bool gone;

    /// rumble recebe a força dos dois motores, de 0 a 255, sempre que o jogo a muda.
    public Virtual(string name, (ushort Vendor, ushort Product, ushort Version) id, IEnumerable<ushort> keys, ushort[] rels, (ushort Code, int Min, int Max)[] axes, Action<byte, byte>? rumble = null)
    {
        file = Allowed ? open(Door, 2 | 0x800 | 0x80000) : -1; // leitura e escrita, sem esperar, e sem passar para os programas abertos daqui
        if (file < 0) throw new InvalidOperationException("O sistema não deixou criar o controle virtual.");
        var ok = true;
        void Do(nuint what, nint value) => ok &= ioctl(file, what, value) >= 0;
        Do(EvBit, Key);
        foreach (var k in keys) Do(KeyBit, k);
        if (rels.Length > 0) Do(EvBit, Rel);
        foreach (var r in rels) Do(RelBit, r);
        if (axes.Length > 0) Do(EvBit, Abs);
        foreach (var (code, min, max) in axes) { Do(AbsBit, code); var a = new Axis { Code = code, Min = min, Max = max }; Do(SetAxis, (nint)(&a)); }
        if (rumble != null) { Do(EvBit, Force); Do(ForceBit, 0x50); }
        var s = new Setup { Bus = 3, Vendor = id.Vendor, Product = id.Product, Version = id.Version, Effects = rumble != null ? 16 : 0 };
        Encoding.ASCII.GetBytes(name, new Span<byte>(s.Name, 79));
        Do(SetSetup, (nint)(&s));
        Do(Create, 0);
        if (!ok) { close(file); throw new InvalidOperationException("O sistema recusou o controle virtual."); }
        if (rumble != null) new Thread(() => Listen(rumble)) { IsBackground = true, Name = "vibração" }.Start();
    }

    /// Manda tudo como uma coisa só: o jogo não vê metade de um movimento.
    public bool Send(params ReadOnlySpan<(ushort Type, ushort Code, int Value)> all)
    {
        var box = stackalloc Event[all.Length + 1]; // o último, zerado, é o que fecha o pacote
        for (var i = 0; i < all.Length; i++) box[i] = new() { Type = all[i].Type, Code = all[i].Code, Value = all[i].Value };
        box[all.Length] = default;
        var size = (all.Length + 1) * sizeof(Event);
        lock (gate) return !gone && write(file, box, size) == size;
    }

    void Listen(Action<byte, byte> rumble)
    {
        using var off = new Timer(_ => rumble(0, 0));
        while (true)
        {
            var w = new Watch { File = file, Want = 1 };
            var news = poll(&w, 1, 250);
            lock (gate) if (gone) { close(file); return; }
            Event e;
            while (news > 0 && read(file, &e, sizeof(Event)) == sizeof(Event))
                if (e is { Type: 0x101, Code: 1 }) // o jogo guarda um efeito
                {
                    var u = new Upload { Ask = e.Value };
                    if (ioctl(file, BeginUpload, (nint)(&u)) < 0) continue;
                    effects[u.Id] = ((byte)(u.Big >> 8), (byte)(u.Small >> 8), u.Length);
                    u.Result = 0;
                    ioctl(file, EndUpload, (nint)(&u));
                }
                else if (e is { Type: 0x101, Code: 2 })
                {
                    var x = new Erase { Ask = e.Value };
                    if (ioctl(file, BeginErase, (nint)(&x)) < 0) continue;
                    effects.Remove(x.Id);
                    x.Result = 0;
                    ioctl(file, EndErase, (nint)(&x));
                }
                else if (e.Type == Force && effects.TryGetValue(e.Code, out var fx))
                {
                    if (e.Value == 0) { rumble(0, 0); continue; }
                    rumble(fx.Big, fx.Small);
                    off.Change(fx.Ms == 0 ? Timeout.Infinite : (int)Math.Min((long)fx.Ms * e.Value, 60000), Timeout.Infinite);
                }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (gone) return;
            gone = true;
            ioctl(file, Destroy, 0); // quem fecha o arquivo é o Listen, que pode estar lendo dele
        }
    }
}

/// O controle do celular. Tem o mesmo nome e os mesmos comandos do que existe no Windows, porque o Phone.cs é o mesmo.
sealed class VirtualPad(Action<byte, byte> rumble) : IDisposable
{
    public record struct Report(ushort Buttons, byte LT, byte RT, short LX, short LY, short RX, short RY);

    static readonly (int Bit, ushort Key)[] Keys = [(0x1000, 0x130), (0x2000, 0x131), (0x4000, 0x133), (0x8000, 0x134), (0x100, 0x136), (0x200, 0x137), (0x20, 0x13A), (0x10, 0x13B), (0x400, 0x13C), (0x40, 0x13D), (0x80, 0x13E)];
    // o mesmo que o Linux mostra para um controle de Xbox 360 com fio: é o que todo jogo já conhece
    readonly Virtual made = new("Microsoft X-Box 360 pad", (0x045E, 0x028E, 0x0114), Keys.Select(k => k.Key), [],
        [(0, -32768, 32767), (1, -32768, 32767), (3, -32768, 32767), (4, -32768, 32767), (2, 0, 255), (5, 0, 255), (0x10, -1, 1), (0x11, -1, 1)], rumble);
    readonly bool ready = Hands.Ready();

    public static bool Installed => Virtual.Allowed;

    public static (ushort Type, ushort Code, int Value)[] Read(Report r)
    {
        int On(int bit) => (r.Buttons & bit) != 0 ? 1 : 0;
        return [.. Keys.Select(k => (Virtual.Key, k.Key, On(k.Bit))),
            (Virtual.Abs, 0, r.LX), (Virtual.Abs, 1, ~r.LY), (Virtual.Abs, 3, r.RX), (Virtual.Abs, 4, ~r.RY), (Virtual.Abs, 2, r.LT), (Virtual.Abs, 5, r.RT), // no Linux, para cima é negativo
            (Virtual.Abs, 0x10, On(8) - On(4)), (Virtual.Abs, 0x11, On(2) - On(1))];
    }

    public bool Set(Report report) => made.Send(Read(report));
    public void Dispose() => made.Dispose();
}

/// O touchpad e o teclado do celular. No Linux só existem teclas, e não letras: o texto sai pelas teclas de um teclado brasileiro, o mesmo que a sessão usa.
static class Hands
{
    const ushort Shift = 42;
    static readonly Lazy<Virtual> mouse = new(() => new("MT OS mouse", (0x4D54, 1, 1), [0x110, 0x111], [0, 1, 8, 11], []));
    static readonly Lazy<Virtual> board = new(() => new("MT OS teclado", (0x4D54, 2, 1), Enumerable.Range(1, 127).Select(k => (ushort)k), [], []));
    static uint held;
    static int wheel;

    /// A tecla Windows do celular: vai ao launcher ou volta ao jogo, para quem está sem controle.
    public static Action Home = () => { };

    // Backspace, Tab, Enter, Esc, setas, Delete e Windows, pelos números que o aplicativo manda
    static readonly Dictionary<byte, ushort> Keys = new() { [0x08] = 14, [0x09] = 15, [0x0D] = 28, [0x1B] = 1, [0x25] = 105, [0x26] = 103, [0x27] = 106, [0x28] = 108, [0x2E] = 111, [0x5B] = 125 };
    const ushort Windows = 125;

    static readonly Dictionary<char, (ushort Key, bool Shift)[]> Letters = Layout();

    static Dictionary<char, (ushort, bool)[]> Layout()
    {
        Dictionary<char, (ushort, bool)[]> all = new() { [' '] = [(57, false)] };
        void Row(int first, string plain, string shifted) { for (var i = 0; i < plain.Length; i++) { all[plain[i]] = [((ushort)(first + i), false)]; if (shifted[i] != ' ') all[shifted[i]] = [((ushort)(first + i), true)]; } }
        Row(2, "1234567890-=", "!@#$% &*()_+");
        Row(16, "qwertyuiop", "QWERTYUIOP");
        Row(30, "asdfghjklç", "ASDFGHJKLÇ");
        Row(44, "zxcvbnm,.;", "ZXCVBNM<>:");
        Row(27, "[", "{"); Row(43, "]", "}"); Row(86, "\\", "|"); Row(89, "/", "?"); Row(41, "'", "\"");
        // acentos: a tecla do acento e depois a letra, como se digita
        void Accent(ushort key, bool shift, string bare, string done) { for (var i = 0; i < bare.Length; i++) all[done[i]] = [(key, shift), all[bare[i]][0]]; }
        Accent(26, false, "aeiouyAEIOUY", "áéíóúýÁÉÍÓÚÝ");
        Accent(26, true, "aeiouAEIOU ", "àèìòùÀÈÌÒÙ`");
        Accent(40, false, "aonAON ", "ãõñÃÕÑ~");
        Accent(40, true, "aeiouAEIOU ", "âêîôûÂÊÎÔÛ^");
        Accent(7, true, "aeiouAEIOU", "äëïöüÄËÏÖÜ");
        return all;
    }

    /// O sistema leva um instante para notar um aparelho novo: criar já na conexão, e não na primeira tecla.
    public static bool Ready() => mouse.Value != null && board.Value != null;

    public static void Do(byte[] what)
    {
        var (all, down) = Read(what, held);
        held = down;
        foreach (var step in all)
        {
            if (step is [(Virtual.Key, Windows, _)]) { if (step[0].Value == 1) Home(); continue; }
            var key = step[0] is { Type: Virtual.Key, Code: < 0x100 };
            (key ? board : mouse).Value.Send(step);
            if (key) Thread.Sleep(1); // um texto inteiro de uma vez encheria a fila do sistema, e letras se perderiam
        }
    }

    /// O celular sumiu com um botão do mouse apertado.
    public static void Free()
    {
        if ((held & 1) != 0) Do([2, 1, 0]);
        if ((held & 2) != 0) Do([2, 2, 0]);
    }

    /// Lê o lote inteiro antes de mexer em qualquer coisa: um lote torto dá erro e não faz nada pela metade.
    internal static (List<(ushort Type, ushort Code, int Value)[]> All, uint Held) Read(ReadOnlySpan<byte> p, uint held)
    {
        List<(ushort, ushort, int)[]> all = [];
        void Tap(ushort key, bool shift = false)
        {
            if (shift) all.Add([(Virtual.Key, Shift, 1)]);
            all.Add([(Virtual.Key, key, 1)]);
            all.Add([(Virtual.Key, key, 0)]);
            if (shift) all.Add([(Virtual.Key, Shift, 0)]);
        }
        while (p.Length > 0)
        {
            int used;
            switch (p[0])
            {
                case 1: all.Add([(Virtual.Rel, 0, Short(p[1..])), (Virtual.Rel, 1, Short(p[3..]))]); used = 5; break;
                case 2 when p[1] is 1 or 2:
                    var press = p[2] == 1;
                    if (press == ((held & p[1]) == 0)) all.Add([(Virtual.Key, (ushort)(0x10F + p[1]), press ? 1 : 0)]);
                    held = press ? held | p[1] : held & ~(uint)p[1];
                    used = 3;
                    break;
                case 3:
                    var by = Short(p[1..]);
                    var steps = (wheel + by) / 120; // a rolagem fina soma até dar um passo inteiro, que é o que programas antigos entendem
                    wheel = (wheel + by) % 120;
                    all.Add(steps != 0 ? [(Virtual.Rel, 11, by), (Virtual.Rel, 8, steps)] : [(Virtual.Rel, 11, by)]);
                    used = 3;
                    break;
                case 4:
                    used = 3 + BinaryPrimitives.ReadUInt16BigEndian(p[1..]);
                    // shortcut: o que não existe num teclado brasileiro, como emoji, fica de fora; se fizer falta, colar pela área de transferência
                    foreach (var c in Encoding.UTF8.GetString(p[3..used])) if (Letters.TryGetValue(c, out var keys)) foreach (var (key, shift) in keys) Tap(key, shift);
                    break;
                case 5 when Keys.TryGetValue(p[1], out var special): Tap(special); used = 2; break;
                default: throw new FormatException();
            }
            p = p[used..];
        }
        return (all, held);
    }

    static short Short(ReadOnlySpan<byte> p) => BinaryPrimitives.ReadInt16BigEndian(p);
}

/// O Windows cifra a chave do celular com a conta da pessoa. Aqui ela fica no config.json, que só este usuário e o administrador leem.
static class ProtectedData
{
    public static byte[] Protect(byte[] what, byte[]? extra, DataProtectionScope who) => what;
    public static byte[] Unprotect(byte[] what, byte[]? extra, DataProtectionScope who) => what;
}
enum DataProtectionScope { CurrentUser }
