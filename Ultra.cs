using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

/// Modo ultra desempenho, sem precisar de administrador: energia no máximo e o resto do sistema em segundo plano.
static class Ultra
{
    public const string Plan = "6c1b5c0e-6f0b-4b0a-9b52-7d3a4e1f9a21", Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61";
    // Voz, gravação, som, lojas e o próprio Windows continuam com prioridade normal.
    static readonly Regex Keep = new("^(explorer|dwm|sihost|ctfmon|audiodg|rundll32|TextInputHost|ShellExperienceHost|StartMenuExperienceHost|SearchHost|ApplicationFrameHost|RuntimeBroker|MTLauncher|nv.*|NVIDIA.*|steam.*|Epic.*|EA.*|Origin.*|Ubisoft.*|upc|GOG.*|Galaxy.*|Battle\\.net.*|Xbox.*|Game.*|Discord.*|obs.*|Teams.*|ms-teams|TeamSpeak.*|ts3.*|Mumble.*|Zoom.*|Spotify.*|Razer.*|LG.*|Logi.*|DS4.*|reWASD.*|.*anticheat.*|BEService|vgtray)$", RegexOptions.IgnoreCase);

    [StructLayout(LayoutKind.Sequential)] struct Throttle { public uint Version, Control, State; }
    [DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr process, int kind, ref Throttle value, int size);
    [DllImport("kernel32.dll")] static extern bool GetProcessInformation(IntPtr process, int kind, ref Throttle value, int size);
    const int PowerThrottling = 4;

    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr process);

    static readonly List<Process> slowed = [];

    // Em notebooks o powercfg /list esconde este plano enquanto não está ativo, por isso a checagem é no registro.
    public static bool PlanExists { get { using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes\" + Plan); return k != null; } }

    /// O plano "Desempenho Máximo" vem escondido no Windows. É criado para o jogo e apagado depois.
    public static string CreatePlan()
    {
        if (!PlanExists)
        {
            try { Settings.PowerCfg($"/duplicatescheme {Ultimate} {Plan}"); }
            catch (InvalidOperationException) { Settings.PowerCfg($"/duplicatescheme SCHEME_MIN {Plan}"); } // edições sem o "Máximo": parte do "Alto desempenho"
            Settings.PowerCfg($"/changename {Plan} \"MT Launcher ultra\"");
        }
        return Plan;
    }

    public static void DeletePlan() { if (PlanExists) Settings.PowerCfg("/delete " + Plan); }

    /// Põe os programas do usuário no modo econômico do Windows, que os leva aos núcleos econômicos. Devolve quantos.
    public static int SlowOthers(string gameRoot, string gameName)
    {
        RestoreOthers();
        using var me = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcesses())
        {
            var keep = false;
            try
            {
                if (p.SessionId != me.SessionId || p.Id == me.Id || Keep.IsMatch(p.ProcessName) || p.ProcessName.Equals(gameName, StringComparison.OrdinalIgnoreCase)
                    || p.MainModule?.FileName is not { } file || file.StartsWith(gameRoot, StringComparison.OrdinalIgnoreCase)) continue;
                var now = new Throttle { Version = 1 };
                // Quem já controla o próprio modo econômico, como os navegadores, fica como está.
                if (!GetProcessInformation(p.Handle, PowerThrottling, ref now, 12) || now.Control != 0) continue;
                var slow = new Throttle { Version = 1, Control = 1, State = 1 };
                if (keep = SetProcessInformation(p.Handle, PowerThrottling, ref slow, 12)) slowed.Add(p);
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException) { } // protegido, de outro usuário ou já fechado
            finally { if (!keep) p.Dispose(); }
        }
        return slowed.Count;
    }

    /// Jogo pesado passa de 8 GB. Com mais que isso livre, não vale mexer nos outros programas.
    public static bool LowMemory => new Microsoft.VisualBasic.Devices.ComputerInfo().AvailablePhysicalMemory < 8UL << 30;

    /// Os programas do usuário devolvem a memória que não estão usando; o que precisarem de volta, o Windows traz do disco.
    /// Não fecha nada. Devolve quantos bytes ficaram livres.
    public static long FreeMemory(string gameRoot)
    {
        var info = new Microsoft.VisualBasic.Devices.ComputerInfo();
        var before = (long)info.AvailablePhysicalMemory;
        using var me = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcesses())
            using (p)
                try
                {
                    if (p.SessionId == me.SessionId && p.Id != me.Id && !Keep.IsMatch(p.ProcessName) && p.MainModule?.FileName is { } file && !file.StartsWith(gameRoot, StringComparison.OrdinalIgnoreCase)) EmptyWorkingSet(p.Handle);
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { } // protegido ou já fechado
        return (long)info.AvailablePhysicalMemory - before;
    }

    /// O mesmo, para os processos do próprio launcher.
    public static void Trim(IEnumerable<int> ids)
    {
        foreach (var id in ids)
            try { using var p = Process.GetProcessById(id); EmptyWorkingSet(p.Handle); }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or ArgumentException) { } // já fechado
    }

    public record Heavy(string Id, string Name, long Bytes, string Path);

    /// Com menos de 6 GB livres, os programas com janela que mais ocupam memória.
    public static (long Free, Heavy[] Apps) Crowd()
    {
        var free = (long)new Microsoft.VisualBasic.Devices.ComputerInfo().AvailablePhysicalMemory;
        return (free, free > 6L << 30 ? [] : [.. Programs().Where(a => a.Bytes > 700L << 20).Take(2)]);
    }

    /// Os programas do usuário com janela, do que mais ocupa memória ao que menos ocupa. Os processos de um mesmo programa contam juntos.
    public static Heavy[] Programs()
    {
        using var me = Process.GetCurrentProcess();
        Dictionary<string, (long Bytes, string? Name, string Path)> all = [];
        foreach (var p in Process.GetProcesses())
            using (p)
                try
                {
                    if (p.SessionId != me.SessionId || Keep.IsMatch(p.ProcessName)) continue;
                    var (bytes, name, path) = all.GetValueOrDefault(p.ProcessName);
                    if (p.MainWindowHandle != 0 && name == null && p.MainModule is { } main) (name, path) = (main.FileVersionInfo.FileDescription is { Length: > 0 } text ? text : p.ProcessName, Address(p, main.FileName));
                    all[p.ProcessName] = (bytes + Math.Min(p.WorkingSet64, p.PrivateMemorySize64), name, path); // o menor dos dois não conta de novo o que é dividido entre processos
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { } // protegido ou já fechado
        return [.. all.Where(a => a.Value.Name != null).OrderByDescending(a => a.Value.Bytes).Select(a => new Heavy(a.Key, a.Value.Name!, a.Value.Bytes, a.Value.Path))];
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr process, ref int length, StringBuilder id);

    /// Por onde abrir o programa de novo. Os da loja da Microsoft não abrem pelo arquivo.
    static string Address(Process p, string file)
    {
        var length = 256;
        var id = new StringBuilder(length);
        return GetApplicationUserModelId(p.Handle, ref length, id) == 0 ? @"shell:AppsFolder\" + id : file;
    }

    // shortcut: só na memória; se o launcher cair no meio do jogo, os programas não voltam sozinhos
    static readonly List<Heavy> shut = [];

    /// Fecha os programas escolhidos que estiverem abertos e anota para reabrir. Devolve quantos fecharam e o nome dos que ficaram.
    public static async Task<(int Gone, string[] Stayed)> Shut(ICollection<string> ids)
    {
        Heavy[] Open() => [.. Programs().Where(a => ids.Contains(a.Id))];
        var open = await Task.Run(Open);
        shut.AddRange(open);
        await Task.WhenAll(open.Select(a => CloseApp(a.Id)));
        var left = await Task.Run(Open);
        for (int i = 0; i < 8 && left.Length > 0; i++, left = await Task.Run(Open)) await Task.Delay(500); // alguns demoram a guardar o que estavam fazendo
        return (open.Length - left.Length, [.. left.Select(a => a.Name)]);
    }

    [DllImport("user32.dll")] static extern bool LockSetForegroundWindow(uint how);

    /// Por 15 s, os programas que voltam abrem atrás do launcher. O Windows desfaz antes disso no primeiro Alt ou clique em outra janela.
    public static void Hold(bool on)
    {
        LockSetForegroundWindow(on ? 1u : 2u);
        if (on) Task.Delay(15000).ContinueWith(_ => Hold(false));
    }

    /// Reabre o que foi fechado, menos o que já está aberto. Minimizado, nos programas que aceitam o pedido.
    public static void Reopen()
    {
        if (shut.Count == 0) return;
        var open = Programs().Select(a => a.Id).ToHashSet();
        foreach (var a in shut.Where(a => !open.Contains(a.Id)))
            try
            {
                var store = a.Path.StartsWith("shell:");
                Process.Start(new ProcessStartInfo(store ? "explorer.exe" : a.Path, store ? a.Path : "") { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Minimized, WorkingDirectory = store ? "" : Path.GetDirectoryName(a.Path)! })?.Dispose();
            }
            catch (Win32Exception) { } // desinstalado ou atualizado no meio do jogo
        shut.Clear();
    }

    /// Fecha as janelas do programa como no X delas: se houver algo por salvar, ele pergunta.
    public static async Task CloseApp(string id)
    {
        using var me = Process.GetCurrentProcess();
        HashSet<IntPtr> asked = [];
        for (int i = 0; i < 10; i++)
        {
            var more = false;
            foreach (var p in Process.GetProcessesByName(id))
                using (p) if (p.SessionId == me.SessionId && p.MainWindowHandle != 0 && asked.Add(p.MainWindowHandle)) more |= p.CloseMainWindow();
            await Task.Delay(700);
            if (!more) return;
        }
    }

    public static void RestoreOthers()
    {
        foreach (var p in slowed)
            using (p) Normal(p);
        slowed.Clear();
    }

    /// Se o launcher caiu no meio do jogo, a lista se perdeu: normaliza todos os programas do usuário.
    public static void RestoreAfterCrash()
    {
        using var me = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcesses())
            using (p) if (p.SessionId == me.SessionId) Normal(p);
    }

    static void Normal(Process p)
    {
        try
        {
            var normal = new Throttle { Version = 1 };
            if (IsSlow(p)) SetProcessInformation(p.Handle, PowerThrottling, ref normal, 12);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { } // protegido ou já fechou
    }

    public static bool IsSlow(Process p)
    {
        var now = new Throttle { Version = 1 };
        return GetProcessInformation(p.Handle, PowerThrottling, ref now, 12) && now is { Control: 1, State: 1 };
    }

    public static bool OnBattery => SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline;
}
