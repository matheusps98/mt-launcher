using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

class Profile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public Dictionary<string, string> Values { get; set; } = [];
}

class Game
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Root { get; set; } = "";
    public string Exe { get; set; } = ""; // relativo a Root
    public string ProfileId { get; set; } = "equilibrado";
    public long Size { get; set; }
    public string Ssd { get; set; } = "";  // "", "parcial" ou "pronta"
    public int SsdPart { get; set; } // GB pedidos quando só uma parte vai para o SSD; 0 = o jogo inteiro
    public string LastDriver { get; set; } = "";
    public List<uint> Touched { get; set; } = []; // ajustes do driver que este launcher mudou
    public bool GpuPref { get; set; }
    public Tune? Tune { get; set; }
    public List<string> Cuts { get; set; } = []; // o que o jogador escolheu tirar (Analysis.All)
    public List<string> Wrote { get; set; } = []; // ajustes do jogo que este launcher mudou
    public bool Seen { get; set; } // a análise já foi mostrada
    public uint Volume { get; set; } // número do disco de Root, para achá-lo se a letra mudar
    public long Played { get; set; } // segundos com o jogo na frente, somando todas as partidas
    public DateTime? LastPlayed { get; set; }
    public bool Favorite { get; set; }
    public string Args { get; set; } = ""; // opções de abertura, como -dx11
    public string Store { get; set; } = ""; // endereço que pede à Steam ou à Epic para abrir o jogo
}

/// Leitura de um disco em MB/s: a última medida e a melhor de todas.
record Speed(double Now, double Best, DateTime At, string Verdict);

class Config
{
    public List<Game> Games { get; set; } = [];
    public List<string>? Shelves { get; set; } // pastas de jogos: cada subpasta nova delas entra na lista
    public List<string> Dropped { get; set; } = []; // jogos tirados da lista, para a procura não os trazer de volta
    public List<Profile> Profiles { get; set; } = Settings.Defaults();
    public string SsdRoot { get; set; } = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!, "LauncherSSD");
    public bool BigStart { get; set; } // abrir já em Big Picture
    public List<PhoneLink> Phones { get; set; } = []; // celulares que mandam o controle pela rede
    public string PcId { get; set; } = ""; // como os celulares reconhecem este PC
    public int PadHold { get; set; } = 5000; // ms segurando o botão Xbox; 0 desliga
    public bool Compares { get; set; } // já recebeu o perfil "Sem otimização"
    public bool Quiets { get; set; } // e o "Silencioso"
    public string BatteryProfile { get; set; } = ""; // perfil fora da tomada; vazio não troca
    public Dictionary<string, string> Shut { get; set; } = []; // programas que fecham ao jogar: processo e nome
    public string SavesTo { get; set; } = ""; // pasta da segunda cópia dos saves
    public Dictionary<uint, Speed> Speeds { get; set; } = []; // por número do disco
    public string RestorePlan { get; set; } = ""; // plano a devolver se o launcher fechar no meio do jogo
}

delegate void Report(string step, string state, string text, double? pct = null);

