using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

/// Um controle Xbox 360 virtual, criado pelo driver ViGEmBus: para os jogos, é um controle como outro qualquer.
/// Some do Windows ao fechar. O protocolo é o de ViGEm/km/BusShared.h (licença MIT).
sealed class VirtualPad : IDisposable
{
    /// O mesmo formato que o XInput usa: botões, gatilhos de 0 a 255 e analógicos de -32768 a 32767.
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public record struct Report(ushort Buttons, byte LT, byte RT, short LX, short LY, short RX, short RY);

    [StructLayout(LayoutKind.Sequential)] struct Plug { public int Size, Serial, Type; public ushort Vendor, Product; }
    [StructLayout(LayoutKind.Sequential)] struct Target { public int Size, Serial; }
    [StructLayout(LayoutKind.Sequential)] struct Submit { public int Size, Serial; public Report Report; }

    [StructLayout(LayoutKind.Sequential)] struct Rumble { public int Size, Serial; public byte Big, Small, Led; }

    const uint PlugIn = 0x2AA004, Unplug = 0x2AA008, Check = 0x2AA00C, Wait = 0x2AA010, Send = 0x2AA808, Ask = 0x2AE804;

    readonly SafeFileHandle bus, ears; // esperar a vibração prende o canal, por isso são dois
    readonly int serial;

    public static bool Installed => Find() != null;

    /// Na primeira vez num PC, o Windows leva alguns segundos preparando o controle: chame fora da tela e da rede.
    /// rumble recebe a força dos dois motores, de 0 a 255, sempre que o jogo a muda.
    public VirtualPad(Action<byte, byte> rumble)
    {
        var path = Find() ?? throw new InvalidOperationException("Falta o driver do controle virtual. Ele vem no instalador do MT Launcher.");
        (bus, ears) = (Open(path), Open(path));
        try
        {
            if (bus.IsInvalid || ears.IsInvalid) throw new Win32Exception();
            Tell(Check, new Target { Size = 8, Serial = 1 }); // aqui, o segundo campo é a versão do protocolo
            for (serial = 1; ; serial++) // o número pode já estar em uso por outro programa
                try { Tell(PlugIn, new Plug { Size = 16, Serial = serial, Vendor = 0x045E, Product = 0x028E }); break; }
                catch (Win32Exception) when (serial < 16) { }
            var limit = Environment.TickCount64 + 20000;
            while (true)
                try { Tell(Wait, new Target { Size = 8, Serial = serial }); break; }
                catch (Win32Exception) when (Environment.TickCount64 < limit) { Thread.Sleep(200); }
            // o driver nasce com os analógicos fora do centro e ignora um "tudo solto" igual ao que já guarda
            foreach (var first in new Report[] { new() { LX = 1 }, default })
                while (!Set(first) && Environment.TickCount64 < limit) Thread.Sleep(5);
        }
        catch (Win32Exception e) { bus.Dispose(); ears.Dispose(); throw new InvalidOperationException($"O driver do controle virtual não respondeu ({e.NativeErrorCode}). Reinicie o Windows e tente de novo."); }
        new Thread(() => Listen(rumble)) { IsBackground = true, Name = "vibração" }.Start();
    }

    static SafeFileHandle Open(string path) => CreateFileW(path, 0xC0000000, 3, 0, 3, 0, 0);

    /// Cada pedido só volta quando o jogo muda a vibração, ou com erro quando o controle some.
    unsafe void Listen(Action<byte, byte> rumble)
    {
        using (ears)
            while (true)
            {
                var r = new Rumble { Size = sizeof(Rumble), Serial = serial };
                if (!DeviceIoControl(ears, Ask, &r, sizeof(Rumble), (nint)(&r), sizeof(Rumble), out _, 0)) return;
                rumble(r.Big, r.Small);
            }
    }

    /// Falso se o Windows não estava lendo o controle naquele instante: o driver perde o comando, e é preciso repetir.
    public bool Set(Report report)
    {
        try { Tell(Send, new Submit { Size = 20, Serial = serial, Report = report }); return true; }
        catch (Win32Exception) { return false; }
    }

    public void Dispose()
    {
        try { Tell(Unplug, new Target { Size = 8, Serial = serial }); } catch (Win32Exception) { } // fechar também tira
        bus.Dispose();
    }

    unsafe void Tell<T>(uint what, T data) where T : unmanaged
    {
        if (!DeviceIoControl(bus, what, &data, sizeof(T), 0, 0, out _, 0)) throw new Win32Exception();
    }

    static string? Find()
    {
        var kind = new Guid("96E42B22-F5E9-42F8-B043-ED0F932F014F");
        if (CM_Get_Device_Interface_List_SizeW(out var size, in kind, null, 0) != 0 || size < 2) return null;
        var list = new char[size];
        return CM_Get_Device_Interface_ListW(in kind, null, list, size, 0) == 0 && new string(list).Split('\0')[0] is { Length: > 0 } path ? path : null;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int CM_Get_Device_Interface_List_SizeW(out int size, in Guid kind, string? device, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int CM_Get_Device_Interface_ListW(in Guid kind, string? device, [Out] char[] list, int size, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string path, uint access, int share, IntPtr security, int how, int flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] static extern unsafe bool DeviceIoControl(SafeFileHandle file, uint code, void* data, int size, IntPtr reply, int replySize, out int got, IntPtr overlapped);
}
