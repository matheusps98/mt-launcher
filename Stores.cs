using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

/// Jogos instalados pela Steam e pela Epic, lidos das anotações que elas deixam no disco. Open é o endereço que pede à loja para abrir o jogo.
static class Stores
{
    public record Found(string From, string Name, string Root, string? Exe, string Open);

    public static List<Found> All() =>
    [
        .. Steam(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string ?? ""),
        .. Epic(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests")),
    ];

    static readonly string[] Tools = ["228980", "250820"]; // bibliotecas comuns e SteamVR não são jogos

    public static IEnumerable<Found> Steam(string steam)
    {
        static string Field(string text, string name) => Regex.Match(text, $"\"{name}\"\\s+\"((?:\\\\.|[^\"\\\\])*)\"", RegexOptions.IgnoreCase).Groups[1].Value.Replace(@"\\", @"\").Replace("\\\"", "\"");
        if (steam == "") yield break;
        var discs = Regex.Matches(Text(Path.Combine(steam, @"steamapps\libraryfolders.vdf")), "\"path\"[^\r\n]*").Select(m => Field(m.Value, "path"));
        foreach (var apps in discs.Prepend(steam).Select(d => Path.GetFullPath(Path.Combine(d, "steamapps"))).Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
            foreach (var file in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                var text = Text(file);
                string id = Field(text, "appid"), dir = Field(text, "installdir"), root = Path.Combine(apps, "common", dir);
                // o bit 4 é "instalado por inteiro"
                if (dir != "" && Regex.IsMatch(id, @"^\d+$") && !Tools.Contains(id) && int.TryParse(Field(text, "StateFlags"), out var state) && (state & 4) != 0 && Directory.Exists(root))
                    yield return new("Steam", Field(text, "name"), root, null, "steam://rungameid/" + id);
            }
    }

    public static IEnumerable<Found> Epic(string manifests)
    {
        if (!Directory.Exists(manifests)) yield break;
        foreach (var file in Directory.EnumerateFiles(manifests, "*.item"))
            if (Item(Text(file)) is { } game && Directory.Exists(game.Root)) yield return game;
    }

    static Found? Item(string text)
    {
        try
        {
            using var item = JsonDocument.Parse(text);
            string Field(string name) => item.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            var kinds = item.RootElement.TryGetProperty("AppCategories", out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Select(x => x.ToString()).ToArray() : [];
            var half = item.RootElement.TryGetProperty("bIsIncompleteInstall", out var h) && h.ValueKind == JsonValueKind.True;
            if (half || !kinds.Contains("games") || Field("InstallLocation") == "" || Field("LaunchExecutable") == "") return null; // conteúdo extra não tem executável
            var id = string.Join("%3A", new[] { "CatalogNamespace", "CatalogItemId", "AppName" }.Select(k => Uri.EscapeDataString(Field(k))));
            return new("Epic", Field("DisplayName"), Path.TrimEndingDirectorySeparator(Path.GetFullPath(Field("InstallLocation"))), Field("LaunchExecutable").Replace('/', '\\'), $"com.epicgames.launcher://apps/{id}?action=launch&silent=true");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException) { return null; }
    }

    static string Text(string file)
    {
        try { return File.ReadAllText(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }
}
