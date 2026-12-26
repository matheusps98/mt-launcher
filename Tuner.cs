using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Hit = System.Text.RegularExpressions.Match;

/// Nível de qualidade que o launcher acertou para um jogo, medindo as partidas.
class Tune
{
    public int Goal { get; set; }
    public int Level { get; set; }
    public int Top { get; set; } = Tuner.Names.Length - 1; // acima disso já foi testado e ficou pesado
    public string Note { get; set; } = "";
    public string Pc { get; set; } = ""; // computador em que foi medido: o launcher portátil anda com o HD
    public string Name => Tuner.Names[Level];
}

/// O que decide por onde começar. Vram em GB, 0 com vídeo integrado; Gen é a geração RTX.
record Pc(double Vram, int Gen);

/// Onde um jogo guarda a qualidade, a partir da pasta do .exe (no Cyberpunk, da pasta do usuário), e o que gravar: (nível, nível das texturas, computador, FPS desejado).
/// Scales: o próprio jogo sabe desenhar a cena em resolução menor. Sem isso, o nível Mínimo baixa a resolução da tela.
record Recipe(string File, string Section, Func<int, int, Pc, int, string> Values, bool Scales = true, Layout Form = Layout.Ini)
{
    public Spot At(string exe) => new(Path.GetFullPath(Path.Combine(Form == Layout.Cyberpunk ? Analysis.Local : Path.GetDirectoryName(exe)!, File)), Section, Form);
}

/// Ajusta a qualidade do próprio jogo a este computador. Só muda os ajustes que o menu do jogo também muda.
static class Tuner
{
    public static readonly string[] Names = ["Mínimo", "Leve", "Médio", "Alto", "Máximo"];
    public const int Enough = 120; // segundos jogando para a medição valer

