using System.Text.Json;

/// Uma partida medida. Zero = não deu para medir. Seconds conta só o tempo jogando; Span vai de ponta a ponta do gráfico. Line e Slow são o FPS e o 1% mais lento ao longo
/// do tempo; null marca os trechos com outro programa na frente do jogo. Held é quem segurou o FPS na maior parte dele, como em Holder.
record Match(DateTime At, int Seconds, int Span, string Profile, double Fps, double Low, double Stutters, int Gpu, int Cpu, double Free, int?[] Line, int?[] Slow, string Held = "");

/// Quem segura o FPS neste segundo: "limit" (o limite do perfil ou a tela), "gpu", "cpu", "other" (a placa tem folga, mas não dá para saber quem é) ou "" (sem como dizer).
class Holder(int cap)
{
    double gpu = -1, cpu;

    public string Next(Machine m, double fps)
    {
        gpu = m.Gpu < 0 ? -1 : gpu < 0 ? m.Gpu : gpu * .7 + m.Gpu * .3; // o uso pula de um segundo para o outro
        cpu = cpu * .7 + m.Cpu * .3;
        return cap > 0 && fps >= cap * .95 && fps <= cap * 1.05 ? "limit" : gpu >= 93 ? "gpu" : cpu >= 90 ? "cpu" : gpu is >= 0 and < 85 ? "other" : "";
    }
}

/// O que vale interromper o jogador para dizer. Recebe uma leitura por segundo e fala de cada assunto uma vez por partida.
class Alarm
{
    readonly HashSet<string> said = [];
    int tight, hot, boil, quiet;
    bool plugged;

    public string? Next(Machine m, int cpu, bool battery)
    {
        tight = m.Free < .5 ? tight + 1 : 0;
        hot = m.GpuTemp >= 87 ? hot + 1 : 0;
        boil = cpu >= 97 ? boil + 1 : 0;
        plugged |= !battery;
        if (quiet-- > 0) return null; // o recado anterior ainda está na tela
        var text = battery && plugged && said.Add("tomada") ? "O notebook saiu da tomada e vai render menos"
            : tight >= 10 && said.Add("memória") ? $"Só {m.Free:0.0} GB de memória livre: o jogo pode travar"
            : hot >= 30 && said.Add("placa") ? $"Placa de vídeo a {m.GpuTemp}°: levante o notebook ou limite o FPS"
            : boil >= 60 && said.Add("processador") ? $"Processador a {cpu}°: levante o notebook ou limite o FPS" : null;
        if (text != null) quiet = 10;
        return text;
    }
}

/// Junta uma leitura por segundo enquanto o jogo está aberto.
class MatchLog(string profile, int cap = 0)
{
    readonly Holder holder = new(cap);
    readonly Dictionary<string, int> held = [];
    public const int Shortest = 60; // segundos jogando; menos que isso é só abrir e fechar
    const int Points = 120;
    readonly DateTime at = DateTime.Now;
    readonly List<(double Fps, double Low)?> seconds = []; // null: outro programa na frente
    Sample? last;
    int stutters, gpu, cpu;
    double free = double.MaxValue;

    public void Add(Sample? s, Machine m, bool front)
    {
        if (!front) { seconds.Add(null); return; }
        seconds.Add((s?.Fps ?? 0, s?.Low ?? 0));
        var who = holder.Next(m, s?.Fps ?? 0);
        held[who] = held.GetValueOrDefault(who) + 1;
        gpu = Math.Max(gpu, m.GpuTemp);
        free = Math.Min(free, m.Free);
        if (s is null || ReferenceEquals(s, last)) return; // o ajudante mede no próprio ritmo: não conta a mesma leitura duas vezes
        last = s;
        cpu = Math.Max(cpu, s.CpuTemp);
        stutters += s.Ms.Count(ms => ms > 50);
    }

    public int Playing => seconds.Count(s => s != null);

    public Match? Finish()
    {
        var played = seconds.OfType<(double Fps, double Low)>().ToList();
        if (played.Count < Shortest) return null;
        double[] fps = [.. played.Select(x => x.Fps).Where(x => x > 0)], low = [.. played.Select(x => x.Low).Where(x => x > 0).Order()];

        // O gráfico vai do primeiro quadro medido ao último instante com o jogo na frente.
        var from = Math.Max(0, seconds.FindIndex(x => x?.Fps > 0));
        var shown = seconds[from..(seconds.FindLastIndex(x => x != null) + 1)];
        var n = Math.Min(Points, shown.Count);
        int?[] Line(Func<(double Fps, double Low), double> value) => fps.Length == 0 ? [] : [.. Enumerable.Range(0, n).Select(i =>
        {
            double[] part = [.. shown[(i * shown.Count / n)..((i + 1) * shown.Count / n)].OfType<(double, double)>().Select(value).Where(x => x > 0)];
            return part.Length == 0 ? (int?)null : (int)Math.Round(part.Average());
        })];

        // O 1% já é uma média de 30 s; a mediana dele não deixa uma tela de carregamento pesar na partida toda.
        return new(at, played.Count, shown.Count, profile, fps.Length == 0 ? 0 : Math.Round(fps.Average(), 1), low.Length == 0 ? 0 : low[low.Length / 2],
            fps.Length == 0 ? 0 : Math.Round(stutters * 60.0 / fps.Length, 1), gpu, cpu, Math.Round(free, 1), Line(x => x.Fps), Line(x => x.Low),
            held.FirstOrDefault(h => h.Value * 2 > played.Count).Key ?? "");
    }
}

/// As últimas partidas de cada jogo, da mais nova para a mais antiga.
class History
{
    const int Keep = 30;
    readonly string file;
    readonly Dictionary<string, List<Match>> games = [];

    public History(string file)
    {
        this.file = file;
        try { if (File.Exists(file)) games = JsonSerializer.Deserialize<Dictionary<string, List<Match>>>(File.ReadAllText(file))!; }
        catch (JsonException) { File.Move(file, file + ".ruim", true); } // um histórico estragado não pode impedir o launcher de abrir
    }

    public IReadOnlyList<Match> Of(string game) => games.GetValueOrDefault(game) ?? [];

    public void Add(string game, Match m)
    {
        if (!games.TryGetValue(game, out var list)) games[game] = list = [];
        list.Insert(0, m);
        if (list.Count > Keep) list.RemoveRange(Keep, list.Count - Keep);
        Save();
    }

    public void Forget(string game) { if (games.Remove(game)) Save(); }

    void Save()
    {
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(games));
        File.Move(file + ".tmp", file, true);
    }
}
