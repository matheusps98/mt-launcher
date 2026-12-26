using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

/// O touchpad e o teclado do celular, transformados em mouse e teclado deste PC.
/// O Windows nÃ£o os entrega Ã  tela de senha dele nem a programas abertos como administrador.
static class Hands
{
    const uint Left = 1, Right = 2;

    // Backspace, Tab, Enter, Esc, setas, Delete e Windows: o que se digita vai como texto, nÃ£o como tecla
    static readonly byte[] Keys = [0x08, 0x09, 0x0D, 0x1B, 0x25, 0x26, 0x27, 0x28, 0x2E, 0x5B];

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    internal struct Input
    {
        [FieldOffset(0)] public uint Kind; // 0 mouse, 1 teclado
        [FieldOffset(8)] public int X;
        [FieldOffset(12)] public int Y;
        [FieldOffset(16)] public int Wheel;
        [FieldOffset(20)] public uint Mouse;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(10)] public ushort Letter;
        [FieldOffset(12)] public uint Stroke;
    }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, Input[] all, int size);

    static uint held;

    public static void Do(byte[] what)
    {
        var (all, down) = Read(what, held);
        held = down;
        if (all.Count > 0) SendInput((uint)all.Count, [.. all], Marshal.SizeOf<Input>());
    }

    /// O celular sumiu com um botÃ£o do mouse apertado.
    public static void Free()
    {
        if ((held & Left) != 0) Do([2, 1, 0]);
        if ((held & Right) != 0) Do([2, 2, 0]);
    }

    /// LÃª o lote inteiro antes de mexer em qualquer coisa: um lote torto dÃ¡ erro e nÃ£o faz nada pela metade.
    internal static (List<Input> All, uint Held) Read(ReadOnlySpan<byte> p, uint held)
    {
        List<Input> all = [];
        while (p.Length > 0)
        {
            int used;
            switch (p[0])
            {
                case 1: all.Add(new() { X = Short(p[1..]), Y = Short(p[3..]), Mouse = 0x0001 }); used = 5; break;
                case 2 when p[1] is 1 or 2:
                    var press = p[2] == 1;
                    if (press == ((held & p[1]) == 0)) all.Add(new() { Mouse = (p[1], press) switch { (1, true) => 0x0002, (1, false) => 0x0004, (_, true) => 0x0008, _ => 0x0010 } });
                    held = press ? held | p[1] : held & ~(uint)p[1];
                    used = 3;
                    break;
                case 3: all.Add(new() { Wheel = Short(p[1..]), Mouse = 0x0800 }); used = 3; break;
                case 4:
                    used = 3 + BinaryPrimitives.ReadUInt16BigEndian(p[1..]);
                    foreach (var c in Encoding.UTF8.GetString(p[3..used]))
                        if (!char.IsControl(c)) { all.Add(new() { Kind = 1, Letter = c, Stroke = 4 }); all.Add(new() { Kind = 1, Letter = c, Stroke = 6 }); }
                    break;
                case 5 when Keys.Contains(p[1]):
                    var far = p[1] >= 0x25 ? 1u : 0; // sem isto, as setas seriam as do teclado numÃ©rico
                    all.Add(new() { Kind = 1, Key = p[1], Stroke = far });
                    all.Add(new() { Kind = 1, Key = p[1], Stroke = far | 2 });
                    used = 2;
                    break;
                default: throw new FormatException();
            }
            p = p[used..];
        }
        return (all, held);
    }

    static short Short(ReadOnlySpan<byte> p) => BinaryPrimitives.ReadInt16BigEndian(p);
}
