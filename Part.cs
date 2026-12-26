using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

/// Põe no SSD só uma parte do jogo. A pasta de lá parece completa: os arquivos escolhidos são copiados, e no lugar dos outros
/// ficam atalhos do Windows (links simbólicos) para os originais, que continuam no HD. Nada muda no HD.
static class Part
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool GetVolumeNameForVolumeMountPointW(string mount, StringBuilder name, int size);

    const int NoPrivilege = unchecked((int)0x80070522);
    static readonly EnumerationOptions All = new() { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };

    /// Escolhe o que fica no HD: pastas inteiras, com \ no fim, e arquivos soltos nas pastas divididas. Também diz quanto vai para o SSD.
    /// Vão primeiro os programas, para o jogo rodar de lá; depois o que ele leu ao abrir; depois o que foi lido há menos tempo.
    // shortcut: arquivo maior que o espaço escolhido fica todo no HD; para copiar só um pedaço dele seria preciso um driver de disco
    public static (List<string> Stay, long Copied) Choose(string root, IEnumerable<string> known, long budget)
    {
        List<string> folders = [];
        List<(string Name, long Size, DateTime Read, int Turn)> files = [];
        var opening = known.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in new DirectoryInfo(root).EnumerateFileSystemInfos("*", All))
        {
            // Para aqui antes de entrar no atalho, que pode dar em volta.
            if (f.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidOperationException("A pasta deste jogo tem atalhos dentro, então só dá para copiar o jogo inteiro.");
            var name = Path.GetRelativePath(root, f.FullName);
            if (f is not FileInfo file) folders.Add(name);
            else files.Add((name, file.Length, file.LastAccessTimeUtc.Date, file.Extension.ToLowerInvariant() is ".exe" or ".dll" ? 0 : opening.Contains(name) ? 1 : 2));
        }
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long copied = 0;
        foreach (var f in files.OrderBy(f => f.Turn).ThenByDescending(f => f.Turn == 2 ? f.Read : default).ThenBy(f => f.Size))
            if (f.Turn == 0 || copied + f.Size <= budget) { taken.Add(f.Name); copied += f.Size; }

        var split = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "" }; // pastas com algo copiado dentro
        foreach (var name in taken)
            for (var d = Path.GetDirectoryName(name)!; split.Add(d);) d = Path.GetDirectoryName(d)!;
        bool Here(string name) => split.Contains(Path.GetDirectoryName(name)!);
        return ([.. folders.Where(d => !split.Contains(d) && Here(d)).Select(d => d + "\\"), .. files.Where(f => !taken.Contains(f.Name) && Here(f.Name)).Select(f => f.Name)], copied);
    }

    /// Cria em dir, no SSD, os atalhos para o que fica em root, no HD.
    public static void Link(string root, string dir, IEnumerable<string> rest)
    {
        // Pelo número do volume, e não pela letra: o HD pode voltar com outra.
        var drive = Path.GetPathRoot(root)!;
        var volume = new StringBuilder(64);
        var from = GetVolumeNameForVolumeMountPointW(drive, volume, volume.Capacity) ? volume + root[drive.Length..] : root;
        foreach (var name in rest)
        {
            var plain = name.TrimEnd('\\');
            string at = Path.GetFullPath(plain, dir), to = Path.Combine(from, plain);
            if (!at.StartsWith(dir + '\\', StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Atalho fora da pasta do jogo: " + name);
            Directory.CreateDirectory(Path.GetDirectoryName(at)!);
            if (plain != name) Directory.CreateSymbolicLink(at, to); else File.CreateSymbolicLink(at, to);
        }
    }

    /// O Windows só deixa um administrador criar atalhos assim, a menos que o modo de desenvolvedor esteja ligado. Pede a permissão uma vez.
    public static async Task Make(string root, string dir, List<string> rest)
    {
        try { await Task.Run(() => Link(root, dir, rest)); return; }
        catch (IOException e) when (e.HResult == NoPrivilege) { }
        var list = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(list, [root, dir, .. rest]);
            using var admin = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--links \"{list}\"") { UseShellExecute = true, Verb = "runas" })!;
            await admin.WaitForExitAsync();
            if (admin.ExitCode != 0) throw new InvalidOperationException("O Windows não criou os atalhos para o HD, e nada foi copiado.");
        }
        catch (Win32Exception) { throw new InvalidOperationException("Sem a permissão do Windows, só dá para copiar o jogo inteiro."); }
        finally { File.Delete(list); }
    }

    /// MTLauncher.exe --links: roda como administrador, com a permissão que a pessoa acabou de dar, e só escreve dentro da pasta de um jogo no SSD.
    public static int Run(string list)
    {
        try
        {
            var lines = File.ReadAllLines(list);
            var dir = new DirectoryInfo(lines[1]);
            if (!Guid.TryParse(dir.Name, out _) || dir.Parent is not { Name: "LauncherSSD" } shelf || new[] { dir, shelf }.Any(d => d.Exists && d.Attributes.HasFlag(FileAttributes.ReparsePoint))) return 1;
            Link(lines[0], dir.FullName, lines[2..]);
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { return 1; }
    }

    /// O arquivo de verdade por trás de um atalho.
    public static FileInfo Real(FileInfo f) => f.Exists && f.Attributes.HasFlag(FileAttributes.ReparsePoint) && f.ResolveLinkTarget(true) is FileInfo to ? to : f;
}
