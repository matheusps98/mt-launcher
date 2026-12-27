using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

/// O botão Xbox, lido direto do Linux: com o jogo na frente, a página do launcher está fechada.
static class Pad
{
    [DllImport("libc", SetLastError = true)] static extern int ioctl(SafeFileHandle file, nuint what, [Out] ushort[] map);
    const nuint ButtonMap = 0x84006A34; // JSIOCGBTNMAP
    const ushort Guide = 0x13C; // BTN_MODE

    static readonly ConcurrentDictionary<string, bool> open = [];
    public static bool On => !open.IsEmpty;

    public static void Listen(Func<int> hold, Action<bool> changed, Action tap, Action held)
    {
        for (; ; Thread.Sleep(2000))
            foreach (var file in Directory.Exists("/dev/input") ? Directory.GetFiles("/dev/input", "js*") : [])
                if (open.TryAdd(file, true))
                    new Thread(() =>
                    {
                        var seen = false;
                        try { using var f = File.OpenHandle(file); seen = true; changed(true); Read(f, hold, tap, held); }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // desligado, ou ainda sem permissão
                        open.TryRemove(file, out _);
                        if (seen && !On) changed(false);
                    }) { IsBackground = true }.Start();
    }

    static void Read(SafeFileHandle f, Func<int> hold, Action tap, Action held)
    {
        var map = new ushort[512];
        var guide = ioctl(f, ButtonMap, map) >= 0 && Array.IndexOf(map, Guide) is >= 0 and var at ? at : 8;
        using var stream = new FileStream(f, FileAccess.Read, 0);
        Span<byte> e = stackalloc byte[8]; // tempo, valor, tipo, número
        Timer? timer = null;
        var done = false;
        while (true)
        {
            stream.ReadExactly(e);
            if (e[6] != 1 || e[7] != guide || hold() == 0) continue;
            timer?.Dispose();
            if (BinaryPrimitives.ReadInt16LittleEndian(e[4..]) != 0) { done = false; timer = new(_ => { done = true; held(); }, null, hold(), Timeout.Infinite); }
            else if (!done) tap();
        }
    }
}
