using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.VisualBasic.Devices;

/// Uso da máquina, sem administrador. Valores da placa ficam em -1 sem NVIDIA.
record Machine(int Cpu, double Ram, double Free, int Gpu, int GpuTemp, int Watts, double Vram);

static class Stats
{
    struct Use { public uint Gpu, Memory; }
    struct Memory { public ulong Total, Free, Used; }
    [DllImport("nvml.dll")] static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensor, out uint celsius);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Use use);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint milliwatts);
    [DllImport("nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out Memory memory);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    static readonly ComputerInfo Computer = new();
    static readonly Lazy<IntPtr> Card = new(() =>
    {
        try { return nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out var d) == 0 ? d : 0; }
        catch (DllNotFoundException) { return 0; }
    });
    static long idleBefore, allBefore, readAt;
    static Machine? last;

    /// A faixa e o histórico leem no mesmo segundo: a segunda leitura repete a primeira, porque o uso do processador é medido entre uma e outra.
    public static Machine Read()
    {
        if (last != null && Environment.TickCount64 - readAt < 500) return last;
        readAt = Environment.TickCount64;
        return last = Measure();
    }

    static Machine Measure()
    {
        GetSystemTimes(out var idle, out var kernel, out var user); // o tempo do núcleo já inclui o ocioso
        long all = kernel + user, span = all - allBefore;
        var cpu = span > 0 ? (int)Math.Round(100 - 100.0 * (idle - idleBefore) / span) : 0;
        (idleBefore, allBefore) = (idle, all);
        double free = Computer.AvailablePhysicalMemory / (double)(1 << 30), ram = Computer.TotalPhysicalMemory / (double)(1 << 30) - free;
        if (Card.Value is 0) return new(cpu, ram, free, -1, -1, -1, -1);
        nvmlDeviceGetUtilizationRates(Card.Value, out var use);
        nvmlDeviceGetTemperature(Card.Value, 0, out var heat);
        nvmlDeviceGetMemoryInfo(Card.Value, out var memory);
        return new(cpu, ram, free, (int)use.Gpu, (int)heat, nvmlDeviceGetPowerUsage(Card.Value, out var mw) == 0 ? (int)(mw / 1000) : -1, memory.Used / (double)(1 << 30));
    }
}

/// Janela desenhada por cima do jogo, com transparência por ponto. Não recebe cliques nem tira o foco.
class Layer : Form
{
    public static readonly Color Ice = Color.FromArgb(234, 241, 255), Fog = Color.FromArgb(157, 176, 208), Cold = Color.FromArgb(77, 184, 255), Warm = Color.FromArgb(255, 138, 42);

    protected Layer()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
    }

    protected override bool ShowWithoutActivation => true;
    // em camadas, atravessada pelo mouse, fora do Alt+Tab, sem foco e sempre na frente
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x8000000 | 0x8; return p; } }

    /// A tela onde está o jogo. Quando ele fecha, a janela guardada some e o Windows devolve uma tela de tamanho zero.
    protected static Rectangle ScreenOf(IntPtr window) => Screen.FromHandle(window).Bounds is { Height: > 0 } b ? b : Screen.PrimaryScreen!.Bounds;

    /// Fundo escuro com a mesma inclinação das lâminas do launcher.
    protected static void Panel(Graphics g, Size size, float slant, float k)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        PointF[] shape = [new(slant, 0), new(size.Width - 1, 0), new(size.Width - 1 - slant, size.Height - 1), new(0, size.Height - 1)];
        using var back = new SolidBrush(Color.FromArgb(205, 6, 10, 19));
        using var edge = new Pen(Color.FromArgb(90, 77, 184, 255), Math.Max(1, k));
        g.FillPolygon(back, shape);
        g.DrawPolygon(edge, shape);
    }

    [StructLayout(LayoutKind.Sequential)] struct Blend { public byte Operation, Flags, Alpha, Format; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, in Point at, in Size size, IntPtr source, in Point from, int key, in Blend blend, int flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr item);

    protected void Place(Bitmap picture, Point at, bool hidden)
    {
        IntPtr screen = GetDC(0), memory = CreateCompatibleDC(screen), bits = picture.GetHbitmap(Color.FromArgb(0)), old = SelectObject(memory, bits);
        UpdateLayeredWindow(Handle, screen, at, picture.Size, memory, default, 0, new Blend { Alpha = (byte)(hidden ? 0 : 255), Format = 1 }, 2);
        SelectObject(memory, old);
        DeleteObject(bits);
        DeleteDC(memory);
        ReleaseDC(0, screen);
        SetWindowPos(Handle, -1, 0, 0, 0, 0, 1 | 2 | 0x10); // alguns jogos também se põem na frente
    }
}

