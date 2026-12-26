using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

record Opt(string V, string Label, [property: JsonIgnore] (uint Id, uint Val)[]? Drs = null);

/// MinGen = primeira geração RTX que suporta o recurso (30 = RTX 30xx). A primeira opção é o padrão.
record Setting(string Key, string Group, string Label, string Help, Opt[] Options, int MinGen = 0)
{
    public bool Driver => Options.Any(o => o.Drs != null); // gravado no driver NVIDIA: em outra placa não faz nada
}

static class Settings
{
    public const uint SrMode = 0x10AFB768;
    const uint SrOn = 0x10E41E01, SrModel = 0x10E41DF3, Latest = 0x00FFFFFF;
    static Opt Mode(string v, string label, uint mode) => new(v, label, [(SrOn, 1), (SrMode, mode)]);
    static Opt Fps(uint n) => new(n.ToString(), n.ToString(), [(0x10835002, n)]);

    public static readonly Setting[] All =
    [
        new("dlss", "DLSS", "Modo", "Troca o modo escolhido no jogo. O DLSS precisa estar ligado no menu do jogo.",
            [new("jogo", "Do jogo"), Mode("ultra", "Ultra desempenho", 5), Mode("perf", "Desempenho", 0), Mode("bal", "Equilibrado", 1), Mode("qual", "Qualidade", 2), Mode("dlaa", "DLAA", 4)], 20),
        new("model", "DLSS", "Modelo", "O K tem ótima imagem e pesa menos nas RTX 20 e 30. O mais novo pode custar FPS nelas.",
            [new("jogo", "Do jogo"), new("k", "K", [(SrOn, 1), (SrModel, 11)]), new("novo", "Mais novo", [(SrOn, 1), (SrModel, Latest)])], 20),

        new("tune", "Imagem", "Otimizar para este PC", "O launcher muda a qualidade do jogo até ele alcançar este FPS e vai acertando a cada partida. No Cyberpunk, o ray tracing fica desligado. Os ajustes originais ficam guardados.",
            [new("0", "Não mexer"), .. new[] { 30, 40, 60, 90, 120 }.Select(n => new Opt(n.ToString(), $"{n} FPS"))]),
        new("vsync", "Imagem", "V-Sync", "Desligado dá mais FPS e menos atraso, mas a imagem pode cortar.",
            [new("jogo", "Do jogo"), new("off", "Desligado", [(0x00A879CF, 0x08416747)]), new("on", "Ligado", [(0x00A879CF, 0x47814940)])]),
        new("fps", "Imagem", "Limite de FPS", "Um limite que a placa sempre alcança deixa o jogo mais liso e o notebook mais frio.",
            [new("0", "Sem limite"), Fps(30), Fps(40), Fps(60), Fps(90), Fps(120)]),
        new("tex", "Imagem", "Filtro de texturas", "",
            [new("jogo", "Padrão"), new("perf", "Mais FPS", [(0x00CE2691, 0x14)]), new("hq", "Mais nitidez", [(0x00CE2691, 0xFFFFFFF6)])]),
        new("aniso", "Imagem", "Anisotrópico", "Deixa o chão e as paredes distantes nítidos. Só age em jogos DirectX 9 a 11.",
            [new("jogo", "Do jogo"), new("16", "16x", [(0x10D2BB16, 1), (0x101E61A9, 16)])]),

        new("ultra", "Desempenho", "Modo ultra desempenho", "Só enquanto o jogo está aberto: energia no máximo, programas em segundo plano nos núcleos econômicos e, nos Dell G e Alienware, ventoinhas no modo mais forte. Com pouca memória livre, os outros programas devolvem a que não estão usando.",
            [new("on", "Ligado"), new("off", "Desligado")]),
        new("ram", "Desempenho", "Pré-carga na memória", "Vai para a memória, não para o SSD: isso fica em Este jogo. Enquanto o jogo abre, o launcher lê do HD, na frente dele, o que ele vai usar, até este tamanho e até metade da memória livre. Na primeira vez, só anota. Não é usada quando o jogo está no SSD.",
            [new("0", "Não"), new("2", "2 GB"), new("4", "4 GB"), new("8", "8 GB")]),
        new("shaders", "Desempenho", "Preparar shaders", "Em jogos Unreal 4 e 5, cria os shaders no carregamento e guarda os já usados, para travar menos durante a partida. Gasta mais memória e o carregamento demora mais.",
            [new("off", "Não"), new("on", "Antes de jogar")]),
        new("gpu", "Desempenho", "Placa de vídeo", "Em notebook, evita que o jogo abra no vídeo integrado.",
            [new("auto", "Windows decide"), new("nvidia", "Sempre a dedicada")]),
        new("power", "Desempenho", "Energia da placa", "", [new("jogo", "Padrão"), new("max", "Máxima", [(0x1057EB71, 1)])]),
        new("lat", "Desempenho", "Baixa latência", "Reduz o atraso entre o controle e a tela.",
            [new("jogo", "Do jogo"), new("on", "Ligada", [(0x007BA09E, 1)])]),
        new("prio", "Desempenho", "Prioridade do jogo", "", [new("normal", "Normal"), new("alta", "Alta")]),
        new("plan", "Desempenho", "Plano de energia", "Vale só enquanto o jogo está aberto. No automático, o modo ultra usa o máximo do Windows.",
            [new("", "Automático"), .. PowerPlans().Where(x => x.V != Ultra.Plan)]), // o do modo ultra só existe durante o jogo

        new("ov", "Overlay", "Estatísticas por cima do jogo", "Ctrl + Shift + O mostra e esconde. Aparece em janela sem borda e na maioria dos jogos em tela cheia. O nome em azul é quem está segurando o FPS.",
            [new("linha", "Faixa"), new("bloco", "Bloco"), new("fps", "Só FPS"), new("off", "Desligado")]),
        new("ovpos", "Overlay", "Posição", "", [new("te", "Esquerda, em cima"), new("tc", "Centro, em cima"), new("td", "Direita, em cima"), new("bd", "Direita, embaixo")]),

        new("dlss5", "Experimental", "DLSS 5 (renderização neural)", "Oficial só nas RTX 50. Nas RTX 20 a 40, só age se o jogo tiver um mod de DLSS 5 instalado, e o FPS cai bastante.",
            [new("off", "Desligado"), new("on", "Ligado", [(0x10E41E04, 1), (0x10E41E05, 1), (0x10E41DF8, Latest)])], 20),
        new("smooth", "Experimental", "Smooth Motion", "O driver cria quadros extras em jogos sem Frame Generation.",
            [new("off", "Desligado"), new("on", "Ligado", [(0xB0D384C0, 1)])], 40),
        new("rr", "Experimental", "Ray Reconstruction mais nova", "Usa o modelo mais recente do driver em jogos com Ray Reconstruction.",
            [new("off", "Desligado"), new("on", "Ligado", [(0x10E41E02, 1), (0x10E41DF7, Latest)])], 20),
    ];

