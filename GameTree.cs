using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

/// O jogo aberto, visto pelos programas que rodam a partir da pasta dele. Muitos jogos abrem primeiro
/// um programa da loja, que mora em outra pasta e só depois abre o jogo.
class GameTree
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Entry
    {
        public int Size, Usage, Id;
        public IntPtr Heap;
        public int Module, Threads, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }
    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint what, int id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr list, ref Entry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr list, ref Entry entry);
    [DllImport("psapi.dll")] static extern bool EnumProcesses([Out] int[] ids, int bytes, out int used);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr process, int flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);

    readonly string root, exe;
    readonly HashSet<int> before = [.. Snapshot().Select(x => x.Id)], family = [];
    int first = -1; // o zero é um processo do próprio Windows
    Dictionary<int, string> paths = []; // caminho de cada programa do jogo; vazio = não é dele

    /// Programas da pasta do jogo que estão abertos agora.
    public int[] Mine { get; private set; } = [];
    /// Algum programa de outra pasta, aberto pelo executável do jogo, continua aberto.
    public bool Outside { get; private set; }
    /// Já apareceu um programa do jogo diferente do executável escolhido.
    public bool Moved { get; private set; }
    /// O jogo é o programa que está na frente.
    public bool Front { get; private set; }
    public bool Ending;

    public GameTree(string root, string exe) => (this.root, this.exe) = (Path.TrimEndingDirectorySeparator(root) + "\\", exe);

    public void Started(int id) { family.Add(first = id); open = []; }

    int[] open = []; // todos os programas abertos na última olhada
    readonly int[] ids = new int[8192];

    /// Só os números custam 300 vezes menos que a lista com nomes, e quase sempre nada mudou.
    bool Changed()
    {
        if (!EnumProcesses(ids, ids.Length * 4, out var used)) return true;
        var now = ids.AsSpan(0, used / 4);
        if (now.SequenceEqual(open)) return false;
        open = now.ToArray();
        return true;
    }

    static List<Entry> Snapshot()
    {
        var all = new List<Entry>();
        var list = CreateToolhelp32Snapshot(2, 0);
        if (list == -1) return all;
        var e = new Entry { Size = Marshal.SizeOf<Entry>() };
        for (var ok = Process32FirstW(list, ref e); ok; ok = Process32NextW(list, ref e)) all.Add(e);
        CloseHandle(list);
        return all;
    }

    string PathIn(Entry e)
    {
        if (e.Id == first) return exe; // por um atalho de pasta, o Windows daria outro caminho
        var full = "";
        var process = OpenProcess(0x1000, false, e.Id); // só consulta, vale até para jogo aberto como administrador
        if (process != 0)
        {
            var (text, size) = (new StringBuilder(1024), 1024);
            if (QueryFullProcessImageNameW(process, 0, text, ref size)) full = text.ToString();
            CloseHandle(process);
        }
        if (full == "" && e.Name.Equals(Path.GetFileName(exe), StringComparison.OrdinalIgnoreCase)) full = exe; // protegido: resta o nome
        // O que já estava aberto só conta se for o próprio executável: a pasta pode ter outros programas da pessoa.
        return Same(full, exe) || !before.Contains(e.Id) && full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : "";
    }

    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    public void Look()
    {
        if (!Changed()) return;
        var all = Snapshot();
        paths = all.ToDictionary(e => e.Id, e => paths.TryGetValue(e.Id, out var known) ? known : PathIn(e));
        for (var grew = true; grew;) // a lista não vem na ordem de quem abriu quem
        {
            grew = false;
            foreach (var e in all) grew |= !before.Contains(e.Id) && family.Contains(e.Parent) && family.Add(e.Id);
        }
        Mine = [.. all.Where(e => paths[e.Id] != "").Select(e => e.Id)];
        Outside = all.Any(e => family.Contains(e.Id) && paths[e.Id] == "");
    }

    /// Fechando ou travado: já sem janela, ou com ela parada há uns 5 s.
    public bool Busy()
    {
        using var p = Main(0);
        return p is null || p.MainWindowHandle == 0 || IsHungAppWindow(p.MainWindowHandle);
    }

    /// O programa que é o jogo: o que está na frente, senão um com janela, senão o de antes.
    public Process? Main(int last)
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var front);
        Process? main = null;
        var best = -1;
        foreach (var id in Mine)
        {
            if (!Same(paths[id], exe) && Library.NotGame.IsMatch(Path.GetFileName(paths[id]))) continue;
            Process p;
            try { p = Process.GetProcessById(id); } catch (ArgumentException) { continue; } // fechou agora
            var rank = (id == front ? 4 : 0) + (p.MainWindowHandle != 0 ? 2 : 0) + (id == last ? 1 : 0);
            if (rank > best) { main?.Dispose(); (main, best) = (p, rank); } else p.Dispose();
        }
        if (main != null) Moved |= !Same(paths[main.Id], exe);
        Front = main?.Id == front;
        return main;
    }
}
