using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

/// Versão nova publicada no GitHub: acha, baixa, confere e instala.
class Updater
{
    const string Repo = "matheusps98/mt-launcher", Setup = "MT-Launcher-Setup.exe";
    public const string Page = $"https://github.com/{Repo}/releases/latest";
    static readonly string Saved = Path.Combine(Library.Data, Setup);
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20), DefaultRequestHeaders = { { "User-Agent", "MTLauncher" } } }; // o GitHub recusa pedidos sem nome

    public record Release(string Version, string Url, string Sha256);
    Release? found;

    public async Task<string?> Find()
    {
        try { File.Delete(Saved); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // o instalador que abriu este launcher ainda pode estar saindo
        try { found = Pick(await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"), typeof(Updater).Assembly.GetName().Version!); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { } // sem internet: fica para a próxima vez
        return found?.Version;
    }

    /// O instalador da última versão, se ela for mais nova que esta, vier deste repositório e tiver como ser conferida.
    public static Release? Pick(string json, Version current)
    {
        using var d = JsonDocument.Parse(json);
        var name = d.RootElement.GetProperty("tag_name").GetString()!.TrimStart('v');
        if (!Version.TryParse(name, out var version) || version <= current) return null;
        foreach (var file in d.RootElement.GetProperty("assets").EnumerateArray())
            if (file.GetProperty("name").GetString() == Setup
                && file.GetProperty("browser_download_url").GetString() is { } url && url.StartsWith($"https://github.com/{Repo}/releases/download/")
                && file.GetProperty("digest").GetString() is { } digest && digest.StartsWith("sha256:"))
                return new(name, url, digest[7..]);
        return null;
    }

    /// Só volta se algo impedir a instalação: quando dá certo, o instalador encerra o launcher e abre o novo.
    public async Task Install(Action<double> progress, CancellationToken stop)
    {
        var release = found ?? throw new InvalidOperationException("Não há versão nova.");
        try { await Download(release.Url, progress, stop); }
        catch (Exception e) when (e is HttpRequestException or IOException || e is OperationCanceledException && !stop.IsCancellationRequested)
        {
            throw new InvalidOperationException("O download parou no meio. Confira a internet e tente de novo.");
        }

        // Aberto assim, ninguém troca o arquivo entre a conferência e a execução.
        using var file = new FileStream(Saved, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!Matches(file, release.Sha256)) throw new InvalidOperationException("O arquivo baixado não é igual ao publicado, então nada foi instalado. Tente de novo.");

        Program.Unlock(); // o instalador não continua enquanto a trava de "launcher aberto" existir
        try
        {
            using var setup = Process.Start(new ProcessStartInfo(Saved, "/SILENT /NORESTART /REABRIR=1") { UseShellExecute = true })!;
            await setup.WaitForExitAsync(stop);
        }
        finally { Program.Lock(); }
        throw new InvalidOperationException("A atualização não foi instalada. O launcher continua na versão atual.");
    }

    public static bool Matches(Stream file, string sha256) => Convert.ToHexString(SHA256.HashData(file)).Equals(sha256, StringComparison.OrdinalIgnoreCase);

    static async Task Download(string url, Action<double> progress, CancellationToken stop)
    {
        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop);
        r.EnsureSuccessStatusCode();
        await using var from = await r.Content.ReadAsStreamAsync(stop);
        await using var to = File.Create(Saved);
        var part = new byte[1 << 17];
        for (long done = 0; ;)
        {
            stalled.CancelAfter(TimeSpan.FromSeconds(30)); // a conexão pode morrer sem avisar
            var n = await from.ReadAsync(part, stalled.Token);
            if (n == 0) return;
            await to.WriteAsync(part.AsMemory(0, n), stop);
            progress((done += n) / (double)(r.Content.Headers.ContentLength ?? long.MaxValue));
        }
    }
}
