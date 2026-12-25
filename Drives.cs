using System.Runtime.InteropServices;

/// Um HD travado prende quem pergunta algo a ele, às vezes por minutos. Aqui a pergunta vai numa linha à parte e tem hora para acabar.
static class Drives
{
    /// Quanto a tela espera por um disco. Um HD em repouso costuma acordar antes disso.
    public const int Patience = 5000;
    static readonly Dictionary<string, (Task Ask, long At)> asked = new(StringComparer.OrdinalIgnoreCase);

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
                var at = last.At;
                _ = last.Ask.ContinueWith(_ => { if (Environment.TickCount64 - at > Patience) Back?.Invoke(); }, TaskScheduler.Default);
            }
        var left = (int)Math.Max(0, ms - (Environment.TickCount64 - last.At));
        await Task.WhenAny(last.Ask, Task.Delay(left));
        return last.Ask.IsCompleted;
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
