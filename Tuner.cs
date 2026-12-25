using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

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

/// Onde um jogo guarda a qualidade, a partir da pasta do .exe, e o que gravar: (nível, nível das texturas, computador, FPS desejado).
record Recipe(string File, string Section, Func<int, int, Pc, int, string> Values);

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
            return $"TextureResolution={step[tex]} ShadowQuality={step[l]} LevelOfDetail={step[l]} Antialiasing={(l > 0 ? 1 : 0)} MotionBlur={l > 0} ScreenPercentage={new[] { 67, 83, 100, 100, 100 }[l]}.000000"
                + $" bEnableRainFX={l > 3} bEnableVolumetricLighting={l > 3} bEnableInteractiveSmoke=False bEnableInteractivePaperDebris=False MaxFPS={goal}.000000";
        }),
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
            t.Note = was == 0 ? $"{now}, abaixo da meta de {goal}. Este computador não alcança a meta neste jogo: escolha uma menor."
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

    static Dictionary<string, string> Pairs(string values) => values.Split(' ').Select(x => x.Split('=')).ToDictionary(x => x[0], x => x[1]);
    static string FileOf(Recipe r, string exe) => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(exe)!, r.File));

    public static void Apply(string exe, string backup, Tune t, Pc pc)
    {
        var r = For(exe)!;
        var file = FileOf(r, exe);
        var text = Read(file);
        var tex = Math.Min(t.Level, pc.Vram switch { < 3 => 1, < 5 => 2, _ => 4 }); // textura maior que a memória da placa trava o jogo
        var tuned = Set(text, r.Section, Pairs(r.Values(t.Level, tex, pc, t.Goal)));
        if (!File.Exists(backup)) Write(backup, text);
        if (tuned != text) Write(file, tuned);
    }

    /// Devolve só os ajustes que o launcher mudou; o resto fica como o jogador deixou.
    public static void Restore(string exe, string backup)
    {
        if (For(exe) is { } r)
        {
            string file = FileOf(r, exe), before = Read(backup);
            var keys = Pairs(r.Values(0, 0, new(0, 0), 60)).Keys.Where(k => Get(before, r.Section, k) != null);
            Write(file, Set(Read(file), r.Section, keys.ToDictionary(k => k, k => Get(before, r.Section, k)!)));
        }
        File.Delete(backup);
    }

    // Latin1 guarda cada byte como está, então o que não é nosso no arquivo não muda.
    static string Read(string file) => File.ReadAllText(file, Encoding.Latin1);
    static void Write(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".mt-tmp", text, Encoding.Latin1);
        File.Move(file + ".mt-tmp", file, true);
    }

    static (int From, int To) Bounds(string text, string section)
    {
        var from = text.IndexOf($"[{section}]", StringComparison.Ordinal);
        if (from < 0) throw new InvalidOperationException("o arquivo de ajustes está num formato diferente");
        var to = text.IndexOf("\n[", from, StringComparison.Ordinal);
        return (from, to < 0 ? text.Length : to);
    }
    static Regex Line(string key) => new($@"(?<=\n{Regex.Escape(key)}[ \t]*=)[^;\r\n]*?(?=[ \t]*(;|\r|\n|$))");

    public static string? Get(string text, string section, string key)
    {
        var (from, to) = Bounds(text, section);
        return Line(key).Match(text[from..to]) is { Success: true } m ? m.Value : null;
    }

    /// Ajuste que não existe nesta versão do jogo é ignorado.
    public static string Set(string text, string section, IReadOnlyDictionary<string, string> values)
    {
        var (from, to) = Bounds(text, section);
        var part = text[from..to];
        foreach (var (key, value) in values) part = Line(key).Replace(part, value, 1);
        return text[..from] + part + text[to..];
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