/// Estatísticas por cima do jogo: não recebe cliques, não tira o foco e se redesenha uma vez por segundo.
class Overlay : Layer
{
    record Part(string Text, string Room, Color Color); // Room = texto mais largo que cabe ali, para nada pular de lugar
    record Cell(string Label, params Part[] Parts);

    static readonly Color Warn = Color.FromArgb(255, 196, 77), Hot = Color.FromArgb(255, 106, 70);
    static readonly CultureInfo Br = new("pt-BR");
    const int Toggle = 1;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    readonly string style, corner;
    readonly Func<Sample?> helper;
    readonly Func<IntPtr> game;
    readonly Queue<double> graph = new();
    readonly Holder holder;
    string holds = ""; // a sigla de quem segura o FPS
    readonly System.Windows.Forms.Timer tick = new() { Interval = 1000 };
    bool hidden;

    public Overlay(string style, string corner, Func<Sample?> helper, Func<IntPtr> game, int cap = 0)
    {
        (this.style, this.corner, this.helper, this.game, holder) = (style, corner, helper, game, new(cap));
        Text = "MT Launcher estatísticas";
        Stats.Read(); // a primeira leitura só marca o ponto de partida do uso do processador
        tick.Tick += (_, _) => Draw();
        Shown += (_, _) => { RegisterHotKey(Handle, Toggle, 2 | 4 | 0x4000, (uint)Keys.O); Draw(); tick.Start(); }; // Ctrl + Shift + O
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312 && m.WParam == Toggle) Flip();
        base.WndProc(ref m);
    }
    public void Flip() { hidden = !hidden; Draw(); }
    protected override void Dispose(bool disposing) { if (disposing) tick.Dispose(); base.Dispose(disposing); }

    static Color Heat(int t, int warm, int hot) => t >= hot ? Hot : t >= warm ? Warn : Ice;

    List<Cell> Cells(Sample? s, Machine m)
    {
        var fps = new Part(s is { Fps: > 0 } ? s.Fps.ToString("0") : "--", "000", Ice);
        if (style == "fps") return [new("FPS", fps)];
        var cells = new List<Cell> { new("FPS", fps), new("1%", new Part(s is { Low: > 0 } ? s.Low.ToString("0") : "--", "000", Ice)) };
        if (m.Gpu >= 0)
        {
            var gpu = new List<Part> { new(m.Gpu + "%", "100%", Ice), new(m.GpuTemp + "°", "00°", Heat(m.GpuTemp, 78, 86)) };
            if (m.Watts >= 0) gpu.Add(new(m.Watts + " W", "000 W", Fog));
            cells.Add(new("GPU", [.. gpu]));
            cells.Add(new("VRAM", new Part(m.Vram.ToString("0.0", Br) + " GB", "00,0 GB", Ice)));
        }
        cells.Add(s is { CpuTemp: > 0 } ? new("CPU", new(m.Cpu + "%", "100%", Ice), new(s.CpuTemp + "°", "000°", Heat(s.CpuTemp, 88, 96))) : new("CPU", new Part(m.Cpu + "%", "100%", Ice)));
        cells.Add(new("RAM", new Part(m.Ram.ToString("0.0", Br) + " GB", "00,0 GB", Ice)));
        if (s?.Fans is { Length: > 0 } fans && fans.Max() is > 0 and var rpm) cells.Add(new("RPM", new Part(rpm.ToString("#,0", Br), "0.000", s.Ultra ? Cold : Ice)));
        return cells;
    }

    void Draw()
    {
        var s = helper();
        foreach (var ms in s?.Ms ?? []) graph.Enqueue(ms);
        while (graph.Count > 120) graph.Dequeue();
        var screen = ScreenOf(game() is var h && h != 0 ? h : Handle);
        var now = Stats.Read();
        holds = holder.Next(now, s?.Fps ?? 0) switch { "limit" => "FPS", "gpu" => "GPU", "cpu" => "CPU", _ => "" };
        using var picture = Render(Cells(s, now), screen.Height / 1080f);
        var gap = screen.Height / 90;
        var at = new Point(
            corner[1] == 'e' ? screen.Left + gap : corner[1] == 'c' ? screen.Left + (screen.Width - picture.Width) / 2 : screen.Right - picture.Width - gap,
            corner[0] == 't' ? screen.Top + gap : screen.Bottom - picture.Height - gap);
        Place(picture, at, hidden || ActiveForm is { } front && front.Handle != game()); // com o launcher na frente, sai do caminho
    }

    Bitmap Render(List<Cell> cells, float k)
    {
        using var big = new Font("Bahnschrift SemiBold", 19 * k, GraphicsUnit.Pixel);
        using var value = new Font("Bahnschrift SemiBold", 15 * k, GraphicsUnit.Pixel);
        using var label = new Font("Bahnschrift", 11.5f * k, GraphicsUnit.Pixel);
        using var probe = Graphics.FromHwnd(0);
        var f = StringFormat.GenericTypographic;
        float Wide(string t, Font x) => probe.MeasureString(t, x, 9999, f).Width;
        Font Of(int i) => i == 0 ? big : value;
        var block = style == "bloco";
        float pad = 12 * k, line = 30 * k, row = 21 * k, part = 7 * k, between = 16 * k, plot = style == "fps" ? 0 : 84 * k;
        var labels = cells.Max(c => Wide(c.Label, label)) + 10 * k;
        float Values(int i) => cells[i].Parts.Sum(p => Wide(p.Room, Of(i)) + part) - part;
        float Width(int i) => Wide(cells[i].Label, label) + 6 * k + Values(i);
        var slant = block ? 0 : 5 * k; // a mesma inclinação do launcher

        var w = block ? pad * 2 + labels + Enumerable.Range(0, cells.Count).Max(Values) : pad * 2 + slant * 2 + Enumerable.Range(0, cells.Count).Sum(Width) + between * (cells.Count - 1) + (plot > 0 ? plot + between : 0);
        var height = block ? pad * 1.4f + row * cells.Count + 30 * k : line;
        var b = new Bitmap((int)Math.Ceiling(w), (int)Math.Ceiling(height));
        using var g = Graphics.FromImage(b);
        Panel(g, b.Size, slant * 2, k);

        void Say(string t, Font x, Color c, float left, float middle)
        {
            using var brush = new SolidBrush(c);
            g.DrawString(t, x, brush, left, middle - x.GetHeight(g) / 2 + k * .6f, f);
        }
        void Cell(int i, float left, float middle, float room)
        {
            Say(cells[i].Label, label, cells[i].Label == holds ? Cold : Fog, left, middle + (i == 0 ? 2 : 1) * k);
            left += room;
            foreach (var p in cells[i].Parts)
            {
                var full = Wide(p.Room, Of(i));
                Say(p.Text, Of(i), p.Color, block ? left : left + full - Wide(p.Text, Of(i)), middle);
                left += full + part;
            }
        }
        void Plot(float left, float top, float wide, float tall)
        {
            var points = graph.ToArray();
            if (points.Length < 2) return;
            var limit = Math.Max(33.4, points.Max()); // 33 ms = 30 FPS no topo do gráfico
            using var pen = new Pen(Cold, 1.4f * k) { LineJoin = LineJoin.Round };
            g.DrawLines(pen, points.Select((ms, i) => new PointF(left + wide * (i + 120 - points.Length) / 119f, top + tall - (float)(ms / limit) * tall)).ToArray());
        }

        if (block)
        {
            for (int i = 0; i < cells.Count; i++) Cell(i, pad, pad * .7f + row * (i + .5f), labels);
            Plot(pad, height - pad * .7f - 24 * k, w - pad * 2, 22 * k);
            return b;
        }
        var x = pad + slant;
        for (int i = 0; i < cells.Count; i++)
        {
            Cell(i, x, height / 2, Wide(cells[i].Label, label) + 6 * k);
            x += Width(i) + between;
            if (i == 1) { Plot(x, 6 * k, plot, line - 12 * k); x += plot + between; }
        }
        return b;
    }
}

