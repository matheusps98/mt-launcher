using System.IO.Compression;
using System.Text.RegularExpressions;

/// Guarda neste PC as últimas cópias dos saves de um jogo, para o caso de o HD falhar ou um save estragar.
/// Save é o arquivo com jeito de save no caminho, dentro da pasta do jogo ou de uma pasta do usuário com o nome dele.
class Saves(string store, string root, string exe, string[] names, (string Name, string Path)[] homes, bool linked = false)
{
    public record Copy(string Name, DateTime At, long Size);

    const int Kept = 5;
    const string InGame = "Pasta do jogo", Half = ".launcher-part";
    // shortcut: acima disto não copia, para não encher o SSD; se aparecer jogo assim, copiar só o que mudou
    const long TooBig = 1L << 30;
    static readonly Regex Like = new(@"sav(?!ed[\\/])(e|\b)", RegexOptions.IgnoreCase); // "Saved" sozinho é a pasta de tudo dos jogos Unreal
    static readonly EnumerationOptions Every = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
#if LINUX
    static string Store(Game g) => Path.Combine(Games.Data, "saves", g.Id);

    /// No Linux, as pastas do usuário que o jogo vê ficam dentro do Windows que o Proton criou para ele.
    public static Saves Of(Game g, string root)
    {
        var user = Path.Combine(Games.Prefix(g), "drive_c", "users", "steamuser");
        return new(Store(g), root, Path.Combine(root, g.Exe), [g.Name, new DirectoryInfo(g.Root).Name, Regex.Replace(Path.GetFileNameWithoutExtension(g.Exe), "-Win64-Shipping$", "")],
        [
            ("Documentos", Path.Combine(user, "Documents")), ("Documentos públicos", Path.Combine(user, "..", "Public", "Documents")), ("Jogos salvos", Path.Combine(user, "Saved Games")),
            ("LocalLow", Path.Combine(user, "AppData", "LocalLow")), ("Local", Path.Combine(user, "AppData", "Local")), ("Roaming", Path.Combine(user, "AppData", "Roaming")),
        ]);
    }
#else
    static readonly (string, string)[] Mine =
    [
        ("Documentos", Folder(Environment.SpecialFolder.MyDocuments)), ("Documentos públicos", Folder(Environment.SpecialFolder.CommonDocuments)),
        ("Jogos salvos", Path.Combine(Folder(Environment.SpecialFolder.UserProfile), "Saved Games")), ("LocalLow", Path.Combine(Folder(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow")),
        ("Local", Folder(Environment.SpecialFolder.LocalApplicationData)), ("Roaming", Folder(Environment.SpecialFolder.ApplicationData)),
    ];
    static string Store(Game g) => Path.Combine(Library.Data, "saves", g.Id);

    public static Saves Of(Game g, string root) => new(Store(g), root, Path.Combine(root, g.Exe),
        [g.Name, new DirectoryInfo(g.Root).Name, Regex.Replace(Path.GetFileNameWithoutExtension(g.Exe), "-Win64-Shipping$", "")], Mine, g.Ssd == "pronta" && g.SsdPart > 0);
#endif

    static string Plain(string name) => Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]", "");

    /// Todos os saves: nome dentro da cópia e onde o arquivo está.
    public Dictionary<string, FileInfo> Find()
    {
        Dictionary<string, FileInfo> found = [];
        var wanted = names.Select(Plain).Where(n => n.Length >= 5).ToHashSet(); // nome curto demais bateria com a pasta de outro programa
        foreach (var (name, home) in homes.Where(h => Directory.Exists(h.Path)))
            // o jogo cria a pasta dele direto na do usuário ou dentro da pasta da produtora
            foreach (var dir in new DirectoryInfo(home).EnumerateDirectories("*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1 })
                .Where(d => wanted.Contains(Plain(d.Name)) && !Path.GetRelativePath(home, d.FullName).StartsWith("Temp" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                foreach (var f in dir.EnumerateFiles("*", Every))
                    if (name == "Jogos salvos" || Like.IsMatch(Path.GetRelativePath(home, f.FullName))) found[$"{name}/{Path.GetRelativePath(home, f.FullName).Replace('\\', '/')}"] = f;
        if (!File.Exists(exe)) return found;
        var installed = File.GetCreationTimeUtc(exe); // na pasta do jogo, só o que ele gravou: o resto com "save" no nome veio na instalação
        // com só uma parte no SSD, os saves podem estar do outro lado de um atalho para o HD
        foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", linked ? new() { RecurseSubdirectories = true, AttributesToSkip = 0 } : Every))
            if (Like.IsMatch(Path.GetRelativePath(root, f.FullName)) && Part.Real(f) is var real && real.LastWriteTimeUtc > installed) found[$"{InGame}/{Path.GetRelativePath(root, f.FullName).Replace('\\', '/')}"] = real;
        return found;
    }

    public static Copy[] Copies(Game g) => Copies(Store(g));
    internal static Copy[] Copies(string store) => !Directory.Exists(store) ? [] :
        [.. new DirectoryInfo(store).GetFiles("*.zip").OrderByDescending(f => f.Name).Select(f => new Copy(f.Name, f.LastWriteTimeUtc, f.Length))];

    static readonly Regex Ours = new(@"^\d{4}-\d\d-\d\d \d\d-\d\d-\d\d-\d{3}\.zip$");

    /// Repete as cópias numa pasta escolhida pela pessoa, como a de um disco na nuvem.
    public static void Mirror(Game g, string to)
    {
        if (to == "") return;
        if (!Directory.Exists(to)) throw new InvalidOperationException($"Não achei {to}.");
        Mirror(Store(g), Path.Combine(to, "Saves do MT Launcher", string.Join("", g.Name.Split(Path.GetInvalidFileNameChars())).Trim(' ', '.')));
    }

    /// Num PC novo, ainda sem nenhuma cópia, traz as que já estão lá.
    public static void Mirror(string here, string there)
    {
        static void Send(string from, string to)
        {
            foreach (var copy in Copies(from).Where(c => Ours.IsMatch(c.Name)).Take(Kept).Where(c => !File.Exists(Path.Combine(to, c.Name))))
            {
                Directory.CreateDirectory(to);
                var part = Path.Combine(to, "copiando.part");
                File.Copy(Path.Combine(from, copy.Name), part, true);
                File.Move(part, Path.Combine(to, copy.Name));
            }
        }
        if (Copies(here).Length == 0) { Send(there, here); return; }
        Send(here, there);
        foreach (var old in Copies(there).Where(c => Ours.IsMatch(c.Name)).Skip(Kept)) File.Delete(Path.Combine(there, old.Name));
    }

    /// Falso se não há save ou se já existe uma cópia igual.
    public bool Keep()
    {
        if (!Write()) return false;
        foreach (var old in Copies(store).Skip(Kept)) File.Delete(Path.Combine(store, old.Name));
        return true;
    }

    bool Write()
    {
        var saves = Find();
        // sem o HD, uma cópia só com os saves deste PC pareceria completa e empurraria para fora as que são
        if (!File.Exists(exe)) throw new InvalidOperationException("Não achei a pasta do jogo, e a cópia ficaria incompleta. Conecte o HD.");
        if (saves.Count == 0 || Copies(store).Any(c => Same(c, saves))) return false;
        var size = saves.Values.Sum(f => f.Length);
        if (size > TooBig) throw new InvalidOperationException($"Os saves somam {size / 1e9:0.0} GB e não foram copiados.");
        Directory.CreateDirectory(store);
        if (new DriveInfo(store).AvailableFreeSpace < size + TooBig) throw new InvalidOperationException("Falta espaço neste PC para copiar os saves.");
        var part = Path.Combine(store, "copiando.part");
        using (var zip = new ZipArchive(File.Create(part), ZipArchiveMode.Create))
            foreach (var (name, f) in saves) zip.CreateEntryFromFile(f.FullName, name, CompressionLevel.Fastest);
        File.Move(part, Path.Combine(store, $"{DateTime.Now:yyyy-MM-dd HH-mm-ss-fff}.zip")); // só vira cópia quando está inteira
        return true;
    }

    /// Compara arquivo por arquivo: só a data do mais novo não basta, porque voltar uma cópia põe datas antigas no lugar.
    bool Same(Copy copy, Dictionary<string, FileInfo> saves)
    {
        try
        {
            using var zip = ZipFile.OpenRead(Path.Combine(store, copy.Name));
            return zip.Entries.Count == saves.Count && zip.Entries.All(e => saves.TryGetValue(e.FullName, out var f) && f.Length == e.Length
                && Math.Abs((f.LastWriteTime - e.LastWriteTime.DateTime).TotalSeconds) <= 2); // o zip guarda a hora de 2 em 2 segundos
        }
        catch (InvalidDataException) { return false; } // cópia estragada não conta
    }

    /// Põe uma cópia de volta. O que está no lugar agora vira cópia antes, para dar para desfazer.
    public void Restore(string copy)
    {
        using (var zip = ZipFile.OpenRead(Path.Combine(store, Path.GetFileName(copy))))
        {
            Write();
            var places = homes.Append((Name: InGame, Path: root)).ToDictionary(h => h.Name, h => Path.GetFullPath(h.Path) + Path.DirectorySeparatorChar);
            var work = zip.Entries.Select(e => (Entry: e, Cut: e.FullName.IndexOf('/')))
                .Select(x => (x.Entry, Home: places[x.Entry.FullName[..x.Cut]], Name: x.Entry.FullName[(x.Cut + 1)..])).Select(x => (x.Entry, x.Home, To: Path.GetFullPath(x.Name, x.Home))).ToList();
            if (work.Any(x => !x.To.StartsWith(x.Home, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Esta cópia aponta para fora das pastas do jogo e não foi usada.");
            work = [.. work.Select(x => x with { To = Part.Real(new(x.To)).FullName })];
            try
            {
                foreach (var (entry, _, to) in work)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    entry.ExtractToFile(to + Half, true);
                }
                foreach (var (_, _, to) in work) File.Move(to + Half, to, true); // só troca depois que tudo saiu inteiro da cópia
            }
            catch { foreach (var (_, _, to) in work) File.Delete(to + Half); throw; }
        }
        foreach (var old in Copies(store).Skip(Kept)) File.Delete(Path.Combine(store, old.Name));
    }
}
