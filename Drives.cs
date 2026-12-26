using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;

/// Um HD travado prende quem pergunta algo a ele, às vezes por minutos. Aqui a pergunta vai numa linha à parte e tem hora para acabar.
static class Drives
{
    /// Quanto a tela espera por um disco. Um HD em repouso costuma acordar antes disso, mas na abertura do launcher a espera é menor: a tela aparece e se completa depois.
    public const int Patience = 5000, Opening = 1500;
    static readonly Dictionary<string, (Task Ask, long At)> asked = new(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> late = new(StringComparer.OrdinalIgnoreCase); // discos dados como parados

    /// Um disco que tinha passado da hora respondeu.
    public static event Action? Back;

    /// Falso se o disco do arquivo não responder a tempo. Um disco desconectado responde: diz que o arquivo não existe.
    public static Task<bool> Answers(string file, int ms = Patience) => Answers(Path.GetPathRoot(file)!, ms, () => Touch(file));

    public static async Task<bool> Answers(string root, int ms, Action probe)
    {
        (Task Ask, long At) last;
        lock (asked)
            if (!asked.TryGetValue(root, out last) || last.Ask.IsCompleted) // uma pergunta por disco: insistir só encheria a fila dele
            {
                asked[root] = last = (Task.Factory.StartNew(probe, TaskCreationOptions.LongRunning), Environment.TickCount64);
                _ = last.Ask.ContinueWith(_ => { bool was; lock (asked) was = late.Remove(root); if (was) Back?.Invoke(); }, TaskScheduler.Default);
            }
        var left = (int)Math.Max(0, ms - (Environment.TickCount64 - last.At));
        await Task.WhenAny(last.Ask, Task.Delay(left));
        lock (asked)
        {
            if (last.Ask.IsCompleted) return true;
            late.Add(root);
            return false;
        }
    }

    public record Place(string Name, string Path, bool File);

    /// Um nível de pastas, para escolher pelo controle. Caminho vazio: os discos e a pasta da pessoa. Up vazio leva aos discos.
    public static async Task<(string Path, string Up, List<Place> Places)> Look(string path, bool exes)
    {
        if (path == "")
        {
            async Task<Place?> Disk(DriveInfo d)
            {
                if (!await Answers(d.Name, Opening, () => _ = d.IsReady)) return null;
                try { return new($"{await Task.Run(() => d.VolumeLabel)} ({d.Name[..2]})".Trim(), d.Name, false); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } // leitor sem cartão
            }
            var disks = await Task.WhenAll(DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Network).Select(Disk));
            return ("", "", [.. disks.OfType<Place>(), new("Sua pasta no Windows", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), false)]);
        }
        if (!await Answers(Path.GetPathRoot(path)!, Patience, () => Directory.Exists(path))) throw new InvalidOperationException("O disco ainda não respondeu. Espere alguns segundos e tente de novo.");
        if (!await Task.Run(() => Directory.Exists(path))) throw new InvalidOperationException("Não achei essa pasta.");
        var skip = new EnumerationOptions { IgnoreInaccessible = true }; // já deixa de fora o que é oculto ou do sistema
        // shortcut: só os 500 primeiros de cada nível; se alguém tiver mais jogos que isso numa pasta, buscar aos poucos
        IEnumerable<Place> List(IEnumerable<string> found, bool file) => found.Order(StringComparer.CurrentCultureIgnoreCase).Take(500).Select(p => new Place(Path.GetFileName(p), p, file));
        return await Task.Run(() => (path, Path.GetDirectoryName(path) ?? "", (List<Place>)[.. List(Directory.EnumerateDirectories(path, "*", skip), false), .. exes ? List(Directory.EnumerateFiles(path, "*.exe", skip), true) : []]));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetVolumeInformationW(string root, IntPtr name, int nameSize, out uint serial, IntPtr longest, IntPtr flags, IntPtr system, int systemSize);

    /// Número do disco, que continua o mesmo quando a letra muda. 0 se não der para ler.
    public static uint Serial(string path) => GetVolumeInformationW(Path.GetPathRoot(path)!, 0, 0, out var serial, 0, 0, 0, 0) ? serial : 0;

