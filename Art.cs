using System.Text.Json;
using System.Text.RegularExpressions;

/// Capa, fundo e logotipo da Steam, achados pelo nome do jogo. Ficam em disco para aparecer sem internet,
/// e a página lê a pasta pelo endereço art.example.
class Art(string dir)
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    static readonly string[] Files = ["cover.jpg", "hero.jpg", "logo.png"];
    readonly Dictionary<string, Task> fetching = []; // uma busca por jogo a cada abertura do launcher

    string PathOf(string game, string file) => Path.Combine(dir, $"{game}-{file}");

    public async Task<string?> Get(Game g, string kind)
    {
        var file = Files.First(f => f.StartsWith(kind + "."));
        if (!File.Exists(PathOf(g.Id, Files[0])))
            await (fetching.TryGetValue(g.Id, out var t) ? t : fetching[g.Id] = Fetch(g.Id, g.Name));
        return File.Exists(PathOf(g.Id, file))
            ? $"https://art.example/{g.Id}-{file}?{File.GetLastWriteTimeUtc(PathOf(g.Id, file)).Ticks}" // a data evita a imagem antiga do cache
            : null;
    }

    /// Capa oficial de um jogo da Steam que não está na lista, para enfeitar a tela de quem ainda não tem jogos.
    public async Task<string?> Poster(int app)
    {
        var file = $"steam-{app}.jpg";
        try
        {
            if (!File.Exists(Path.Combine(dir, file)))
                await File.WriteAllBytesAsync(Path.Combine(dir, file), await Http.GetByteArrayAsync($"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{app}/library_600x900.jpg"));
            return $"https://art.example/{file}";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { return null; } // sem internet, fica só o fundo
    }

    /// Apaga as artes do jogo. A próxima consulta busca de novo, com o nome atual.
    public void Forget(string game)
    {
        fetching.Remove(game);
        foreach (var f in Files) File.Delete(PathOf(game, f));
    }

    async Task Fetch(string id, string name)
    {
        try
        {
            var found = await Http.GetStringAsync("https://store.steampowered.com/api/storesearch/?cc=us&l=english&term=" + Uri.EscapeDataString(Words(name)));
            if (PickApp(found, name) is not { } app) return;
            var ask = JsonSerializer.Serialize(new { ids = new[] { new { appid = app } }, context = new { language = "english", country_code = "US" }, data_request = new { include_assets = true } });
            using var store = JsonDocument.Parse(await Http.GetStringAsync("https://api.steampowered.com/IStoreBrowseService/GetItems/v1?input_json=" + Uri.EscapeDataString(ask)));
            var assets = store.RootElement.GetProperty("response").GetProperty("store_items")[0].GetProperty("assets");
            string Url(string file) => "https://shared.akamai.steamstatic.com/store_item_assets/" + assets.GetProperty("asset_url_format").GetString()!.Replace("${FILENAME}", file);
            string Best(string key) => Url((assets.TryGetProperty(key + "_2x", out var big) ? big : assets.GetProperty(key)).GetString()!);

            // O logotipo não vem na lista da Steam, e jogos recentes podem não ter: a tela usa o nome escrito.
            await Task.WhenAll(Save(Url("logo.png"), "logo.png"), Save(Best("library_hero"), "hero.jpg"));
            await Save(Best("library_capsule"), "cover.jpg"); // por último: é ela que marca a busca como completa
        }
        // Sem internet ou sem página na Steam, a tela desenha uma capa com o ícone do jogo.
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException) { }

        async Task Save(string url, string file)
        {
            using var r = await Http.GetAsync(url);
            if (r.IsSuccessStatusCode) await File.WriteAllBytesAsync(PathOf(id, file), await r.Content.ReadAsByteArrayAsync());
        }
    }

    static string Words(string name) => Regex.Replace(name, @"[\W_]+", " ").Trim();

    /// O jogo de nome idêntico, ou o primeiro resultado da busca.
    public static int? PickApp(string json, string name)
    {
        using var d = JsonDocument.Parse(json);
        var items = d.RootElement.GetProperty("items").EnumerateArray().Select(i => (Id: i.GetProperty("id").GetInt32(), Name: Words(i.GetProperty("name").GetString()!))).ToList();
        var same = items.Where(i => i.Name.Equals(Words(name), StringComparison.OrdinalIgnoreCase)).ToList();
        return same.Count > 0 ? same[0].Id : items.Count > 0 ? items[0].Id : null;
    }
}
