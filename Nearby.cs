using System.Collections.Concurrent;
using System.Runtime.InteropServices;

/// Procura e conecta controles por Bluetooth, clássico ou de baixa energia, pelo próprio Windows.
/// As interfaces são as de windows.devices.enumeration.h: a ordem dos métodos é a do sistema, e "_" guarda o lugar dos que não são usados.
static class Nearby
{
    public record Found(string Id, string Name);

    // Teclados e mouses entram na lista: há controle genérico que se apresenta como um deles.
    const string Unpaired = "System.Devices.DevObjectType:=5 AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#False AND ";
    static readonly string[] Filters =
    [
        Unpaired + "System.Devices.Aep.ProtocolId:=\"{E0CBF06C-CD8B-4647-BB8A-263B43F0F974}\" AND System.Devices.Aep.Bluetooth.Cod.Major:=5",
        Unpaired + "System.Devices.Aep.ProtocolId:=\"{BB7BB05E-5972-42B5-94FC-76EAA7084D49}\" AND System.Devices.Aep.Bluetooth.Le.Appearance.Category:=15",
    ];

    static readonly ConcurrentDictionary<string, IDeviceInformation> seen = new();

    /// Procura até o Windows terminar, cerca de 30 s, ou até stop. Avisa cada aparelho assim que o nome dele chega.
    public static void Look(Action<Found> found, CancellationToken stop)
    {
        if (!Ready()) throw new InvalidOperationException("O Bluetooth está desligado, ou este PC não tem. Um adaptador Bluetooth USB resolve.");
        seen.Clear();
        var watchers = Filters.Select(f => With(f, h => Factory().Watch(h))).ToList();
        var news = new News(d => { var f = new Found(Text(d.Id()), Text(d.Name())); seen[f.Id] = d; if (f.Name != "") found(f); });
        foreach (var w in watchers) { w.Added(news); w.Updated(news); w.Start(); }
        while (watchers.Any(w => w.Status() == 1) && !stop.WaitHandle.WaitOne(200)) { }
        foreach (var w in watchers) if (w.Status() is 1 or 2) w.Stop();
        GC.KeepAlive(news);
    }

    static bool Ready()
    {
        var size = 4;
        var find = BluetoothFindFirstRadio(in size, out var radio);
        if (find == 0) return false;
        CloseHandle(radio);
        BluetoothFindRadioClose(find);
        return true;
    }

    /// Conecta um aparelho da última procura. Devolve null se deu certo, ou o que fazer.
    public static string? Join(string id)
    {
        if (!seen.TryGetValue(id, out var device)) return "Procure de novo: o controle saiu da lista.";
        var custom = ((IPairing2)((IDeviceInformation2)device).Pairing()).Custom();
        var accept = new Accept();
        var token = custom.Listen(accept);
        try { return Say(((IPairingResult)Wait(custom.Pair(1), 60000)).Status()); } // 1: só confirmar, sem código
        finally { custom.Forget(token); GC.KeepAlive(accept); }
    }

    public static string? Say(int status) => status switch
    {
        0 or 3 => null,
        1 or 2 or 7 => "O controle não respondeu a tempo. Segure o botão de parear até a luz piscar rápido e tente de novo.",
        5 => "Este controle já está ligado a outro aparelho. Desligue o outro e tente de novo.",
        _ => "O Windows não conseguiu conectar este controle. Desligue e ligue o controle, e tente de novo.",
    };

    static object Wait(object work, int ms)
    {
        var info = (IAsyncInfo)work;
        for (var until = Environment.TickCount64 + ms; info.Status() == 0; Thread.Sleep(60))
            if (Environment.TickCount64 > until) { info.Cancel(); throw new InvalidOperationException("O Bluetooth demorou demais para responder. Veja se ele está ligado e tente de novo."); }
        return info.Status() == 1 ? ((IPairingWork)work).Results() : throw new InvalidOperationException("O Bluetooth do Windows não respondeu. Veja se ele está ligado e tente de novo.");
    }

    static IDeviceStatics Factory() => With("Windows.Devices.Enumeration.DeviceInformation", h => { RoGetActivationFactory(h, typeof(IDeviceStatics).GUID, out var f); return (IDeviceStatics)f; });

    static T With<T>(string text, Func<IntPtr, T> use)
    {
        WindowsCreateString(text, text.Length, out var h);
        try { return use(h); } finally { WindowsDeleteString(h); }
    }