    public static string Get(Profile p, string key) =>
        p.Values.GetValueOrDefault(key) ?? All.First(s => s.Key == key).Options[0].V;

    /// Ajustes de driver que o perfil liga nesta placa.
    public static Dictionary<uint, uint> Driver(Profile p, int gen) =>
        All.Where(s => gen >= s.MinGen)
           .SelectMany(s => s.Options.FirstOrDefault(o => o.V == Get(p, s.Key))?.Drs ?? [])
           .DistinctBy(x => x.Id).ToDictionary(x => x.Id, x => x.Val);

    public static List<Profile> Defaults() =>
    [
        new() { Id = "fps", Name = "Mais FPS", Values = new() { ["dlss"] = "perf", ["model"] = "k", ["vsync"] = "off", ["tex"] = "perf", ["ram"] = "4", ["gpu"] = "nvidia", ["power"] = "max", ["lat"] = "on", ["prio"] = "alta" } },
        new() { Id = "equilibrado", Name = "Equilibrado", Values = new() { ["dlss"] = "bal", ["model"] = "k", ["ram"] = "4", ["gpu"] = "nvidia", ["lat"] = "on" } },
        new() { Id = "qualidade", Name = "Mais qualidade", Values = new() { ["dlss"] = "qual", ["model"] = "novo", ["tex"] = "hq", ["aniso"] = "16", ["ram"] = "4", ["gpu"] = "nvidia", ["power"] = "max" } },
        Quiet(),
        Plain(),
    ];

    /// Menos calor e menos barulho: as ventoinhas ficam no automático e a placa só trabalha para 60 FPS.
    public static Profile Quiet() => new() { Id = "silencioso", Name = "Silencioso", Values = new() { ["ultra"] = "off", ["fps"] = "60", ["dlss"] = "perf", ["model"] = "k", ["ram"] = "4", ["gpu"] = "nvidia" } };

    /// Para medir quanto o launcher ajuda: nada ligado, só a mesma placa e as estatísticas.
    public static Profile Plain() => new() { Id = "puro", Name = "Sem otimização", Values = new() { ["ultra"] = "off", ["gpu"] = "nvidia" } };

    public static string PowerCfg(string args)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var p = Process.Start(new ProcessStartInfo("powercfg", args)
        {
            RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.InstalledUICulture.TextInfo.OEMCodePage),
        })!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode == 0 ? text : throw new InvalidOperationException("O Windows recusou a troca do plano de energia.");
    }

    public static IEnumerable<Opt> PowerPlans() =>
        Regex.Matches(PowerCfg("/list"), @"([0-9a-fA-F-]{36})\s+\((.+)\)").Select(m => new Opt(m.Groups[1].Value, m.Groups[2].Value));

    public static string ActivePlan() => Regex.Match(PowerCfg("/getactivescheme"), "[0-9a-fA-F-]{36}").Value;
}
