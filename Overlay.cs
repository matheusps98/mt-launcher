using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.VisualBasic.Devices;

/// Uso da máquina, sem administrador. Valores da placa ficam em -1 sem NVIDIA.
record Machine(int Cpu, double Ram, int Gpu, int GpuTemp, int Watts, double Vram);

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
    static long idleBefore, allBefore;

    public static Machine Read()
    {
        GetSystemTimes(out var idle, out var kernel, out var user); // o tempo do núcleo já inclui o ocioso
        long all = kernel + user, span = all - allBefore;
        var cpu = span > 0 ? (int)Math.Round(100 - 100.0 * (idle - idleBefore) / span) : 0;
        (idleBefore, allBefore) = (idle, all);
        var ram = (Computer.TotalPhysicalMemory - Computer.AvailablePhysicalMemory) / (double)(1 << 30);
        if (Card.Value is 0) return new(cpu, ram, -1, -1, -1, -1);
        nvmlDeviceGetUtilizationRates(Card.Value, out var use);
        nvmlDeviceGetTemperature(Card.Value, 0, out var heat);
        nvmlDeviceGetMemoryInfo(Card.Value, out var memory);
        return new(cpu, ram, (int)use.Gpu, (int)heat, nvmlDeviceGetPowerUsage(Card.Value, out var mw) == 0 ? (int)(mw / 1000) : -1, memory.Used / (double)(1 << 30));
    }
}

/// Estatísticas por cima do jogo: não recebe cliques, não tira o foco e se redesenha uma vez por segundo.
class Overlay : Form
{
    record Part(string Text, string Room, Color Color); // Room = texto mais largo que cabe ali, para nada pular de lugar
    record Cell(string Label, params Part[] Parts);

    static readonly Color Ice = Color.FromArgb(234, 241, 255), Fog = Color.FromArgb(157, 176, 208), Cold = Color.FromArgb(77, 184, 255), Warn = Color.FromArgb(255, 196, 77), Hot = Color.FromArgb(255, 106, 70);
    static readonly CultureInfo Br = new("pt-BR");
    const int Toggle = 1;

    readonly string style, corner;
    readonly Func<Sample?> helper;
    readonly Func<IntPtr> game;
    readonly Queue<double> graph = new();
    readonly System.Windows.Forms.Timer tick = new() { Interval = 1000 };
    bool hidden;

    public Overlay(string style, string corner, Func<Sample?> helper, Func<IntPtr> game)
    {
        (this.style, this.corner, this.helper, this.game) = (style, corner, helper, game);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = "MT Launcher estatísticas";
        Stats.Read(); // a primeira leitura só marca o ponto de partida do uso do processador
        tick.Tick += (_, _) => Draw();
        Shown += (_, _) => { RegisterHotKey(Handle, Toggle, 2 | 4 | 0x4000, (uint)Keys.O); Draw(); tick.Start(); }; // Ctrl + Shift + O
    }

    protected override bool ShowWithoutActivation => true;
    // em camadas, atravessada pelo mouse, fora do Alt+Tab, sem foco e sempre na frente
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x8000000 | 0x8; return p; } }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312 && m.WParam == Toggle) { hidden = !hidden; Draw(); }
        base.WndProc(ref m);
    }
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
        var screen = Screen.FromHandle(game() is var h && h != 0 ? h : Handle);
        using var picture = Render(Cells(s, Stats.Read()), screen.Bounds.Height / 1080f);
        var gap = screen.Bounds.Height / 90;
        var at = new Point(
            corner[1] == 'e' ? screen.Bounds.Left + gap : corner[1] == 'c' ? screen.Bounds.Left + (screen.Bounds.Width - picture.Width) / 2 : screen.Bounds.Right - picture.Width - gap,
            corner[0] == 't' ? screen.Bounds.Top + gap : screen.Bounds.Bottom - picture.Height - gap);
        Place(picture, at);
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
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        PointF[] shape = [new(slant * 2, 0), new(b.Width - 1, 0), new(b.Width - 1 - slant * 2, b.Height - 1), new(0, b.Height - 1)];
        using (var back = new SolidBrush(Color.FromArgb(205, 6, 10, 19))) g.FillPolygon(back, shape);
        using (var edge = new Pen(Color.FromArgb(90, 77, 184, 255), Math.Max(1, k))) g.DrawPolygon(edge, shape);

        void Say(string t, Font x, Color c, float left, float middle)
        {
            using var brush = new SolidBrush(c);
            g.DrawString(t, x, brush, left, middle - x.GetHeight(g) / 2 + k * .6f, f);
        }
        void Cell(int i, float left, float middle, float room)
        {
            Say(cells[i].Label, label, Fog, left, middle + (i == 0 ? 2 : 1) * k);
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

    // ---- janela com transparência por ponto ----

    [StructLayout(LayoutKind.Sequential)] struct Blend { public byte Operation, Flags, Alpha, Format; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, in Point at, in Size size, IntPtr source, in Point from, int key, in Blend blend, int flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr item);

    void Place(Bitmap picture, Point at)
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
