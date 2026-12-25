using System.Runtime.InteropServices;
using Microsoft.Win32;

/// Aprende quais arquivos cada jogo lê ao abrir e, na vez seguinte, lê esses arquivos do HD na frente dele, enquanto ele abre.
/// Não toca no jogo: usa a hora do último acesso, que o Windows anota em cada arquivo.
/// Medido no God of War num HD USB: 211 dos 33 mil arquivos, e o menu aparece uns 5 s antes (70 e 71 s contra 74, 75 e 76 s).
static class Reads
{
    // shortcut: pacote maior que isso o jogo lê só em parte, e daqui não dá para saber qual; saber exigiria acompanhar as leituras como administrador
    const long Whole = 512L << 20;
    static readonly TimeSpan Opening = TimeSpan.FromMinutes(3);
    static readonly EnumerationOptions Every = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    [DllImport("kernel32.dll")] static extern bool SetThreadPriority(IntPtr thread, int priority);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();

    /// Só o NTFS anota a hora da leitura, e há PC em que o Windows vem com essa anotação desligada (número ímpar no registro).
    public static bool Works(string root)
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\FileSystem");
        return k?.GetValue("NtfsDisableLastAccessUpdate") is int and var v && (v & 1) == 0 && new DriveInfo(root).DriveFormat == "NTFS";
    }

    static string List(Game g) => Path.Combine(Library.Data, "leituras", g.Id + ".txt");
    public static string[] Of(Game g) => File.Exists(List(g)) ? File.ReadAllLines(List(g)) : [];
    public static void Forget(Game g) { if (File.Exists(List(g))) File.Delete(List(g)); }

    /// Lê o que foi aprendido e, três minutos depois de abrir, refaz a lista. Fechado antes disso, só vale se ainda não houver uma.
    public static void Run(Game g, long budget, DateTime opened, CancellationToken closed) => new Thread(() =>
    {
        try
        {
            var mine = Ahead(g.Root, Of(g), budget, opened, closed);
            if (closed.WaitHandle.WaitOne(Opening) && File.Exists(List(g))) return;
            SetThreadPriority(GetCurrentThread(), 0x10000); // segundo plano: no disco, o jogo passa na frente
            if (Since(g.Root, opened, mine) is not { Length: > 0 } files) return;
            Directory.CreateDirectory(Path.GetDirectoryName(List(g))!);
            File.WriteAllLines(List(g), files);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // HD desconectado: fica a lista de antes
    }) { IsBackground = true }.Start();

    /// Devolve o que leu antes do jogo, com a hora: sem isso, um arquivo que ele deixou de usar ficaria na lista para sempre.
    public static Dictionary<string, DateTime> Ahead(string root, IEnumerable<string> names, long budget, DateTime opened, CancellationToken closed)
    {
        Dictionary<string, DateTime> mine = [];
        var buffer = new byte[1 << 20];
        foreach (var name in names)
        {
            var file = Path.Combine(root, name);
            try
            {
                var before = File.GetLastAccessTimeUtc(file) < opened;
                using (var s = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    for (int n; !closed.IsCancellationRequested && budget > 0 && (n = s.Read(buffer)) > 0;) budget -= n;
                if (before) mine[name] = DateTime.UtcNow;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // apagado por uma atualização, ou só do jogo agora
            if (closed.IsCancellationRequested || budget <= 0) break;
        }
        return mine;
    }

    /// O que o jogo leu desde que abriu, na ordem. A listagem da pasta traz a hora atrasada; perguntando arquivo por arquivo, ela vem certa.
    public static string[] Since(string root, DateTime opened, Dictionary<string, DateTime> mine) => [.. Directory.EnumerateFiles(root, "*", Every)
        .Select(f => (Path: f, Name: Path.GetRelativePath(root, f), At: File.GetLastAccessTimeUtc(f)))
        .Where(x => x.At >= opened && !(mine.TryGetValue(x.Name, out var read) && x.At <= read) && new FileInfo(x.Path).Length <= Whole)
        .OrderBy(x => x.At).Select(x => x.Name)];
}
