using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

class Game
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Root { get; set; } = "";
    public string Exe { get; set; } = ""; // relativo a Root
    public string Args { get; set; } = "";
    public long Size { get; set; }
    public long Played { get; set; } // segundos
    public DateTime? LastPlayed { get; set; }
    public bool Favorite { get; set; }
}

class Config
{
    public List<Game> Games { get; set; } = [];
    public List<string> Shelves { get; set; } = []; // pastas de jogos: cada subpasta nova delas entra na lista
    public List<string> Dropped { get; set; } = []; // tirados da lista, para a procura não os trazer de volta
    public Dictionary<string, string> Values { get; set; } = [];
    public int PadHold { get; set; } = 3000;
    public string PcId { get; set; } = ""; // como os celulares reconhecem este PC
    public List<PhoneLink> Phones { get; set; } = [];
    public string SavesTo { get; set; } = ""; // segunda cópia dos saves
}

/// No Windows, um save pode estar atrás de um atalho para o HD. Aqui não há cópia no SSD, então não há atalho.
static class Part { public static FileInfo Real(FileInfo f) => f; }

/// A lista de jogos e a abertura deles pelo Proton, com o umu, sem a Steam.
class Games
{
    public static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "mt-os"); // ~/.local/share
    public static readonly string ArtDir = Path.Combine(Data, "art");
    static readonly string File_ = Path.Combine(Data, "config.json");
    const string Unit = "mt-jogo.scope";

    // Os mesmos nomes que o launcher do Windows usa para o que não é o jogo.
    public static readonly Regex NotGame = new("unins|setup|install|redist|crs-|crash(?!.?band)|dotnet|dxweb|helper|touchup|cleanup|report|anticheat|battleye|prereq", RegexOptions.IgnoreCase);
    static readonly Regex Inside = new("^(bin|binaries|x64|win64|game|engine|system|.*_data)$", RegexOptions.IgnoreCase); // partes de um jogo, e não jogos

    public static readonly object[] Settings =
    [
        new { key = "fps", group = "Imagem", label = "Limite de FPS", help = "Um limite que o PC sempre alcança deixa o jogo mais liso. No vídeo integrado, comece por 30.", minGen = 0, driver = false,
            options = new[] { "0", "30", "40", "60" }.Select(v => new { v, label = v == "0" ? "Sem limite" : v }) },
        new { key = "ov", group = "Overlay", label = "Estatísticas por cima do jogo", help = "Quanto o PC está entregando enquanto você joga.", minGen = 0, driver = false,
            options = new[] { new { v = "off", label = "Desligado" }, new { v = "fps", label = "Só FPS" }, new { v = "tudo", label = "Completo" } } },
    ];

    public readonly Config C;
    public readonly Art Art = new(ArtDir);
    readonly Lock gate = new();

    public Games()
    {
        Directory.CreateDirectory(ArtDir);
        C = File.Exists(File_) ? JsonSerializer.Deserialize<Config>(File.ReadAllText(File_))! : new();
        if (C.PcId == "") Change(() => C.PcId = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)));
        Overlay(Value("ov"));
    }

    public string Value(string key) => C.Values.GetValueOrDefault(key) ?? (key == "ov" ? "off" : "0");

    public void Change(Action what)
    {
        lock (gate)
        {
            what();
            File.WriteAllText(File_ + ".tmp", JsonSerializer.Serialize(C, new JsonSerializerOptions { WriteIndented = true }));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(File_ + ".tmp", UnixFileMode.UserRead | UnixFileMode.UserWrite); // guarda a chave do celular
            File.Move(File_ + ".tmp", File_, true);
        }
    }

    public Game Find(string id) { lock (gate) return C.Games.Find(g => g.Id == id) ?? throw new InvalidOperationException("Esse jogo não está mais na lista."); }
    public List<Game> Sorted() { lock (gate) return [.. C.Games.OrderByDescending(g => g.Favorite).ThenByDescending(g => g.LastPlayed)]; }
    static string ExePath(Game g) => Path.Combine(g.Root, g.Exe);

    /// O jogo está ao alcance? Nulo se o disco não respondeu a tempo: um HD em repouso prende quem pergunta.
    public async Task<bool?> Seen(Game g)
    {
        var ask = Task.Factory.StartNew(() => File.Exists(ExePath(g)), TaskCreationOptions.LongRunning);
        return await Task.WhenAny(ask, Task.Delay(4000)) == ask ? ask.Result : null;
    }

    // ---- lista ----

    static readonly EnumerationOptions Deep = new() { RecurseSubdirectories = true, MaxRecursionDepth = 6, MatchCasing = MatchCasing.CaseInsensitive, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
    static readonly EnumerationOptions Flat = new() { MatchCasing = MatchCasing.CaseInsensitive, IgnoreInaccessible = true };

    static FileInfo? Pick(string root, EnumerationOptions how) => new DirectoryInfo(root).EnumerateFiles("*.exe", how).Where(f => !NotGame.IsMatch(f.Name)).MaxBy(f => f.Length);

    /// Uma pasta com executável é um jogo; senão, cada subpasta com um é um jogo.
    public static (List<string> Roots, bool Shelf) Sort(string folder)
    {
        if (Pick(folder, Flat) != null) return ([folder], false);
        var inside = Directory.EnumerateDirectories(folder, "*", Flat).ToList();
        if (inside.Any(d => Inside.IsMatch(Path.GetFileName(d)))) return ([folder], false);
        return (inside, true);
    }

    static Game? Make(string root) => Pick(root, Deep) is not { } exe ? null : new()
    {
        Name = Regex.Replace(Path.GetFileName(root), @"[_\s]+", " ").Trim(), Root = root, Exe = Path.GetRelativePath(root, exe.FullName),
        Size = new DirectoryInfo(root).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Sum(f => f.Length),
    };

    public List<string> Add(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(folder)) throw new InvalidOperationException("Não achei essa pasta.");
        var (roots, shelf) = C.Shelves.Contains(Path.GetDirectoryName(folder) ?? "") ? ([folder], false) : Sort(folder);
        var added = Enter(roots, true);
        if (shelf && added.Count > 0 && !C.Shelves.Contains(folder)) Change(() => C.Shelves.Add(folder));
        return added;
    }

    List<string> Enter(IEnumerable<string> roots, bool asked)
    {
        HashSet<string> known;
        lock (gate) known = [.. C.Games.Select(g => g.Root), .. asked ? [] : C.Dropped];
        var fresh = roots.Where(r => !known.Contains(r)).Select(Make).OfType<Game>().ToList();
        if (fresh.Count == 0) return [];
        Change(() =>
        {
            fresh.RemoveAll(f => C.Games.Any(g => g.Root == f.Root)); // outra procura pode ter chegado antes
            C.Games.AddRange(fresh);
            C.Dropped.RemoveAll(d => fresh.Any(f => f.Root == d));
        });
        return [.. fresh.Select(g => g.Id)];
    }

    public (List<string> Added, List<string> Away) Refresh()
    {
        List<string> added = [], away = [];
        foreach (var shelf in C.Shelves.ToArray())
            if (Directory.Exists(shelf)) added.AddRange(Enter(Directory.EnumerateDirectories(shelf, "*", Flat), false));
            else away.Add(shelf);
        return (added, away);
    }

    public void Relocate(Game g, string root)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var exe = File.Exists(Path.Combine(root, g.Exe)) ? g.Exe : Make(root)?.Exe ?? throw new InvalidOperationException("Não achei o executável do jogo nessa pasta.");
        Change(() => (g.Root, g.Exe) = (root, exe));
    }

    public void SetExe(Game g, string file)
    {
        if (!File.Exists(file) || !file.StartsWith(g.Root + "/")) throw new InvalidOperationException("Escolha um executável dentro da pasta do jogo.");
        Change(() => g.Exe = Path.GetRelativePath(g.Root, file));
    }

    public void Remove(Game g) => Change(() => { C.Games.Remove(g); C.Dropped.Add(g.Root); }); // os saves, na pasta do Proton, ficam

    // ---- jogar ----

    /// O "Windows" do jogo, no disco do sistema.
    public static string Prefix(Game g) => Path.Combine(Data, "jogos", g.Id);

    public static string[] Words(string args) => [.. Regex.Matches(args, "\"([^\"]*)\"|\\S+").Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Value)];

    /// Abre o jogo e só volta quando ele fecha. Cada jogo tem o próprio "Windows" do Proton, no disco do sistema: num HD NTFS ele não funciona.
    public async Task Play(Game g, Action<string> say, Action live)
    {
        var exe = ExePath(g);
        if (!File.Exists(exe)) throw new InvalidOperationException("Não achei o jogo. Confira se o HD está conectado.");
        var prefix = Prefix(g);
        var first = !Directory.Exists(Path.Combine(prefix, "drive_c"));
        Directory.CreateDirectory(prefix);
        say(first ? "Preparando o jogo pela primeira vez. Pode baixar o Proton, que é grande, e demorar vários minutos." : "Abrindo pelo Proton");

        // Num scope do systemd, tudo o que o jogo abrir fica no mesmo grupo, e finalizar fecha o grupo inteiro.
        var info = new ProcessStartInfo("systemd-run") { WorkingDirectory = Path.GetDirectoryName(exe)!, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var x in (string[])["--user", "--scope", "--quiet", "--collect", "--unit=" + Unit, "-p", "TimeoutStopSec=10", "--", "umu-run", exe, .. Words(g.Args)]) info.ArgumentList.Add(x);
        var env = info.Environment;
        (env["WINEPREFIX"], env["GAMEID"], env["STORE"]) = (prefix, "umu-default", "none");
        env["XDG_CURRENT_DESKTOP"] = env["XDG_SESSION_DESKTOP"] = "mtlauncher"; // com "gamescope", o umu espera a janela da Steam
        if (Value("fps") is not "0" and var fps) env["DXVK_FRAME_RATE"] = env["VKD3D_FRAME_RATE"] = fps;

        var tail = new Queue<string>();
        using var log = TextWriter.Synchronized(new StreamWriter(Path.Combine(Data, "ultimo-jogo.log")) { AutoFlush = true });
        void Line(string? text)
        {
            if (text == null) return;
            log.WriteLine(text);
            lock (tail) { tail.Enqueue(text); if (tail.Count > 3) tail.Dequeue(); }
        }
        using var p = Process.Start(info)!;
        p.OutputDataReceived += (_, e) => Line(e.Data);
        p.ErrorDataReceived += (_, e) => Line(e.Data);
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        var closed = p.WaitForExitAsync();
        while (!closed.IsCompleted && !Running(exe)) await Task.WhenAny(closed, Task.Delay(1000));
        var at = Stopwatch.StartNew();
        await Task.WhenAny(closed, Task.Delay(4000)); // a janela do jogo costuma vir logo depois do processo
        if (closed.IsCompleted) { lock (tail) throw new InvalidOperationException($"O jogo fechou ao abrir. {string.Join(" ", tail)}"); }
        live();
        await closed;
        Change(() => { g.Played += (long)at.Elapsed.TotalSeconds; g.LastPlayed = DateTime.UtcNow; });
    }

    /// O Wine dá ao processo o nome do executável; o Linux guarda só os 15 primeiros bytes dele.
    public static bool Running(string exe)
    {
        var name = Short(Path.GetFileName(exe));
        foreach (var dir in Directory.EnumerateDirectories("/proc").Where(d => char.IsDigit(d[6])))
            try { if (File.ReadAllText(dir + "/comm").TrimEnd('\n').Equals(name, StringComparison.OrdinalIgnoreCase)) return true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // fechou agora
        return false;
    }

    public static string Short(string name)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(name);
        return System.Text.Encoding.UTF8.GetString(bytes, 0, Math.Min(15, bytes.Length));
    }

    public async Task End() => await Tool.Run("systemctl", 20, "--user", "stop", Unit);

    /// O mangoapp, que a sessão do Bazzite já deixa aberto, relê este arquivo quando ele muda.
    public static void Overlay(string kind)
    {
        if (Environment.GetEnvironmentVariable("MANGOHUD_CONFIGFILE") is { Length: > 0 } file)
            File.WriteAllText(file, kind switch { "fps" => "fps_only\n", "tudo" => "horizontal\nfps\nframetime\ncpu_stats\ncpu_temp\ngpu_stats\nram\n", _ => "no_display\n" });
    }
}
