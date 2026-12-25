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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetVolumeInformationW(string root, IntPtr name, int nameSize, out uint serial, IntPtr longest, IntPtr flags, IntPtr system, int systemSize);

    /// Número do disco, que continua o mesmo quando a letra muda. 0 se não der para ler.
    public static uint Serial(string path) => GetVolumeInformationW(Path.GetPathRoot(path)!, 0, 0, out var serial, 0, 0, 0, 0) ? serial : 0;

    /// O mesmo arquivo, no mesmo disco, com outra letra. Exigir o mesmo disco evita abrir uma cópia velha do jogo que esteja em outro.
    public static string? Elsewhere(string path, uint serial) =>
        DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable).Select(d => d.Name + path[3..])
            .FirstOrDefault(p => Answers(p, Opening).Result && Serial(p) == serial && File.Exists(p));

    /// O Windows anotou falhas de disco no último dia: conexão USB reiniciada (129), leitura refeita ou perdida (153 e 51), setor ruim (7) ou disco avisando que vai parar (52).
    /// O registro não diz de forma confiável qual é o disco: o número dele muda ao reconectar.
    public static bool Failing()
    {
        try
        {
            using var log = new EventLogReader(new EventLogQuery("System", PathType.LogName,
                "*[System[(Provider[@Name='UASPStor'] and EventID=129 or Provider[@Name='disk'] and (EventID=7 or EventID=51 or EventID=52 or EventID=153)) and TimeCreated[timediff(@SystemTime) <= 86400000]]]"));
            for (int slips = 0; log.ReadEvent() is { } e; e.Dispose())
                if (e.Id is 7 or 52 || ++slips == 3) return true; // uma ou outra leitura refeita acontece quando o HD acorda
        }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException) { }
        return false;
    }

    /// Lê direto do disco: o que está na memória do Windows responde mesmo com o HD travado.
    static void Touch(string file)
    {
        try
        {
            using var f = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, (FileOptions)0x20000000); // FILE_FLAG_NO_BUFFERING
            var page = GC.AllocateUninitializedArray<byte>(8192, pinned: true); // essa leitura exige endereço múltiplo de 4096
            RandomAccess.Read(f, page.AsSpan((int)(-Marshal.UnsafeAddrOfPinnedArrayElement(page, 0) & 4095), 4096), 0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