    /// O mesmo arquivo, no mesmo disco, com outra letra. Exigir o mesmo disco evita abrir uma cópia velha do jogo que esteja em outro.
    public static string? Elsewhere(string path, uint serial) =>
        DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable).Select(d => d.Name + path[3..])
            .FirstOrDefault(p => Answers(p, Opening).Result && Serial(p) == serial && File.Exists(p));

    /// Falhas de disco que o Windows anotou: conexão USB reiniciada (129), leitura refeita ou perdida (153 e 51), setor ruim (7) ou disco avisando que vai parar (52).
    /// O registro não diz de forma confiável qual é o disco: o número dele muda ao reconectar.
    static IEnumerable<(int Id, DateTime At)> Slips(int days)
    {
        using var log = new EventLogReader(new EventLogQuery("System", PathType.LogName,
            $"*[System[(Provider[@Name='UASPStor'] and EventID=129 or Provider[@Name='disk'] and (EventID=7 or EventID=51 or EventID=52 or EventID=153)) and TimeCreated[timediff(@SystemTime) <= {days * 86400000L}]]]") { ReverseDirection = true });
        for (; log.ReadEvent() is { } e; e.Dispose()) yield return (e.Id, e.TimeCreated ?? default);
    }

    /// Houve falha séria, ou várias, no último dia.
    public static bool Failing()
    {
        try { var slips = 0; return Slips(1).Any(e => e.Id is 7 or 52 || ++slips == 3); } // uma ou outra leitura refeita acontece quando o HD acorda
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException) { return false; }
    }

    /// Quantas falhas nos últimos 30 dias, e quando foi a última.
    public static (int Count, DateTime? Last) Faults()
    {
        try { var all = Slips(30).ToList(); return (all.Count, all.Count == 0 ? null : all[0].At); }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException) { return (0, null); }
    }

    const int Block = 1 << 20;

    /// Leitura em sequência, direto do disco, em MB/s. Lê um trecho de um arquivo grande por no máximo 3 s, um pedaço por vez, para não forçar um HD que já esteja mal.
    public static double Speed(string root)
    {
        var limit = Stopwatch.StartNew();
        FileInfo? file = null;
        foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true }))
        {
            if (f.Length > (file?.Length ?? 0)) file = f;
            if (file?.Length >= 512L * Block || limit.ElapsedMilliseconds > 5000) break;
        }
        if (file is null || file.Length < 48L * Block) throw new InvalidOperationException("Este jogo não tem um arquivo grande o bastante para medir.");
        using var h = File.OpenHandle(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, Direct);
        var page = GC.AllocateUninitializedArray<byte>(Block + 4096, pinned: true);
        var part = page.AsMemory((int)(-Marshal.UnsafeAddrOfPinnedArrayElement(page, 0) & 4095), Block);
        var blocks = file.Length / Block;
        var from = Random.Shared.NextInt64(Math.Max(1, blocks - 256)); // repetir o mesmo trecho mediria a memória do próprio HD
        const int Warm = 8; // os primeiros incluem o HD acordar e achar o lugar
        var clock = new Stopwatch();
        long read = 0;
        for (var i = 0; i < 256 && from + i < blocks && clock.ElapsedMilliseconds < 3000; i++)
        {
            if (i == Warm) clock.Start();
            var n = RandomAccess.Read(h, part.Span, (from + i) * Block);
            if (i >= Warm) read += n;
        }
        return read / 1e6 / clock.Elapsed.TotalSeconds;
    }

    /// O fim de um HD lê na metade da velocidade do começo, então só menos que isso conta como queda.
    public static string Verdict(double now, double best) =>
        now < best * .4 ? $"Bem abaixo dos {best:0} MB/s que este disco já alcançou. Meça de novo; se repetir, troque de porta ou de cabo e faça uma cópia do que importa."
        : now < 50 ? "Lento até para um HD. Se ele for externo, tente outra porta, de preferência USB 3, ou outro cabo."
        : now < 250 ? "Normal para um HD."
        : "Velocidade de SSD.";

    const FileOptions Direct = (FileOptions)0x20000000; // FILE_FLAG_NO_BUFFERING

    /// Lê direto do disco: o que está na memória do Windows responde mesmo com o HD travado.
    static void Touch(string file)
    {
        try
        {
            using var f = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, Direct);
            var page = GC.AllocateUninitializedArray<byte>(8192, pinned: true); // essa leitura exige endereço múltiplo de 4096
            RandomAccess.Read(f, page.AsSpan((int)(-Marshal.UnsafeAddrOfPinnedArrayElement(page, 0) & 4095), 4096), 0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
