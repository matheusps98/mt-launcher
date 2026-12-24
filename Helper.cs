using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.CSharp.RuntimeBinder;

/// O que o ajudante mede a cada segundo. Zero = não disponível neste computador.
record Sample(int CpuTemp, int[] Fans, double Fps, double Low, double[] Ms, bool Ultra);

/// MTLauncher.exe --helper: a única parte que roda como administrador. Só liga e desliga o modo de ventoinha
/// do fabricante e lê FPS, temperatura e rotação. Não recebe caminhos nem comandos livres.
static class Helper
{
    public const string TaskName = "MT Launcher";
    public static readonly string Pipe = "MTLauncher.helper." + Process.GetCurrentProcess().SessionId;

    [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafeHandle pipe, out int pid);

    public static int Run() => Task.Run(Loop).GetAwaiter().GetResult();

    static async Task<int> Loop()
    {
        using var pipe = new NamedPipeClientStream(".", Pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
        try { await pipe.ConnectAsync(5000); } catch (TimeoutException) { return 1; }
        // Outro programa do usuário não pode usar esta permissão: do outro lado tem que estar este mesmo executável.
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid)) return 1;
        using (var other = Process.GetProcessById(pid))
            if (!string.Equals(other.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return 1;

        var cooler = Cooler.Open();
        using var frames = new FrameTrace();
        using var input = new StreamReader(pipe, leaveOpen: true);
        var output = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true }; // sem using: descarregar no fim falha se o launcher já fechou
        var ultra = false;
        try
        {
            var read = input.ReadLineAsync();
            while (true)
            {
                var tick = Task.Delay(1000);
                while (await Task.WhenAny(read, tick) == read)
                {
                    if (await read is not { } line) return 0; // o launcher fechou
                    if (line == "ultra on") ultra = cooler?.Max() ?? false;
                    else if (line == "ultra off") { cooler?.Restore(); ultra = false; }
                    else if (line.StartsWith("fps ") && int.TryParse(line[4..], out var game)) frames.Watch(game);
                    read = input.ReadLineAsync();
                }
                var (fps, low, ms) = frames.Read();
                await output.WriteLineAsync(JsonSerializer.Serialize(new Sample(cooler?.CpuTemp() ?? 0, cooler?.Rpm() ?? [], fps, low, ms, ultra)));
            }
        }
        catch (IOException) { return 0; }
        finally { cooler?.Restore(); }
    }

    static dynamic Tasks()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
        service.Connect();
        return service.GetFolder("\\");
    }

    /// Chamado pelo instalador: com a tarefa, o Windows não pede permissão a cada jogo.
    public static int InstallTask()
    {
        var sid = WindowsIdentity.GetCurrent().User!.Value;
        var xml = $"""
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Principals><Principal id="A"><UserId>{sid}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>5</Priority></Settings>
              <Actions Context="A"><Exec><Command>"{System.Security.SecurityElement.Escape(Environment.ProcessPath)}"</Command><Arguments>--helper</Arguments></Exec></Actions>
            </Task>
            """;
        // Quem instalou pode iniciar a tarefa; só administradores podem mudá-la.
        Tasks().RegisterTask(TaskName, xml, 6, null, null, 3, $"D:(A;;FA;;;BA)(A;;FA;;;SY)(A;;GRGX;;;{sid})");
        return 0;
    }

    /// Em Arquivos de Programas, onde só um administrador troca os arquivos. Fora dali é a cópia portátil.
    public static readonly bool Installed = Environment.ProcessPath!.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "\\", StringComparison.OrdinalIgnoreCase);

    /// A tarefa só vale para o programa instalado.
    public static bool StartTask()
    {
        if (!Installed) return false;
        try { Tasks().GetTask(TaskName).Run(null); return true; }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { return false; }
    }
}

/// Lado do launcher: abre o ajudante uma vez e guarda a última medição.
class HelperLink
{
    NamedPipeServerStream? pipe;
    StreamWriter? output;
    bool refused; // quem negou a permissão não é perguntado de novo até reabrir o launcher
    public Sample? Last { get; private set; }