    static readonly Dictionary<string, Recipe> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GoW.exe"] = new("settings.ini", "Settings", (l, tex, pc, _) =>
        {
            string[] all = ["Min", "Low", "Original", "High", "Ultra"], extra = ["Disable", "Original", "Original", "High", "Ultra"];
            string main = all[Math.Max(l, 1)], scale = new[] { "Performance", "Balanced", "Balanced", "Quality", "Quality" }[l];
            return $"Preset=Custom TextureQuality={all[tex]} FilterQuality={all[l]} ModelQuality={all[Math.Max(l, 2)]} ShadowQuality={main} AtmosphereQuality={main} ReflectionQuality={extra[l]} OcclusionQuality={extra[l]}"
                + $" RenderScale=100 DLSSQuality={(pc.Gen >= 20 ? scale : "Off")} FSRQuality={(pc.Gen >= 20 ? "Off" : scale)}";
        }),
        // Os níveis do meio são os da própria desenvolvedora (Launcher.ini do jogo).
        ["BatmanAK.exe"] = new(@"..\..\BmGame\Config\BmSystemSettings.ini", "SystemSettings", (l, tex, _, goal) =>
        {
            int[] step = [0, 0, 1, 2, 2];
            return $"TextureResolution={step[tex]} ShadowQuality={step[l]} LevelOfDetail={step[l]} Antialiasing={(l > 0 ? 1 : 0)} MotionBlur={l > 0}"
                + $" bEnableRainFX={l > 3} bEnableVolumetricLighting={l > 3} bEnableInteractiveSmoke=False bEnableInteractivePaperDebris=False MaxFPS={goal}.000000";
        }, Scales: false),
        // Ray tracing desligado em todos os níveis: é o que mais pesa, e o DLSS sozinho não compensa numa placa de notebook.
        // Depois do # vai a posição da escolha, nas listas que o arquivo não traz.
        ["Cyberpunk2077.exe"] = new(@"CD Projekt Red\Cyberpunk 2077\UserSettings.json", "", (l, tex, pc, _) =>
        {
            string[] three = ["Low", "Low", "Medium", "High", "High"], off = ["Off", "Low", "Medium", "High", "High"], four = ["Low", "Low", "Medium", "High", "Ultra"];
            string low = three[l], scale = l == 0 ? "Performance" : l < 3 ? "Balanced" : "Quality";
            return $"QuickPresets=Custom#0 RayTracing=false RayTracedPathTracing=false TextureQuality={three[tex]} ShadowMeshQuality={low} CascadedShadowsRange={low} CascadedShadowsResolution={low} LocalShadowsQuality={off[l]}"
                + $" DistantShadowsResolution={(l > 2 ? "High" : "Low")} VolumetricFogResolution={four[l]} VolumetricCloudsQuality={(l < 2 ? "Off" : four[l])} MaxDynamicDecals={four[l]} ScreenSpaceReflectionsQuality={(l == 0 ? "Off" : four[l])}"
                + $" SubsurfaceScatteringQuality={low} AmbientOcclusion={off[l]} ColorPrecision={(l > 2 ? "High" : "Medium")} MirrorQuality={low} LODPreset={low} Anisotropy={new[] { 1, 4, 8, 16, 16 }[l]}"
                + $" ContactShadows={(l > 0 ? "true" : "false")} FacialTangentUpdates={(l > 0 ? "true" : "false")} "
                + (pc.Gen >= 20 ? $"ResolutionScaling=DLSS#1 DLSS={scale}#{scale switch { "Quality" => 2, "Balanced" => 3, _ => 4 }}" : $"ResolutionScaling=FSR2#1 FSR2={scale}#{scale switch { "Quality" => 1, "Balanced" => 2, _ => 3 }}");
        }, Form: Layout.Cyberpunk),
    };

    public static Recipe? For(string exe) => Known.GetValueOrDefault(Path.GetFileName(exe));

    // ---- escolher o nível ----

    // shortcut: a memória da placa é a única pista da força dela; se errar, a medição corrige em uma ou duas partidas.
    public static int Start(Pc pc, int goal) => Math.Max(0, pc.Vram switch { < 1.5 => 0, < 3 => 1, < 5 => 2, < 9 => 3, _ => 4 } - (goal > 60 ? 1 : 0));

    /// Decide o nível da próxima partida. Cap é o que segura o FPS por fora: a tela ou o limite do perfil.
    public static void Learn(Tune t, Match m, int cap)
    {
        int[] fps = [.. m.Line.OfType<int>().Order()];
        if (m.Seconds < Enough || fps.Length == 0) { t.Note = fps.Length == 0 ? "O FPS não foi medido, então o nível fica como está." : "Partida curta demais para decidir. Jogue pelo menos 2 minutos."; return; }
        int goal = Math.Min(t.Goal, cap), typical = fps[fps.Length / 2], was = t.Level;
        var now = $"No nível {Names[was]} o jogo ficou em {typical} FPS";
        if (typical < goal * .92)
        {
            t.Top = Math.Max(0, was - 1);
            t.Level = Math.Max(0, was - (typical < goal * .6 ? 2 : 1));
            t.Note = was == 0 ? $"{now}, abaixo da meta de {goal}. Escolha uma meta menor ou ligue mais cortes na ficha Análise."
                : $"{now}, abaixo da meta de {goal}. A próxima partida abre no {t.Name}.";
        }
        // Com o jogo preso no limite não dá para ver a folga: se ficou liso, vale tentar o nível de cima uma vez.
        else if (was < t.Top && (typical >= goal * 1.25 || typical >= goal * .97 && m.Low >= goal * .9))
        {
            t.Level = was + 1;
            t.Note = $"{now}, com folga. A próxima partida abre no {t.Name}, com mais qualidade.";
        }
        else t.Note = $"{now}, dentro da meta de {goal}. Continua assim.";
    }

    // ---- gravar no jogo ----

    /// O que gravar para o nível atual.
    public static Dictionary<string, string> Values(Recipe r, Tune t, Pc pc)
    {
        var tex = Math.Min(t.Level, pc.Vram switch { < 3 => 1, < 5 => 2, _ => 4 }); // textura maior que a memória da placa trava o jogo
        return Analysis.Pairs(r.Values(t.Level, tex, pc, t.Goal));
    }

    /// Grava os ajustes por cima dos originais, desfazendo antes o que foi gravado da última vez (wrote).
    public static void Apply(Spot at, string backup, IEnumerable<string> wrote, IReadOnlyDictionary<string, string> values)
    {
        var text = Read(at);
        var tuned = Set(at, File.Exists(backup) ? Undo(at, text, Read(backup), wrote) : text, values);
        if (!File.Exists(backup)) Write(backup, text);
        if (tuned != text) Write(at.File, tuned);
        Mirror(at, wrote.Union(values.Keys));
    }

    /// Devolve só os ajustes que o launcher mudou; o resto fica como o jogador deixou.
    public static void Restore(Spot at, string backup, IEnumerable<string> wrote)
    {
        var before = Read(backup);
        var text = Undo(at, Read(at), before, wrote);
        if (before == "" && text.Trim() == "") File.Delete(at.File); // o arquivo só existia por nossa causa
        else Write(at.File, text);
        Mirror(at, wrote);
        File.Delete(backup);
    }

    // Batman: estes ajustes ficam também num segundo arquivo, e é o valor dele que vale no jogo. Nome no .ini = nome lá.
    static readonly Dictionary<string, string> Gfx = Analysis.Pairs("ResX=ResolutionX ResY=ResolutionY Antialiasing=Anti-Aliasing TextureResolution=Texture_Resolution ShadowQuality=Shadow_Quality LevelOfDetail=Level_Of_Detail"
        + " MotionBlur=MotionBlur bEnableRainFX=Rain_FX bEnableVolumetricLighting=Volumetric_Lighting bEnableInteractiveSmoke=Interactive_Smoke bEnableInteractivePaperDebris=Interactive_Paper_Debris");

    /// Repete no segundo arquivo do Batman o que ficou no .ini.
    static void Mirror(Spot at, IEnumerable<string> keys)
    {
        var file = Path.Combine(Analysis.Docs, @"WB Games\Batman Arkham Knight\GFXSettings.BatmanArkhamKnight.xml");
        if (Path.GetFileName(at.File) != "BmSystemSettings.ini" || !File.Exists(file)) return;
        var utf16 = new UnicodeEncoding(false, false); // o jogo grava sem a marca de UTF-16 no começo
        string ini = Read(at), was = utf16.GetString(File.ReadAllBytes(file)), text = was;
        foreach (var key in keys)
            if (Gfx.TryGetValue(key, out var name) && Get(at, ini, key) is { } value)
                text = Regex.Replace(text, $@"(?<=Name=""{name}"" [^>]*Value="")[^""]*", value is "True" or "False" ? value.ToLowerInvariant() : value);
        if (text != was) Write(file, text, utf16);
    }

    static string Undo(Spot at, string text, string before, IEnumerable<string> keys)
    {
        foreach (var key in keys)
            text = Get(at, before, key) is { } old ? Set(at, text, new Dictionary<string, string> { [key] = old }) : Drop(at, text, key);
        // a seção que o launcher criou some junto com o último ajuste
        return at.Form == Layout.Unreal && !before.Contains($"[{at.Section}]") ? Regex.Replace(text, $@"(\r?\n\r?\n)?\[{at.Section}\]\s*(?=\[|$)", m => m.Index + m.Length == text.Length ? "" : m.Groups[1].Value) : text;
    }

    // Latin1 guarda cada byte como está, então o que não é nosso no arquivo não muda. O Unreal às vezes grava em UTF-16.
    public static string Read(string file)
    {
        var bytes = File.ReadAllBytes(file);
        return (bytes is [0xFF, 0xFE, ..] ? Encoding.Unicode : Encoding.Latin1).GetString(bytes);
    }
    static string Read(Spot at) => at.Form == Layout.Unreal && !File.Exists(at.File) ? "" : Read(at.File);
    static void Write(string file, string text, Encoding? code = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file + ".mt-tmp", (code ?? (text.StartsWith('\uFEFF') ? Encoding.Unicode : Encoding.Latin1)).GetBytes(text));
        File.Move(file + ".mt-tmp", file, true);
    }

    static (int From, int To) Bounds(string text, string section)
    {
        var from = text.IndexOf($"[{section}]", StringComparison.Ordinal);
        if (from < 0) return (-1, -1);
        var to = text.IndexOf("\n[", from, StringComparison.Ordinal);
        return (from, to < 0 ? text.Length : to);
    }

    /// Onde está o valor de um ajuste. Em Cities a chave é "Grupo.ajuste", e o grupo é o bloco que termina com o nome dele.
    static Hit? Value(Spot at, string text, string key)
    {
        if (at.Form == Layout.Cities)
        {
            var dot = key.IndexOf('.');
            return new Regex($@"(?<=""{key[(dot + 1)..]}"": )[^,\r\n]+(?=[^{{}}]*""@type"": ""Game\.Settings\.{key[..dot]}"")").Match(text);
        }
        // o valor e, nas listas, também a posição dele, para os dois voltarem juntos
        if (at.Form == Layout.Cyberpunk) return new Regex($@"(?<=""name"": ""{key}"",[^{{}}]*?""value"": )(""[^""]*""|[^,\s]+)(,\s*""index"": -?\d+)?").Match(text);
        var (from, to) = Bounds(text, at.Section);
        // shortcut: num arquivo do Unreal com o mesmo ajuste repetido na seção, só o primeiro muda.
        return from < 0 ? null : new Regex($@"(?<=\n{Regex.Escape(key)}[ \t]*=)[^;\r\n]*?(?=[ \t]*(;|\r|\n|$))").Match(text, from, to - from);
    }

    public static string? Get(Spot at, string text, string key) => Value(at, text, key) is { Success: true } m ? m.Value : null;

    /// Ajuste que não existe nesta versão do jogo é ignorado, menos no Unreal 4 e 5, onde ele é acrescentado.
    public static string Set(Spot at, string text, IReadOnlyDictionary<string, string> values)
    {
        if (at.Form == Layout.Ini && values.Count > 0 && Bounds(text, at.Section).From < 0) throw new InvalidOperationException("o arquivo de ajustes está num formato diferente");
        var line = text.Contains('\n') && !text.Contains("\r\n") ? "\n" : "\r\n";
        foreach (var (key, value) in values)
        {
            if (Value(at, text, key) is { Success: true } m) text = text[..m.Index] + (at.Form == Layout.Cyberpunk ? Choice(text, m, value) : value) + text[(m.Index + m.Length)..];
            else if (at.Form == Layout.Unreal)
            {
                if (Bounds(text, at.Section).From < 0) text += (text == "" ? "" : line + line) + $"[{at.Section}]" + line;
                var head = text.IndexOf($"[{at.Section}]", StringComparison.Ordinal) + at.Section.Length + 2;
                text = text[..head] + line + key + "=" + value + text[head..];
            }
        }
        return text;
    }

    /// Cyberpunk: a escolha e a posição dela na lista precisam combinar. Uma escolha que esta versão do jogo não tem fica como estava.
    static string Choice(string text, Hit now, string value)
    {
        if (!now.Groups[2].Success || value.Contains("\"index\"")) return value; // ajuste sem lista, ou o original voltando
        var (name, spot) = value.Split('#') is [var n, var s] ? (n, int.Parse(s))
            : (value, Regex.Match(text[(now.Index + now.Length)..], @"\A[^{}]*?""values"": \[([^\]]*)\]").Groups[1].Value.Split(',').Select(v => v.Trim().Trim('"')).ToList().IndexOf(value));
        return spot < 0 ? now.Value : (now.Value[0] == '"' ? $"\"{name}\"" : name) + Regex.Replace(now.Groups[2].Value, @"-?\d+$", spot.ToString());
    }

    static string Drop(Spot at, string text, string key)
    {
        if (at.Form is Layout.Cities or Layout.Cyberpunk || Value(at, text, key) is not { Success: true } m) return text;
        int start = text.LastIndexOf('\n', m.Index), end = text.IndexOf('\n', m.Index);
        if (text[start - 1] == '\r') start--;
        if (end > 0 && text[end - 1] == '\r') end--;
        return text[..start] + (end < 0 ? "" : text[end..]);
    }

    // ---- computador ----

    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr dc, int index);

    /// Quantos quadros por segundo a tela principal mostra.
    public static int Hz()
    {
        var dc = GetDC(0);
        try { return GetDeviceCaps(dc, 116) is > 1 and var hz ? hz : int.MaxValue; } // 0 e 1 querem dizer "padrão da placa"
        finally { ReleaseDC(0, dc); }
    }

    /// Memória da maior placa, em GB. O vídeo integrado usa a RAM e não informa memória própria, ou informa pouca.
    public static double Vram()
    {
        using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}")!;
        return cls.GetSubKeyNames().Where(n => n.All(char.IsDigit)).Select(n =>
        {
            using var k = cls.OpenSubKey(n);
            return k?.GetValue("HardwareInformation.qwMemorySize") is long bytes ? bytes / (double)(1L << 30) : 0;
        }).DefaultIfEmpty().Max();
    }
}