class Library
{
    const long GB = 1L << 30;
    /// Com uma pasta "data" ao lado do programa ele é portátil; instalado, usa a pasta do usuário.
    public static readonly string Data = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "data"))
        ? Path.Combine(AppContext.BaseDirectory, "data") : Local("MT Launcher");
    public static readonly string ArtDir = Path.Combine(Data, "art");
    static readonly string File_ = Path.Combine(Data, "config.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    static readonly EnumerationOptions Every = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
    public static readonly Regex NotGame = new("unins|setup|install|redist|crs-|crash(?!.?band)|dotnet|dxweb|helper|touchup|cleanup|report|anticheat|battleye|prereq", RegexOptions.IgnoreCase);

    public Config C;
    public readonly Art Art = new(ArtDir);
    public readonly HelperLink Admin = new();
    public readonly History History = new(Path.Combine(Data, "history.json"));
    public readonly string GpuName, DriverVersion;
    public readonly int GpuGen;
    public readonly Pc Pc;

    public Library()
    {
        Directory.CreateDirectory(ArtDir);
        C = File.Exists(File_) ? JsonSerializer.Deserialize<Config>(File.ReadAllText(File_))! : new();
        (GpuName, DriverVersion) = Gpu();
        GpuGen = Generation(GpuName);
        Pc = new(Math.Round(Tuner.Vram(), 1), GpuGen);
        if (!C.Compares && C.Profiles.All(p => p.Id != "puro")) C.Profiles.Add(Settings.Plain());
        if (!C.Quiets && C.Profiles.All(p => p.Id != "silencioso"))
            C.Profiles.Insert(C.Profiles.FindIndex(p => p.Id == "puro") is >= 0 and var at ? at : C.Profiles.Count, Settings.Quiet());
        C.Compares = C.Quiets = true;
        // Quem já jogava antes de o tempo ser somado começa com o que o histórico guardou.
        foreach (var g in C.Games.Where(g => g.LastPlayed == null && History.Of(g.Id).Count > 0))
            (g.Played, g.LastPlayed) = (History.Of(g.Id).Sum(m => (long)m.Seconds), History.Of(g.Id)[0].At);
        // Quem já tinha jogos: a pasta de onde saíram dois ou mais é uma pasta de jogos.
        C.Shelves ??= [.. C.Games.Where(g => g.Store == "").GroupBy(g => Path.GetDirectoryName(g.Root) ?? "", StringComparer.OrdinalIgnoreCase).Where(p => p.Count() > 1 && !Mixed.Contains(p.Key, StringComparer.OrdinalIgnoreCase)).Select(p => p.Key)];
        if (C.RestorePlan != "") Ultra.RestoreAfterCrash();
        RestorePlan();
    }

    public void Save()
    {
        File.WriteAllText(File_ + ".tmp", JsonSerializer.Serialize(C, Json));
        File.Move(File_ + ".tmp", File_, true);
    }

    /// A ordem da tela: favoritos, depois os jogados há menos tempo, depois os que ainda não foram abertos.
    public static IEnumerable<Game> Sorted(IEnumerable<Game> games) => games.OrderByDescending(g => g.Favorite).ThenByDescending(g => g.LastPlayed);

    // ---- máquina ----

    public static int Generation(string gpu) => Regex.Match(gpu, @"RTX (\d\d)\d\d\b") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0;

    /// Nome da placa NVIDIA e versão do driver. Sem NVIDIA, o nome vem vazio e a versão é a do vídeo que houver, para saber quando ela muda.
    public static (string Name, string Driver) Gpu()
    {
        var other = "";
        using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}")!;
        foreach (var name in cls.GetSubKeyNames().Where(n => n.All(char.IsDigit)))
        {
            using var k = cls.OpenSubKey(name);
            if (k?.GetValue("DriverDesc") is not string desc) continue;
            var version = (string)k.GetValue("DriverVersion", "")!;
            if (!desc.Contains("NVIDIA")) { if (other == "") other = version; continue; }
            var digits = version.Replace(".", "");
            return (desc, digits.Length < 5 ? "" : digits[^5..^2] + "." + digits[^2..]); // 32.0.16.2101 -> 621.01
        }
        return ("", other);
    }

    static string Local(string p) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), p);

    public static bool OnSystemDrive(string path) => Path.GetPathRoot(path)!.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase);

    public static long ShaderCache() => new[] { @"NVIDIA\DXCache", @"NVIDIA\GLCache", @"AMD\DxCache", @"..\LocalLow\Intel\ShaderCache", "D3DSCache" }.Select(Local).Where(Directory.Exists)
        .Sum(d => new DirectoryInfo(d).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true }).Sum(f => f.Length));

    const uint CacheSize = 0x00AC8497, CacheOn = 0x00198FFF;
    public static bool CacheUnlimited() => Nvapi.Read(null, CacheSize) == uint.MaxValue;
    public static void SetCacheUnlimited(bool on) => Nvapi.Apply(null, new Dictionary<uint, uint?> { [CacheSize] = on ? uint.MaxValue : null, [CacheOn] = on ? 1u : null });

    /// Versão do driver oficial da Microsoft para controles Xbox (xboxgip), ou "" se faltar.
    public static string XboxDriver()
    {
        var repo = Path.Combine(Environment.SystemDirectory, @"DriverStore\FileRepository");
        return Directory.EnumerateDirectories(repo, "xboxgip.inf_*").Select(d => Path.Combine(d, "xboxgip.sys")).Where(File.Exists)
            .Select(f => FileVersionInfo.GetVersionInfo(f)).Select(v => $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}.{v.FilePrivatePart}").Max() ?? "";
    }

    void RestorePlan()
    {
        if (C.RestorePlan == "") return;
        Settings.PowerCfg("/setactive " + C.RestorePlan);
        Ultra.DeletePlan();
        C.RestorePlan = "";
        Save();
    }

    // ---- jogos ----

    public Game Find(string id) => C.Games.First(g => g.Id == id);
    public Profile ProfileOf(Game g) => C.Profiles.FirstOrDefault(p => p.Id == g.ProfileId) ?? C.Profiles[0];

    /// O perfil com que o jogo abre agora: fora da tomada, o que a pessoa escolheu para isso.
    public Profile ProfileNow(Game g, bool battery) => battery && C.Profiles.Find(p => p.Id == C.BatteryProfile) is { } low ? low : ProfileOf(g);
    public string SsdDir(Game g) => Path.Combine(C.SsdRoot, g.Id);
    public string RootOf(Game g) => g.Ssd == "pronta" ? SsdDir(g) : g.Root;
    public string ExePath(Game g) => Path.Combine(RootOf(g), g.Exe);
    /// O arquivo que diz se o jogo está ao alcance: com só uma parte no SSD, ele ainda precisa do HD.
    public string Proof(Game g) => g.SsdPart > 0 ? Path.Combine(g.Root, g.Exe) : ExePath(g);

    static FileInfo[] Exes(string dir, int depth) =>
        [.. new DirectoryInfo(dir).EnumerateFiles("*.exe", new EnumerationOptions { RecurseSubdirectories = depth > 0, MaxRecursionDepth = depth })
            .Where(f => !NotGame.IsMatch(f.Name)).OrderByDescending(f => f.Length)];

    static string? Pick(string root) => Exes(root, 6).FirstOrDefault()?.FullName is { } exe ? Direct(root, exe) ?? exe : null;

    /// O programa da Paradox anota, na própria pasta, qual executável é o jogo. Nulo se este jogo já abre direto.
    public static string? Direct(string root, string exe)
    {
        if (!Path.GetFileName(exe).Equals("dowser.exe", StringComparison.OrdinalIgnoreCase)) return null;
        var dir = Path.GetDirectoryName(exe)!;
        try
        {
            using var note = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "launcher-settings.json")));
            if (note.RootElement.TryGetProperty("exeArgs", out var args) && args.GetArrayLength() > 0) return null; // daqui o jogo abre sem opções
            var game = Path.GetFullPath(Path.Combine(dir, note.RootElement.GetProperty("exePath").GetString()!));
            return game.StartsWith(Path.TrimEndingDirectorySeparator(root) + "\\", StringComparison.OrdinalIgnoreCase) && File.Exists(game) ? game : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException) { return null; }
    }

    HashSet<string> Known() => C.Games.Select(g => g.Root).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// Uma pasta com executável é um jogo; senão, cada subpasta é um jogo. Devolve quantos entraram.
    public async Task<int> Add(string folder)
    {
        var known = Known();
        var own = C.Shelves!.Contains(Path.GetDirectoryName(folder) ?? "", StringComparer.OrdinalIgnoreCase); // dentro de uma pasta de jogos, a pasta escolhida é um jogo
        var (found, many) = await Task.Run(() => own ? (Scan([folder], known), false) : (Scan(folder, known), Many(folder, known)));
        if (many && (found.Count > 0 || Holds(folder, known)) && !Mixed.Concat(C.Shelves!).Contains(folder, StringComparer.OrdinalIgnoreCase)) C.Shelves!.Add(folder);
        Enter(found);
        return found.Count;
    }

    /// Põe na lista o que ainda não está: duas procuras podem achar o mesmo jogo.
    List<Game> Enter(List<Game> found)
    {
        var known = Known();
        List<Game> fresh = [.. found.Where(g => known.Add(g.Root))];
        C.Games.AddRange(fresh);
        C.Dropped.RemoveAll(p => known.Contains(p));
        Save();
        return fresh;
    }

    /// O que a procura achou: jogos que entraram, os que ainda estão chegando ao disco e as pastas que não deram para ler.
    public record News(List<string> Added, List<string> Arriving, List<string> Away);
    Task<News>? looking;

    /// Procura jogos novos nas pastas de jogos. Uma procura por vez: quem pede no meio de uma recebe o resultado dela.
    public Task<News> Refresh() => looking is { IsCompleted: false } ? looking : looking = LookAround();

    async Task<News> LookAround()
    {
        var known = Known();
        known.UnionWith(C.Dropped);
        var shelves = C.Shelves!.Select(s => (Path: s, Probe: C.Games.Find(g => g.Root.StartsWith(s, StringComparison.OrdinalIgnoreCase)) is { } g ? Path.Combine(g.Root, g.Exe) : s)).ToList();
        List<string> arriving = [], away = [], gone = [];
        List<Game> found = [];
        foreach (var (shelf, probe) in shelves)
        {
            if (!await Drives.Answers(probe) || !await Task.Run(() => Directory.Exists(shelf))) { away.Add(shelf); continue; }
            found.AddRange(await Task.Run(() =>
            {
                known.UnionWith(Stores.All().Select(f => f.Root)); // esses entram por Adicionar jogos, para abrir pela loja
                gone.AddRange(known.Where(p => p.StartsWith(shelf, StringComparison.OrdinalIgnoreCase) && !Directory.Exists(p)));
                var fresh = Subfolders(shelf).Where(r => !known.Contains(r) && !Holds(r, known)).ToLookup(Arriving);
                arriving.AddRange(fresh[true].Select(r => Path.GetFileName(r)));
                return Scan(fresh[false], known);
            }));
        }
        // Tirado da lista e apagado do disco: se um dia voltar, é um jogo novo.
        if (C.Dropped.RemoveAll(p => gone.Contains(p, StringComparer.OrdinalIgnoreCase)) > 0) Save();
        return new([.. (found.Count > 0 ? Enter(found) : found).Select(g => g.Id)], arriving, away);
    }

    /// Jogos da Steam e da Epic que ainda não estão na lista.
    public List<Stores.Found> InStores()
    {
        var known = C.Games.Select(g => g.Root).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. Stores.All().Where(f => !known.Contains(f.Root))];
    }

    public async Task<int> AddStores()
    {
        var found = await Task.Run(() => InStores().Select(f => (f, exe: f.Exe is { } own && File.Exists(Path.Combine(f.Root, own)) ? Path.Combine(f.Root, own) : Pick(f.Root))).Where(x => x.exe != null)
            .Select(x => new Game { Name = x.f.Name, Root = x.f.Root, Exe = Path.GetRelativePath(x.f.Root, x.exe!), Size = SizeOf(x.f.Root), Store = x.f.Open }).ToList());
        C.Games.AddRange(found);
        Save();
        return found.Count;
    }

    /// Pastas com programas de todo tipo: nem toda subpasta nova delas é um jogo.
    static readonly string[] Mixed = [Path.GetPathRoot(Environment.SystemDirectory)!, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)];
    static readonly Regex Extras = new("^_|redist|directx", RegexOptions.IgnoreCase); // instaladores que vêm junto com os jogos
    static readonly Regex Partial = new(@"\.(!qb|!ut|bc!|aria2)$", RegexOptions.IgnoreCase); // pedaços de um download
    static readonly EnumerationOptions Readable = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    static bool Holds(string dir, HashSet<string> known) => known.Any(k => k.StartsWith(Path.TrimEndingDirectorySeparator(dir) + "\\", StringComparison.OrdinalIgnoreCase));
    static bool Many(string folder, HashSet<string> known) => Holds(folder, known) || Exes(folder, 0).Length == 0;
    static IEnumerable<string> Subfolders(string folder) => new DirectoryInfo(folder).EnumerateDirectories("*", new EnumerationOptions()).Where(d => !Extras.IsMatch(d.Name)).Select(d => d.FullName); // sem as ocultas, como a Lixeira do disco

    public static List<Game> Scan(string folder, HashSet<string> known) => Scan(Many(folder, known) ? Subfolders(folder) : [folder], known);

    static List<Game> Scan(IEnumerable<string> roots, HashSet<string> known) =>
        [.. from root in roots
            where !known.Contains(root) && !Holds(root, known)
            let exe = Pick(root)
            where exe != null
            select new Game { Name = new DirectoryInfo(root).Name, Root = root, Exe = Path.GetRelativePath(root, exe), Size = SizeOf(root) }];

    /// Ainda sendo copiado, baixado ou extraído: entrar agora guardaria o tamanho e talvez o executável errados.
    public static bool Arriving(string root)
    {
        var now = DateTime.UtcNow;
        (FileInfo? File, DateTime At) last = default;
        foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", Readable))
        {
            if (Partial.IsMatch(f.Name)) return true;
            var at = f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc;
            if (at > last.At && at <= now) last = (f, at);
        }
        if (last.File is null) return false;
        if (now - last.At < TimeSpan.FromSeconds(30)) return true;
        if (now - last.At > TimeSpan.FromHours(1)) return false; // nenhum arquivo leva tanto, e abrir um grande faz o antivírus conferi-lo
        try { using var h = File.OpenHandle(last.File.FullName, share: FileShare.Read); return false; } // um arquivo grande leva minutos: enquanto alguém grava nele, esta abertura falha
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return false; }
    }

    static long SizeOf(string root) => new DirectoryInfo(root).EnumerateFiles("*", Readable).Sum(f => f.Length);

    public async Task Relocate(Game g, string folder)
    {
        var (exe, size) = await Task.Run(() => (File.Exists(Path.Combine(folder, g.Exe)) ? Path.Combine(folder, g.Exe) : Pick(folder), SizeOf(folder)));
        if (exe is null) throw new InvalidOperationException("Não achei um executável de jogo nessa pasta.");
        Forget(g);
        if (!folder.Equals(g.Root, StringComparison.OrdinalIgnoreCase))
        {
            g.Store = ""; // a loja só conhece a pasta dela
            C.Dropped.Add(g.Root); // a pasta antiga, se ainda existir, é o mesmo jogo
            C.Dropped.RemoveAll(p => p.Equals(folder, StringComparison.OrdinalIgnoreCase));
        }
        var moved = !folder.Equals(g.Root, StringComparison.OrdinalIgnoreCase);
        (g.Root, g.Exe, g.Size) = (folder, Path.GetRelativePath(folder, exe), size);
        Save();
        if (moved && g.SsdPart > 0) await DropSsd(g, (_, _, _) => { }, default); // os atalhos da parte no SSD apontam para a pasta antiga
    }

    /// Um HD externo pode voltar com outra letra: segue o mesmo disco. Devolve a letra nova, ou nulo se nada mudou.
    public async Task<string?> FindMoved(Func<string, bool> ready)
    {
        var games = C.Games.ToList(); // a lista pode mudar enquanto os discos respondem
        var looked = await Task.Run(() => games.Where(g => ready(g.Root)).Select(g =>
        {
            var exe = Path.Combine(g.Root, g.Exe);
            return (Game: g, At: File.Exists(exe) ? exe : g.Volume != 0 ? Drives.Elsewhere(exe, g.Volume) : null);
        }).Where(x => x.At != null).Select(x => (x.Game, At: x.At!, Volume: Drives.Serial(x.At!))).ToList());
        string? letter = null;
        var changed = false;
        var moves = new Dictionary<char, char>();
        foreach (var (g, at, volume) in looked)
        {
            if (g.Volume != volume) (g.Volume, changed) = (volume, true);
            if (at.StartsWith(g.Root[..1], StringComparison.OrdinalIgnoreCase)) continue;
            SetGpuPref(g, false); // esse ajuste do Windows é pelo caminho; Jogar grava de novo no novo
            moves[char.ToUpperInvariant(g.Root[0])] = at[0];
            (g.Root, letter) = (at[..3] + g.Root[3..], at[..2]);
        }
        foreach (var list in new[] { C.Shelves!, C.Dropped })
            for (var i = 0; i < list.Count; i++)
                if (moves.TryGetValue(char.ToUpperInvariant(list[i][0]), out var to)) list[i] = to + list[i][1..];
        if (changed || letter != null) Save();
        return letter;
    }

    public void SetExe(Game g, string exe)
    {
        var rel = Path.GetRelativePath(RootOf(g), exe);
        if (rel.StartsWith("..") || Path.IsPathRooted(rel)) throw new InvalidOperationException("O executável precisa estar dentro da pasta do jogo.");
        RestoreQuality(g);
        Forget(g);
        g.Exe = rel;
        Save();
    }

    public void Remove(Game g)
    {
        if (g.Ssd != "") throw new InvalidOperationException("Apague primeiro a cópia no SSD, para seus saves voltarem ao HD.");
        try { RestoreQuality(g); } catch (Exception e) when (Unreachable(e)) { } // sem o HD não há onde devolver
        Forget(g);
        Art.Forget(g.Id);
        History.Forget(g.Id);
        Reads.Forget(g);
        C.Games.Remove(g);
        C.Dropped.Add(g.Root);
        Save();
    }

    /// Desfaz o que o launcher gravou no Windows e no driver para o executável atual.
    void Forget(Game g)
    {
        ApplyDriver(g, []);
        if (GpuName != "") Nvapi.DeleteOwnProfile(Path.GetFileName(g.Exe));
        SetGpuPref(g, false);
        File.Delete(IconFile(g));
    }

    static string IconFile(Game g) => Path.Combine(Data, g.Id + ".png");

    /// Ícone guardado em disco para aparecer mesmo com o HD desconectado.
    public string? IconOf(Game g)
    {
        if (!File.Exists(IconFile(g)))
        {
            if (!File.Exists(ExePath(g)) || Icon.ExtractIcon(ExePath(g), 0, 256) is not { } icon) return null;
            using (icon) using (var bmp = icon.ToBitmap()) bmp.Save(IconFile(g), ImageFormat.Png);
        }
        return "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(IconFile(g)));
    }

    // ---- cópia no SSD ----

    /// Copia só o que falta ou é mais novo na origem. Nunca apaga nada no destino.
    public static void CopyNewer(string from, string to, Action<long, long, double> progress, CancellationToken ct)
    {
        var work = new List<(FileInfo Src, string Dst)>();
        foreach (var f in new DirectoryInfo(from).EnumerateFiles("*", Every))
        {
            ct.ThrowIfCancellationRequested();
            if (f.Name.EndsWith(".launcher-part")) continue;
            var d = new FileInfo(Path.Combine(to, Path.GetRelativePath(from, f.FullName)));
            if (d.Exists && d.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue; // atalho para o próprio original (Part)
            var newer = d.Exists ? (f.LastWriteTimeUtc - d.LastWriteTimeUtc).TotalSeconds : double.MaxValue;
            if (newer > 2 || (Math.Abs(newer) <= 2 && f.Length != d.Length)) work.Add((f, d.FullName)); // 2 s = precisão do FAT/exFAT
        }
        long total = work.Sum(w => w.Src.Length), done = 0;
        var clock = Stopwatch.StartNew();
        var buffer = new byte[4 << 20];
        foreach (var (src, dst) in work)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            var part = dst + ".launcher-part";
            try
            {
                using (var i = src.OpenRead())
                using (var o = File.Create(part))
                    for (int n; (n = i.Read(buffer)) > 0;)
                    {
                        ct.ThrowIfCancellationRequested();
                        o.Write(buffer, 0, n);
                        progress(done += n, total, done / clock.Elapsed.TotalSeconds);
                    }
                File.SetLastWriteTimeUtc(part, src.LastWriteTimeUtc);
                File.SetCreationTimeUtc(part, src.CreationTimeUtc); // é por ela que se sabe o que o jogo gravou depois de instalado
                File.Move(part, dst, true);
            }
            finally { File.Delete(part); }
        }
    }

    /// Com part, só essa quantidade de GB vai para o SSD, e o resto do jogo continua no HD.
    public async Task CopyToSsd(Game g, int part, Action<long, long, double> progress, CancellationToken ct)
    {
        var dir = SsdDir(g);
        (var have, g.Size) = await Task.Run(() => (Directory.Exists(dir) ? SizeOf(dir) : 0, SizeOf(g.Root)));
        var need = g.SsdPart > 0 ? g.SsdPart * GB - have : g.Size - have; // continuar uma cópia parada segue o que foi pedido nela
        List<string>? rest = null;
        if (g.Ssd == "" && part > 0) (rest, need) = await Task.Run(() => Part.Choose(g.Root, Reads.Of(g), part * GB), ct);
        var free = new DriveInfo(Path.GetPathRoot(C.SsdRoot)!).AvailableFreeSpace;
        if (free < need + 10 * GB)
            throw new InvalidOperationException($"Falta espaço no SSD. {(rest == null && g.SsdPart == 0 ? "O jogo ocupa" : "Esta parte ocupa")} {Gb(need)}, há {Gb(free)} livres e o launcher deixa 10 GB de folga.");
        if (rest != null)
        {
            // Os atalhos vêm antes da cópia: dali em diante, o que falta copiar é só o que ainda não existe na pasta do SSD.
            await Task.Run(() => Erase(dir));
            try { await Part.Make(g.Root, dir, rest); }
            catch { await Task.Run(() => Erase(dir)); throw; }
            g.SsdPart = part;
        }
        g.Ssd = "parcial";
        Save();
        await Task.Run(() => CopyNewer(g.Root, dir, progress, ct));
        g.Ssd = "pronta";
        Save();
    }

    /// Leva de volta ao HD o que o jogo gravou (saves, configurações) e só então apaga a cópia.
    public async Task DropSsd(Game g, Action<long, long, double> progress, CancellationToken ct)
    {
        var dir = SsdDir(g);
        if (g.Ssd == "pronta")
        {
            if (!Directory.Exists(g.Root)) throw new InvalidOperationException($"Conecte o HD com a pasta {g.Root}. Os saves da cópia precisam voltar para lá antes de apagar.");
            await Task.Run(() => CopyNewer(dir, g.Root, progress, ct));
        }
        await Task.Run(() => Erase(dir));
        (g.Ssd, g.SsdPart) = ("", 0);
        Save();
    }

    /// Apaga a pasta de um jogo no SSD. Dos atalhos para o HD, some só o atalho.
    internal static void Erase(string dir)
    {
        if (!Guid.TryParse(new DirectoryInfo(dir).Name, out _)) throw new InvalidOperationException("Pasta inesperada no SSD: " + dir);
        if (Directory.Exists(dir)) Clear(new(dir));
        // Escrito à mão para nunca entrar num atalho: do outro lado estão os arquivos do HD.
        static void Clear(DirectoryInfo d)
        {
            foreach (var f in d.EnumerateFileSystemInfos())
                if (f is DirectoryInfo sub && !sub.Attributes.HasFlag(FileAttributes.ReparsePoint)) Clear(sub);
                else f.Delete();
            d.Delete();
        }
    }

    static string Gb(long b) => (b / (double)GB).ToString("0.0", new System.Globalization.CultureInfo("pt-BR")) + " GB";

    // ---- qualidade do jogo ----

    static string Originals(Game g) => Path.Combine(Data, "originais", g.Id + ".ini");
    static bool Unreachable(Exception e) => e is IOException or UnauthorizedAccessException or InvalidOperationException;
    public static bool Tuned(Game g) => File.Exists(Originals(g));

    // shortcut: com o launcher portátil em dois computadores, um jogo que guarda os ajustes na pasta do usuário (Unreal, Cities)
    // tem uma cópia só dos originais; volte aos originais num computador antes de otimizar no outro.
    Spot SpotOf(Game g) => Tuner.For(ExePath(g))?.At(ExePath(g)) ?? Analysis.Look(RootOf(g), ExePath(g), Pc).At ?? throw new FileNotFoundException();

    /// Até a 1.4.0 o launcher só mudava os ajustes do nível, e não anotava quais.
    List<string> Wrote(Game g) => g.Wrote.Count > 0 || !Tuned(g) || Tuner.For(ExePath(g)) is not { } r ? g.Wrote : [.. Tuner.Values(r, new() { Level = 0, Goal = 60 }, Pc).Keys];

    bool RestoreQuality(Game g)
    {
        if (!Tuned(g)) return false;
        Tuner.Restore(SpotOf(g), Originals(g), Wrote(g));
        g.Wrote = [];
        Save();
        return true;
    }

    static string[] CutsOf(Game g, Profile p) => p.Id == "puro" ? [] : [.. g.Cuts];

    /// Quantos dos cortes em uso o jogador escolheu; o nível Mínimo pode ter posto mais um.
    static int Chosen(Game g, string[] cuts) => cuts.Intersect(g.Cuts).Count();

    /// Devolve os ajustes originais dos jogos em que nada mais mexe neles. Com o HD desconectado, fica para quando o jogo abrir.
    public void SettleQuality()
    {
        foreach (var g in C.Games.Where(g => Tuned(g) && Settings.Get(ProfileOf(g), "tune") == "0" && Settings.Get(ProfileOf(g), "shaders") != "on" && CutsOf(g, ProfileOf(g)).Length == 0).ToList())
            try { RestoreQuality(g); } catch (Exception e) when (Unreachable(e)) { }
    }

    /// Olha a pasta do jogo e diz o que dá para tirar dele neste computador.
    public Found Analyze(Game g)
    {
        g.Seen = true;
        Save();
        return Analysis.Look(RootOf(g), ExePath(g), Pc);
    }

    public void SetCuts(Game g, string[] cuts)
    {
        g.Cuts = [.. Analysis.All.Select(c => c.Id).Intersect(cuts)];
        if (g.Tune != null) g.Tune.Top = Tuner.Names.Length - 1; // o que era pesado antes pode caber agora
        Save();
    }

    /// Deixa o jogo no nível certo para este computador e tira o que o jogador escolheu. Level diz se o launcher escolheu o nível.
    public (bool Level, string[] Cuts) Quality(Game g, Profile p, string exe, Report report)
    {
        var goal = int.Parse(Settings.Get(p, "tune"));
        try
        {
            var recipe = goal == 0 ? null : Tuner.For(exe);
            var cuts = CutsOf(g, p);
            var shaders = Settings.Get(p, "shaders") == "on";
            if (recipe is null && cuts.Length == 0 && !shaders)
            {
                if (goal == 0) report("quality", RestoreQuality(g) ? "ok" : "skip", "Ajustes do próprio jogo");
                else report("quality", "skip", "Este jogo ainda não tem ajuste automático");
                return (false, []);
            }
            Dictionary<string, string> values = [];
            List<string> done = [];
            if (recipe != null)
            {
                if (g.Tune?.Goal != goal || g.Tune.Pc != Pc.ToString()) g.Tune = new() { Goal = goal, Level = Tuner.Start(Pc, goal), Pc = Pc.ToString() };
                values = Tuner.Values(recipe, g.Tune, Pc);
                done.Add($"nível {g.Tune.Name}, mirando {goal} FPS");
                if (g.Tune.Level == 0 && !recipe.Scales && !cuts.Contains(Analysis.Screen))
                {
                    cuts = [.. cuts, Analysis.Screen];
                    done.Add("tela em baixa resolução");
                }
            }
            if (cuts.Length > 0 || shaders)
            {
                report("quality", "run", "Vendo o que este jogo permite");
                var found = Analysis.Look(RootOf(g), exe, Pc);
                if (found.At is null && (shaders || cuts.Any(c => c != Analysis.Screen)) && found.Why == Analysis.Later) throw new FileNotFoundException();
                cuts = [.. cuts.Where(found.Cuts.ContainsKey)];
                foreach (var (key, value) in cuts.SelectMany(c => found.Cuts[c])) values[key] = value; // o corte ganha do nível
                if (Chosen(g, cuts) is > 0 and var n) done.Add(n == 1 ? "1 corte ligado" : $"{n} cortes ligados");
                if (shaders && found.At is { Form: Layout.Unreal })
                {
                    foreach (var (key, value) in Analysis.Shaders) values[key] = value;
                    done.Add("shaders criados no carregamento");
                }
            }
            if (values.Count == 0) RestoreQuality(g); // sobrou no máximo a resolução da tela
            else
            {
                var was = Wrote(g);
                g.Wrote = [.. was.Union(values.Keys)]; // anotado antes de gravar: se o launcher cair no meio, ainda dá para desfazer
                Save();
                Tuner.Apply(SpotOf(g), Originals(g), was, values);
                g.Wrote = [.. values.Keys];
            }
            Save();
            if (done.Count == 0) { report("quality", "ok", "Ajustes do próprio jogo"); return (false, []); }
            var text = string.Join(", ", done);
            report("quality", "ok", char.ToUpper(text[0]) + text[1..]);
            return (recipe != null, cuts);
        }
        catch (Exception e) when (Unreachable(e))
        {
            report("quality", "warn", (e is FileNotFoundException or DirectoryNotFoundException ? "O jogo ainda não criou o arquivo de ajustes. Ele abre como está, e na próxima vez o launcher ajusta"
                : "Não deu para mudar a qualidade: " + e.Message.TrimEnd('.')) + ".");
            return (false, [.. CutsOf(g, p).Where(c => c == Analysis.Screen)]);
        }
    }

    // ---- jogar ----

    void ApplyDriver(Game g, Dictionary<uint, uint> want)
    {
        if (want.Count == 0 && g.Touched.Count == 0) return;
        var values = g.Touched.ToDictionary(id => id, _ => (uint?)null);
        foreach (var (id, v) in want) values[id] = v;
        Nvapi.Apply(Path.GetFileName(g.Exe), values);
        g.Touched = [.. want.Keys];
        Save();
    }

    void SetGpuPref(Game g, bool on)
    {
        if (!on && !g.GpuPref) return;
        using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences");
        foreach (var exe in new[] { Path.Combine(g.Root, g.Exe), Path.Combine(SsdDir(g), g.Exe) })
        {
            var rest = Regex.Replace(k.GetValue(exe) as string ?? "", @"GpuPreference=\d;", "");
            if (on) rest += "GpuPreference=2;";
            if (rest == "") k.DeleteValue(exe, false); else k.SetValue(exe, rest);
        }
        g.GpuPref = on;
        Save();
    }

    /// Mede o disco do jogo. A conferência antecipada para antes, porque dividiria o disco com a medida.
    public async Task Measure(Game g)
    {
        if (vetting is { } last) { last.Stop.Cancel(); await last.Work; }
        if (!await Drives.Answers(Path.Combine(g.Root, g.Exe), 15000)) throw new InvalidOperationException($"O disco {g.Root[..2]} não está respondendo.");
        double now;
        try { now = await Task.Run(() => Drives.Speed(g.Root)).WaitAsync(TimeSpan.FromSeconds(30)); }
        catch (TimeoutException) { throw new InvalidOperationException($"O disco {g.Root[..2]} parou de responder durante a medida. Confira o cabo e a porta USB e faça uma cópia do que importa."); }
        catch (IOException) { throw new InvalidOperationException($"O disco {g.Root[..2]} falhou durante a leitura. Confira o cabo e a porta USB e faça uma cópia do que importa."); }
        var disk = Drives.Serial(g.Root);
        var best = C.Speeds.GetValueOrDefault(disk)?.Best ?? 0;
        C.Speeds[disk] = new(now, Math.Max(now, best), DateTime.Now, Drives.Verdict(now, best));
        Save();
    }

    (string Game, CancellationTokenSource Stop, Task Work)? vetting;

    /// Adianta a conferência do antivírus. Vale já na escolha do jogo, para estar pronta quando apertarem Jogar; repetida, leva menos de 1 s.
    public void Vet(Game g, Action<double>? report = null)
    {
        var last = vetting;
        if (last?.Game == g.Id && !last.Value.Work.IsCompleted) return;
        last?.Stop.Cancel();
        var stop = new CancellationTokenSource();
        var on = Settings.Get(ProfileOf(g), "ram") != "0" && !OnSystemDrive(Proof(g));
        vetting = (g.Id, stop, Task.Run(async () =>
        {
            if (last != null) await last.Value.Work; // um jogo por vez, para não dobrar a fila do HD ao passar por vários
            try { if (on && !stop.IsCancellationRequested) Reads.Vet(g.Root, Proof(g), stop.Token, report); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // HD desconectado
            report?.Invoke(1); // acabou ou parou no meio: a tela tira o aviso
        }));
    }

    public async Task Play(Game g, Report report)
    {
        var p = ProfileNow(g, Ultra.OnBattery);
        var exe = ExePath(g);
        foreach (var file in new[] { Proof(g), exe }.Distinct())
        {
            if (!await Drives.Answers(file, 15000)) throw new InvalidOperationException($"O disco {file[..2]} não está respondendo. Desconecte o cabo, espere 10 segundos e ligue de novo.");
            if (!await Task.Run(() => File.Exists(file))) throw new InvalidOperationException($"Não achei {file}. Conecte o HD ou aponte a nova pasta do jogo.");
        }
        Vet(g);
        report("files", "ok", (p == ProfileOf(g) ? "" : $"Fora da tomada, com o perfil {p.Name}. ") + (g.Ssd != "pronta" ? "Abrindo de " + g.Root : g.SsdPart > 0 ? $"Abrindo com {g.SsdPart} GB no SSD e o resto no HD" : "Abrindo da cópia no SSD"));

        var (tuned, cuts) = await Task.Run(() => Quality(g, p, exe, report));
        try
        {
            var want = Settings.Driver(p, GpuGen);
            if (tuned || cuts.Contains("res")) want.Remove(Settings.SrMode); // o modo do DLSS já foi escolhido no próprio jogo
            if (GpuName != "") ApplyDriver(g, want);
            SetGpuPref(g, Settings.Get(p, "gpu") == "nvidia");
            if (GpuName == "") report("driver", "skip", "Sem placa NVIDIA, os ajustes de driver ficam de fora");
            else report("driver", "ok", $"Perfil {p.Name}: {want.Count} ajustes gravados no driver");
        }
        catch (InvalidOperationException e) { report("driver", "warn", e.Message + ". O jogo abre sem os ajustes do driver."); }

        report("shaders", "ok", g.LastDriver == "" ? "Primeira vez aqui: o jogo ainda vai compilar shaders"
            : g.LastDriver == DriverVersion ? "Cache aproveitado, driver igual ao da última vez"
            : $"O driver mudou de {g.LastDriver} para {DriverVersion}: o jogo vai recompilar shaders");

        var closed = new CancellationTokenSource();
        try
        {
            await Boost(g, p, exe, report);
            // Além de metade da RAM livre, o próprio jogo expulsaria o que foi lido.
            var budget = Math.Min(long.Parse(Settings.Get(p, "ram")) * GB, (long)new Microsoft.VisualBasic.Devices.ComputerInfo().AvailablePhysicalMemory / 2);
            var ahead = budget > 0 && !OnSystemDrive(exe) && Reads.Works(g.Root);
            if (budget == 0) report("ram", "skip", "Desligada neste perfil");
            else if (OnSystemDrive(exe)) report("ram", "skip", g.Ssd == "pronta" && g.SsdPart > 0 ? "Desnecessária, o que ele lê ao abrir já está no SSD" : "Desnecessária, o jogo está no SSD");
            else if (!ahead) report("ram", "skip", "Este Windows ou este disco não anota o que o jogo lê");
            else report("ram", "ok", Reads.Of(g).Length is > 0 and var count ? $"Lendo {count} arquivos na frente do jogo, até {Gb(budget)} da memória livre" : "Nesta vez o launcher anota o que o jogo lê; na próxima, lê na frente dele");

            report("start", "run", "Abrindo o jogo");
            if (cuts.Contains(Analysis.Screen)) Display.Lower();
            Ultra.Hold(false);
            open = new(RootOf(g), exe);
            if (ahead) Reads.Run(g, budget, DateTime.UtcNow, closed.Token);
            try
            {
                if (g.Store != "") Process.Start(new ProcessStartInfo(g.Store) { UseShellExecute = true })?.Dispose();
                else
                {
                    using var first = Process.Start(new ProcessStartInfo(exe, g.Args) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
                    if (first != null) open.Started(first.Id);
                }
            }
            catch (Win32Exception e) { throw new InvalidOperationException("O Windows não abriu o jogo: " + e.Message); }
            g.LastDriver = DriverVersion;
            Save();
            var limit = GpuName == "" ? 0 : int.Parse(Settings.Get(p, "fps")); // quem limita é o driver NVIDIA
            var label = p.Name + (limit == 0 ? "" : $", até {limit} FPS") + (tuned ? $", nível {g.Tune!.Name}" : "") + (Chosen(g, cuts) is > 0 and var n ? n == 1 ? ", 1 corte" : $", {n} cortes" : "");
            var cap = Math.Min(Tuner.Hz(), limit == 0 ? int.MaxValue : limit);
            var goal = tuned ? Math.Min(cap, g.Tune!.Goal) : cap; // com nível automático, o jogo também é limitado na meta
            match = (g.Id, new(label, goal), tuned ? g.Tune : null, cap);
            await Follow(open, match.Value.Log, goal, g.Store != "" ? 120 : 30, p, report);
        }
        finally { closed.Cancel(); vetting?.Stop.Cancel(); open = null; GameWindow = 0; EndSession(); }
    }

    /// Deixa o Windows por conta do jogo. EndSession desfaz tudo o que for ligado aqui.
    async Task Boost(Game g, Profile p, string exe, Report report)
    {
        bool ultra = Settings.Get(p, "ultra") == "on", stats = Settings.Get(p, "ov") != "off";
        var plan = Settings.Get(p, "plan");
        var shut = p.Id == "puro" ? [] : C.Shut;
        if (!ultra && !stats && plan == "" && shut.Count == 0) { report("system", "skip", "Sem mudanças neste perfil"); return; }
        report("system", "run", "Preparando o Windows");
        List<string> done = [], missing = [];
        if (shut.Count > 0)
        {
            var (gone, stayed) = await Ultra.Shut(shut.Keys);
            if (gone > 0) done.Add(gone == 1 ? "1 programa fechado" : $"{gone} programas fechados");
            missing.AddRange(stayed.Select(name => name + " não fechou"));
        }
        var admin = (ultra || stats) && await Admin.Connect();
        if ((ultra || stats) && !admin) missing.Add("sem a permissão de administrador, FPS e ventoinhas ficam de fora");
        try
        {
            if (ultra && plan == "") plan = await Task.Run(Ultra.CreatePlan);
            if (plan != "" && Settings.ActivePlan() is var before)
            {
                C.RestorePlan = before; // também marca que há o que desfazer se o launcher cair
                Save();
                Settings.PowerCfg("/setactive " + plan);
                done.Add(ultra ? "energia no máximo" : "plano de energia trocado");
            }
        }
        catch (InvalidOperationException e) { missing.Add(e.Message.TrimEnd('.')); }
        if (ultra)
        {
            Admin.Send("ultra on");
            if (admin && await Admin.Until(s => s.Ultra, 4000)) done.Add("ventoinhas no modo mais forte");
            if (await Task.Run(() => Ultra.SlowOthers(RootOf(g), Path.GetFileNameWithoutExtension(exe))) is > 0 and var n) done.Add($"{n} programas em modo econômico");
            if (Ultra.LowMemory && await Task.Run(() => Ultra.FreeMemory(RootOf(g))) is var freed and > 300L << 20) done.Add($"{freed / (double)(1L << 30):0.0} GB de memória liberados");
        }
        if (Ultra.OnBattery && p == ProfileOf(g)) missing.Add("o notebook está na bateria, ligue na tomada para ter o desempenho máximo");
        var text = string.Join(", ", done.Concat(missing));
        report("system", missing.Count > 0 ? "warn" : "ok", text == "" ? "Pronto" : char.ToUpper(text[0]) + text[1..]);
    }

    GameTree? open;
    (string Game, MatchLog Log, Tune? Tune, int Cap)? match;
    public IntPtr GameWindow { get; private set; }
    public Overlay? Stats { get; private set; }
    public Action<string>? Tell; // recado por cima do jogo

    /// Pede para o jogo fechar, como no X da janela, e encerra à força em 8 s se ele não atender. Quem estava bem e parou de
    /// responder ao pedido está fechando e ganha até 30 s: o Cities leva 16 s, e cortar antes estraga o arquivo de ajustes dele.
    public async Task EndGame()
    {
        if (open is not { } game) return;
        game.Ending = true; // se o jogo ainda nem abriu, deixa de esperar por ele
        // Só programas da pasta do jogo: o da loja, que mora em outro lugar, fica aberto.
        void Each(Action<Process> act)
        {
            game.Look();
            foreach (var id in game.Mine)
                try { using var p = Process.GetProcessById(id); act(p); }
                catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException) { } // protegido ou já fechou
        }
        var fine = !game.Busy(); // já travado, ou ainda sem janela, não há o que esperar
        Each(p => p.CloseMainWindow());
        var clock = Stopwatch.StartNew();
        for (var busy = TimeSpan.Zero; game.Mine.Length > 0 && clock.Elapsed.TotalSeconds < 30 && (clock.Elapsed - busy).TotalSeconds < 8;)
        {
            await Task.Delay(250);
            game.Look();
            if (fine && game.Busy()) busy = clock.Elapsed;
        }
        Each(p => p.Kill());
        await Task.Delay(300);
        game.Look();
        if (game.Mine.Length > 0) throw new InvalidOperationException("O Windows não deixou finalizar este jogo. Feche pelo menu dele.");
    }

    public void EndSession()
    {
        Display.Back();
        Admin.Send("ultra off");
        Ultra.RestoreOthers();
        RestorePlan();
        Ultra.Reopen();
        if (match is not { } played) return;
        match = null;
        if (played.Log.Playing > 0 && C.Games.Find(g => g.Id == played.Game) is { } mine)
        {
            (mine.Played, mine.LastPlayed) = (mine.Played + played.Log.Playing, DateTime.Now);
            Save();
        }
        if (played.Log.Finish() is not { } done) return;
        History.Add(played.Game, done);
        if (played.Tune is not { } tune) return;
        if (Ultra.OnBattery) tune.Note = "Na bateria o notebook rende menos, então esta partida não mudou o nível.";
        else Tuner.Learn(tune, done, played.Cap);
        Save();
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);

    /// Minimizado, o launcher ainda pode estar com o foco, e o jogo abriria sem ouvir teclado e controle.
    static void HandOver(IntPtr game)
    {
        var front = GetForegroundWindow();
        GetWindowThreadProcessId(front, out var pid);
        if (game != 0 && pid == Environment.ProcessId && IsIconic(front)) Turn.Give(game);
    }

    // shortcut: se o programa da loja já estava aberto antes, não dá para saber que foi este jogo que o chamou;
    // nesse caso, aponte o .exe do jogo em "Trocar executável".
    async Task Follow(GameTree game, MatchLog log, int cap, int wait, Profile p, Report report)
    {
        var clock = Stopwatch.StartNew();
        TimeSpan early = TimeSpan.FromMinutes(2), patience = TimeSpan.FromMinutes(10), seen = default;
        var pid = 0;
        var note = "";
        bool Running()
        {
            game.Look();
            using var main = game.Main(pid);
            GameWindow = main?.MainWindowHandle ?? 0;
            if (main is null) return false;
            seen = clock.Elapsed;
            HandOver(GameWindow);
            if (main.Id == pid) return true;
            Admin.Send("fps " + (pid = main.Id));
            if (Settings.Get(p, "prio") == "alta")
                try { main.PriorityClass = ProcessPriorityClass.High; }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException) { note = " (o Windows não deixou subir a prioridade)"; }
            return true;
        }
        // O executável saiu cedo e deixou o programa da loja aberto: o jogo ainda vem.
        bool Coming() => game is { Outside: true, Moved: false, Ending: false } && seen < early && clock.Elapsed - seen < patience;
        async Task Second()
        {
            if (game.Moved || clock.Elapsed > early) { await Task.Delay(1000); return; }
            // Entre um e outro pode haver um programa que dura menos de um segundo; perdê-lo de vista é perder o jogo.
            for (int i = 0; i < 10; i++) { await Task.Delay(100); game.Look(); }
        }

        for (int i = 0; i < wait && !Running() && !Coming(); i++) await Second(); // a loja pode precisar abrir e atualizar antes
        if (pid == 0 && !Coming()) { report("start", "warn", wait > 30 ? "A loja não abriu o jogo" : "O jogo fechou logo depois de abrir"); return; }
        report("start", "live", "Jogo aberto" + note);
        using var overlay = Stats = Settings.Get(p, "ov") is var style && style != "off" ? new Overlay(style, Settings.Get(p, "ovpos"), () => Admin.Last, () => GameWindow, cap) : null;
        overlay?.Show();
        var alarm = new Alarm();
        for (bool on; (on = Running()) || Coming(); await Second())
        {
            if (!on) continue;
            var (now, helper) = (global::Stats.Read(), Admin.Last);
            log.Add(helper, now, game.Front);
            if (game.Front && alarm.Next(now, helper?.CpuTemp ?? 0, Ultra.OnBattery) is { } text) Tell?.Invoke(text);
        }
        Stats = null;
        report("start", "ok", "Jogo fechado");
    }
}