    public async Task<bool> Connect()
    {
        if (pipe is { IsConnected: true }) return true;
        if (refused) return false;
        pipe?.Dispose();
        pipe = new(Helper.Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var joined = pipe.WaitForConnectionAsync();
        if (!Helper.StartTask() || await Task.WhenAny(joined, Task.Delay(4000)) != joined)
        {
            try { await Task.Run(() => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--helper") { UseShellExecute = true, Verb = "runas" })?.Dispose()); }
            catch (Win32Exception) { refused = true; return false; }
            if (await Task.WhenAny(joined, Task.Delay(8000)) != joined) return false;
        }
        output = new(pipe) { AutoFlush = true };
        _ = Listen(new StreamReader(pipe));
        return true;
    }

    async Task Listen(StreamReader input)
    {
        try { while (await input.ReadLineAsync() is { } line) Last = JsonSerializer.Deserialize<Sample>(line); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        Last = null;
    }

    public void Send(string line)
    {
        try { if (pipe is { IsConnected: true }) output!.WriteLine(line); }
        catch (IOException) { } // o ajudante fechou; ele desfaz sozinho o que ligou
    }

    public async Task<bool> Until(Func<Sample, bool> done, int ms)
    {
        for (var end = Environment.TickCount64 + ms; Environment.TickCount64 < end; await Task.Delay(100))
            if (Last is { } s && done(s)) return true;
        return false;
    }
}

/// Ventoinhas dos Dell G e Alienware, pela interface WMI da própria Dell.
/// Códigos em https://docs.kernel.org/wmi/devices/alienware-wmi.html
class Cooler
{
    const int GMode = 0xAB, CpuSensor = 0x01;
    readonly dynamic device;
    readonly List<int> fans = [];
    readonly bool gmode;
    readonly int max; // perfil mais forte que este modelo tem
    int before = -1;

    Cooler()
    {
        dynamic wmi = Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator", true)!)!;
        device = ((IEnumerable)wmi.ConnectServer(".", @"root\WMI").InstancesOf("AWCCWmiMethodFunction")).Cast<object>().First();
        int about = Info(2, 0), fanCount = about & 0xFF, others = (about >> 8 & 0xFF) + (about >> 16 & 0xFF), profiles = about >> 24 & 0xFF;
        if (about == -1) throw new InvalidOperationException();
        for (int i = 0; i < fanCount; i++) fans.Add(Info(3, i) & 0xFF);
        var modes = Enumerable.Range(fanCount + others, profiles).Select(i => Info(3, i) & 0xFF).ToList();
        gmode = Call("GameShiftStatus", 2) is 0 or 1;
        max = gmode ? GMode : modes.Contains(0xA4) ? 0xA4 : modes.Contains(0x99) ? 0x99 : -1;
    }

    /// Nulo quando o computador não tem esse controle.
    public static Cooler? Open()
    {
        try { return new(); }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or InvalidOperationException or RuntimeBinderException or IOException) { return null; }
    }

    int Call(string method, int arg)
    {
        dynamic input = device.Methods_.Item(method).InParameters.SpawnInstance_();
        input.Properties_.Item("arg2").Value = arg;
        return (int)device.ExecMethod_(method, input).Properties_.Item("argr").Value;
    }
    int Info(int operation, int arg) => Call("Thermal_Information", operation | arg << 8);

    public int Mode => Info(0x0B, 0);
    public int CpuTemp() => Info(4, CpuSensor) is > 0 and < 130 and var t ? t : 0;
    public int[] Rpm() => [.. fans.Select(f => Math.Max(0, Info(5, f)))];

    bool Set(int mode)
    {
        // A tecla G do teclado muda estes dois estados juntos.
        if (gmode && Call("GameShiftStatus", 2) != (mode == GMode ? 1 : 0)) Call("GameShiftStatus", 1);
        return Call("Thermal_Control", 1 | mode << 8) == 0;
    }

    public bool Max()
    {
        if (max < 0) return false;
        if (before < 0) before = Mode;
        return Set(max);
    }

    public void Restore()
    {
        if (before < 0) return;
        Set(before);
        before = -1;
    }
}

/// Conta os quadros que um processo apresenta, pelos eventos do próprio Windows. Não toca no jogo.
unsafe class FrameTrace : IDisposable
{
    const string Session = "MTLauncher-Frames";
    static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), D3d9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9"), Kernel = new("802EC45A-1E99-4B83-9920-87C98277BA9D");

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int StartTraceW(out ulong handle, string name, IntPtr properties);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int ControlTraceW(ulong handle, string? name, IntPtr properties, uint control);
    [DllImport("advapi32.dll")] static extern int EnableTraceEx2(ulong handle, in Guid provider, uint control, byte level, ulong any, ulong all, uint timeout, IntPtr parameters);
    [DllImport("advapi32.dll")] static extern ulong OpenTraceW(IntPtr logfile);
    [DllImport("advapi32.dll")] static extern int ProcessTrace(in ulong handle, uint count, IntPtr start, IntPtr end);
    [DllImport("advapi32.dll")] static extern int CloseTrace(ulong handle);
    delegate void OnEvent(byte* record);

    readonly OnEvent callback;
    readonly List<long>[] times = [[], [], []]; // DirectX 10 a 12, DirectX 9, e o núcleo gráfico para Vulkan e OpenGL
    readonly IntPtr name = Marshal.StringToHGlobalUni(Session);
    ulong session, reader;
    int watched;

    public FrameTrace()
    {
        callback = Record;
        var p = Properties();
        try
        {
            ControlTraceW(0, Session, p, 1); // sobra de uma execução que não terminou bem
            Marshal.FreeHGlobal(p);
            p = Properties();
            if (StartTraceW(out session, Session, p) != 0) return;
        }
        finally { Marshal.FreeHGlobal(p); }
        EnableTraceEx2(session, Dxgi, 1, 4, 0, 0, 0, 0);
        EnableTraceEx2(session, D3d9, 1, 4, 0, 0, 0, 0);
        EnableTraceEx2(session, Kernel, 1, 4, 0x8000000, 0, 0, 0);

        var log = Marshal.AllocHGlobal(448); // EVENT_TRACE_LOGFILEW em 64 bits
        new Span<byte>((void*)log, 448).Clear();
        Marshal.WriteIntPtr(log, 8, name);
        Marshal.WriteInt32(log, 28, 0x10000100); // tempo real, no formato EVENT_RECORD
        Marshal.WriteIntPtr(log, 424, Marshal.GetFunctionPointerForDelegate(callback));
        reader = OpenTraceW(log);
        Marshal.FreeHGlobal(log);
        if (reader != ulong.MaxValue) new Thread(() => ProcessTrace(reader, 1, 0, 0)) { IsBackground = true }.Start();
    }

    static IntPtr Properties()
    {
        const int size = 120, total = size + 128; // EVENT_TRACE_PROPERTIES seguido do nome
        var p = Marshal.AllocHGlobal(total);
        new Span<byte>((void*)p, total).Clear();
        Marshal.WriteInt32(p, 0, total);
        Marshal.WriteInt32(p, 40, 1);       // relógio de alta precisão
        Marshal.WriteInt32(p, 44, 0x20000);
        Marshal.WriteInt32(p, 48, 64);      // KB por bloco
        Marshal.WriteInt32(p, 64, 0x100);   // tempo real, sem arquivo
        Marshal.WriteInt32(p, 68, 1);       // entrega a cada segundo
        Marshal.WriteInt32(p, 116, size);
        return p;
    }

    void Record(byte* e)
    {
        if (*(int*)(e + 12) != watched) return;
        var provider = *(Guid*)(e + 24);
        var id = *(ushort*)(e + 40);
        var at = provider == Dxgi ? id is 42 or 55 ? 0 : -1 : provider == D3d9 ? id == 1 ? 1 : -1 : id == 184 ? 2 : -1;
        if (at >= 0) lock (times) times[at].Add(*(long*)(e + 16));
    }

    public void Watch(int pid)
    {
        watched = pid;
        lock (times) foreach (var t in times) t.Clear();
    }

    public (double Fps, double Low, double[] Ms) Read()
    {
        lock (times)
        {
            foreach (var t in times) t.RemoveAll(x => x < DateTime.UtcNow.ToFileTimeUtc() - 30 * TimeSpan.TicksPerSecond);
            return Measure(times.FirstOrDefault(t => t.Count > 2) ?? [], DateTime.UtcNow.ToFileTimeUtc());
        }
    }

    /// FPS do último segundo, média do 1% mais lento em 30 s e o pior quadro de cada 1/30 s para o gráfico.
    public static (double Fps, double Low, double[] Ms) Measure(List<long> times, long now)
    {
        if (times.Count < 3 || now - times[^1] > 3 * TimeSpan.TicksPerSecond) return (0, 0, []);
        var ms = times.Zip(times.Skip(1), (a, b) => (b - a) / 1e4).ToList();
        var from = times.FindIndex(t => t >= times[^1] - TimeSpan.TicksPerSecond);
        from = Math.Min(from, times.Count - 2);
        var slow = ms.OrderDescending().Take(Math.Max(1, ms.Count / 100)).Average();
        var graph = Enumerable.Range(from, ms.Count - from).GroupBy(i => (times[i + 1] - times[from]) * 30 / TimeSpan.TicksPerSecond).Select(g => Math.Round(g.Max(i => ms[i]), 1));
        return (Math.Round((times.Count - 1 - from) * 1e7 / (times[^1] - times[from]), 1), Math.Round(1000 / slow, 1), [.. graph]);
    }

    public void Dispose()
    {
        if (session == 0) return;
        var p = Properties();
        ControlTraceW(session, null, p, 1);
        Marshal.FreeHGlobal(p);
        if (reader != ulong.MaxValue) CloseTrace(reader);
    }
}