    static string Text(IntPtr h)
    {
        try { return Marshal.PtrToStringUni(WindowsGetStringRawBuffer(h, out var n), n); } finally { WindowsDeleteString(h); }
    }

    const string Core = "combase.dll";
    [DllImport(Core, PreserveSig = false), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern void RoGetActivationFactory(IntPtr name, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object factory);
    [DllImport(Core, PreserveSig = false, CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern void WindowsCreateString(string text, int length, out IntPtr h);
    [DllImport(Core), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int WindowsDeleteString(IntPtr h);
    [DllImport(Core), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern IntPtr WindowsGetStringRawBuffer(IntPtr h, out int length);

    [DllImport("bluetoothapis.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern IntPtr BluetoothFindFirstRadio(in int size, out IntPtr radio);
    [DllImport("bluetoothapis.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern bool BluetoothFindRadioClose(IntPtr find);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    // Os três primeiros lugares são sempre os de IInspectable.
    [ComImport, Guid("c17f100e-3a46-4a78-8013-769dc9b97390"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceStatics { void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); IWatcher Watch(IntPtr filter); }

    [ComImport, Guid("c9eab97d-8f6b-4f96-a9f4-abc814e22271"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IWatcher { void _1(); void _2(); void _3(); long Added(IAdded handler); void _4(); long Updated(IUpdated handler); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); int Status(); void Start(); void Stop(); }

    [ComImport, Guid("03c5a07b-990c-5d09-b0b8-5734eaa38222"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAdded { void Invoke(IntPtr sender, IDeviceInformation device); }

    [ComImport, Guid("906f1254-79ad-54fc-93c4-cdb99b437899"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IUpdated { void Invoke(IntPtr sender, IUpdate update); }

    [ComImport, Guid("1002db74-8948-591e-815d-e40b667599a3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPairingWork { void _1(); void _2(); void _3(); void _4(); void _5(); [return: MarshalAs(UnmanagedType.IUnknown)] object Results(); }

    [ComImport, Guid("00000036-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAsyncInfo { void _1(); void _2(); void _3(); uint Id(); int Status(); int Error(); void Cancel(); void Close(); }

    [ComImport, Guid("aba0fb95-4398-489d-8e44-e6130927011f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceInformation { void _1(); void _2(); void _3(); IntPtr Id(); IntPtr Name(); void _4(); void _5(); void _6(); void _7(); void Update(IUpdate update); }

    [ComImport, Guid("8f315305-d972-44b7-a37e-9e822c78213b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IUpdate { void _1(); void _2(); void _3(); IntPtr Id(); }

    [ComImport, Guid("f156a638-7997-48d9-a10c-269d46533f48"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceInformation2 { void _1(); void _2(); void _3(); int Kind(); [return: MarshalAs(UnmanagedType.IUnknown)] object Pairing(); }

    [ComImport, Guid("f68612fd-0aee-4328-85cc-1c742bb1790d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPairing2 { void _1(); void _2(); void _3(); int Protection(); ICustomPairing Custom(); }

    [ComImport, Guid("85138c02-4ee6-4914-8370-107a39144c0e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICustomPairing { void _1(); void _2(); void _3(); [return: MarshalAs(UnmanagedType.IUnknown)] object Pair(uint kinds); void _4(); void _5(); long Listen(IRequested handler); void Forget(long token); }

    [ComImport, Guid("f717fc56-de6b-487f-8376-0180aca69963"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IRequest { void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void Accept(); }

    [ComImport, Guid("072b02bf-dd95-4025-9b37-de51adba37b7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPairingResult { void _1(); void _2(); void _3(); int Status(); }

    [ComImport, Guid("fa65231f-4178-5de1-b2cc-03e22d7702b4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IRequested { void Invoke(IntPtr sender, IRequest request); }

    /// O aparelho pode aparecer antes do nome dele, que chega depois numa atualização.
    class News(Action<IDeviceInformation> say) : IAdded, IUpdated
    {
        public void Invoke(IntPtr sender, IDeviceInformation device) => say(device);
        public void Invoke(IntPtr sender, IUpdate update)
        {
            if (!seen.TryGetValue(Text(update.Id()), out var device)) return;
            device.Update(update);
            say(device);
        }
    }

    /// O Windows pergunta se pode conectar; a pessoa já escolheu o controle na lista.
    class Accept : IRequested { public void Invoke(IntPtr sender, IRequest request) => request.Accept(); }
}