/// Aviso enquanto o botão Xbox está sendo segurado: soltar antes do fim desiste.
static class Turn
{
    [DllImport("user32.dll")] static extern void mouse_event(uint what, int x, int y, uint data, IntPtr extra);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);

    /// O Windows só deixa trocar a janela da frente quem gerou o último clique ou tecla, e o controle não conta.
    /// Por isso vai antes um movimento de mouse de zero pontos.
    public static void Give(IntPtr window)
    {
        mouse_event(0, 0, 0, 0, 0);
        SetForegroundWindow(window);
    }
}

/// Recado da bateria do controle por cima do jogo. Some sozinho.
class Note : Layer
{
    readonly System.Windows.Forms.Timer gone = new() { Interval = 7000 };
    public Note() => gone.Tick += (_, _) => { gone.Stop(); Hide(); };

    public void Say(string text, IntPtr over)
    {
        if (!Visible) Show();
        var screen = ScreenOf(over != 0 ? over : Handle);
        var k = screen.Height / 1080f;
        using var font = new Font("Bahnschrift SemiBold", 21 * k, GraphicsUnit.Pixel);
        using var probe = Graphics.FromHwnd(0);
        var size = new Size((int)(probe.MeasureString(text, font).Width + 112 * k), (int)(60 * k));
        using var b = new Bitmap(size.Width, size.Height);
        using (var g = Graphics.FromImage(b))
        {
            Panel(g, size, 12 * k, k);
            using var line = new Pen(Warm, 2.5f * k);
            using var fill = new SolidBrush(Warm);
            float x = 32 * k, y = size.Height / 2f - 9 * k; // pilha quase vazia
            g.DrawRectangle(line, x, y, 32 * k, 18 * k);
            g.FillRectangle(fill, x + 34 * k, y + 5 * k, 4 * k, 8 * k);
            g.FillRectangle(fill, x + 4 * k, y + 4 * k, 6 * k, 10 * k);
            using var ice = new SolidBrush(Ice);
            g.DrawString(text, font, ice, x + 48 * k, (size.Height - font.GetHeight(g)) / 2);
        }
        Place(b, new(screen.Left + (screen.Width - size.Width) / 2, screen.Bottom - size.Height - (int)(180 * k)), false); // acima do aviso de segurar o botão Xbox
        gone.Stop();
        gone.Start();
    }
}

class HoldRing : Layer
{
    public void Update(int pct, string text, IntPtr over)
    {
        if (pct == 0) { Hide(); return; }
        if (!Visible) Show();
        var screen = ScreenOf(over != 0 ? over : Handle);
        var k = screen.Height / 1080f;
        using var font = new Font("Bahnschrift SemiBold", 21 * k, GraphicsUnit.Pixel);
        using var probe = Graphics.FromHwnd(0);
        var size = new Size((int)(probe.MeasureString(text, font).Width + 132 * k), (int)(76 * k));
        using var b = new Bitmap(size.Width, size.Height);
        using (var g = Graphics.FromImage(b))
        {
            Panel(g, size, 12 * k, k);
            var ball = new RectangleF(30 * k, 14 * k, 48 * k, 48 * k);
            using var track = new Pen(Color.FromArgb(60, 234, 241, 255), 5 * k);
            using var done = new Pen(Warm, 5 * k) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawEllipse(track, ball);
            g.DrawArc(done, ball, -90, pct * 3.6f);
            // o botão Xbox: X branco sobre o disco
            var c = new PointF(ball.X + ball.Width / 2, ball.Y + ball.Height / 2);
            using var white = new Pen(Color.White, 5.5f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            var r = 8.5f * k;
            g.DrawLine(white, c.X - r, c.Y - r, c.X + r, c.Y + r);
            g.DrawLine(white, c.X + r, c.Y - r, c.X - r, c.Y + r);
            using var ice = new SolidBrush(Ice);
            g.DrawString(text, font, ice, ball.Right + 16 * k, (size.Height - font.GetHeight(g)) / 2);
        }
        Place(b, new(screen.Left + (screen.Width - size.Width) / 2, screen.Bottom - size.Height - (int)(90 * k)), false);
    }
}
