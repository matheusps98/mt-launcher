using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

/// MTLauncher.exe --selftest: sai com 0 se tudo passar.
static class SelfTest
{
    static int failed;
    static void Is(bool ok, string what) { Console.WriteLine((ok ? "ok    " : "FALHA ") + what); if (!ok) failed++; }

    public static int Run()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var tmp = Directory.CreateTempSubdirectory("launcher-test").FullName;
        try { Profiles(); Copy(tmp); Scan(tmp); if (Library.Gpu().Name != "") Driver(); else Console.WriteLine("--    sem placa NVIDIA, driver não testado"); Controller(); ClosedGame(); Shop(tmp); Matches(tmp); Quality(tmp); Upgrade(); Machine(); Admin(); }
        catch (Exception e) { Is(false, e.ToString()); }
        finally { Directory.Delete(tmp, true); }
        Console.WriteLine(failed == 0 ? "tudo certo" : failed + " falha(s)");
        return failed == 0 ? 0 : 1;
    }

    static void Profiles()
    {
        Is(Library.Generation("NVIDIA GeForce RTX 3050 6GB Laptop GPU") == 30 && Library.Generation("NVIDIA GeForce RTX 5090") == 50 && Library.Generation("NVIDIA GeForce GTX 1650") == 0, "geração da placa");
        Is(Settings.Defaults().SelectMany(p => p.Values).All(v => Settings.All.Any(s => s.Key == v.Key && s.Options.Any(o => o.V == v.Value))), "perfis prontos só usam opções que existem");
        var p = new Profile { Values = new() { ["dlss5"] = "on", ["dlss"] = "perf", ["model"] = "k" } };
        Is(Settings.Driver(p, 30).ContainsKey(0x10E41E04) && !Settings.Driver(p, 0).ContainsKey(0x10E41E04), "DLSS 5 liga em RTX 20 ou mais nova");
        const string found = """{"items":[{"id":1,"name":"God of War Ragnarök"},{"id":2,"name":"God of War"}]}""";
        Is(Art.PickApp(found, "god-of-war") == 2 && Art.PickApp(found, "GoW") == 1 && Art.PickApp("""{"items":[]}""", "x") is null, "arte da Steam: nome idêntico ganha do primeiro resultado");
        Is(Settings.Driver(p, 30) is var d && d[0x10AFB768] == 0 && d[0x10E41DF3] == 11 && d[0x10E41E01] == 1, "modo e modelo do DLSS convivem");
        Is(Settings.PowerPlans().Any(x => x.V == Settings.ActivePlan()), "plano de energia ativo está na lista");
    }

    static void Copy(string tmp)
    {
        string hd = Path.Combine(tmp, "hd"), ssd = Path.Combine(tmp, "ssd");
        void Put(string f, string text, int minutes) { Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, text); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(minutes)); }
        Put(Path.Combine(hd, "a.bin"), "jogo", -60);
        Put(Path.Combine(hd, "saves", "s.sav"), "antigo", -60);
        Library.CopyNewer(hd, ssd, (_, _, _) => { }, default);
        Is(File.ReadAllText(Path.Combine(ssd, "saves", "s.sav")) == "antigo", "copia para o SSD com subpastas");

        Put(Path.Combine(ssd, "saves", "s.sav"), "novo", 0);
        Library.CopyNewer(hd, ssd, (_, _, _) => { }, default);
        Is(File.ReadAllText(Path.Combine(ssd, "saves", "s.sav")) == "novo", "não troca save novo por antigo");
        Library.CopyNewer(ssd, hd, (_, _, _) => { }, default);
        Is(File.ReadAllText(Path.Combine(hd, "saves", "s.sav")) == "novo", "save novo volta para o HD");

        Put(Path.Combine(hd, "b.bin"), "b", 0);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var cancelled = false;
        try { Library.CopyNewer(hd, ssd, (_, _, _) => { }, stop.Token); } catch (OperationCanceledException) { cancelled = true; }
        Is(cancelled && !Directory.EnumerateFiles(ssd, "*.launcher-part", SearchOption.AllDirectories).Any(), "cancelar não deixa arquivo pela metade");

        Is(Library.Preload(hd, 5, (_, _, _) => { }, default) >= 5 && Library.Preload(hd, 5, (_, _, _) => { }, stop.Token) == 0, "pré-carga respeita o limite e o pular");
    }

    static void Scan(string tmp)
    {
        var lib = Path.Combine(tmp, "jogos");
        void Exe(string rel, int size) { var f = Path.Combine(lib, rel); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllBytes(f, new byte[size]); }
        Exe(@"Um\bin\Um.exe", 500); Exe(@"Um\redist\vc_redist.x64.exe", 900); Exe(@"Dois\Dois.exe", 10); Directory.CreateDirectory(Path.Combine(lib, "Vazia"));
        var found = Library.Scan(lib, []).OrderBy(g => g.Name).ToList();
        Is(found.Count == 2 && found[1].Exe == @"bin\Um.exe", "acha um jogo por subpasta e ignora instaladores");
        Is(Library.Scan(Path.Combine(lib, "Dois"), []).Single().Name == "Dois", "aceita a pasta do próprio jogo");
    }

    static void Controller()
    {
        const int guide = 0x400, menu = 0x10, y = 0x8000, up = 1;
        // aperta os botões dados por um tempo, lendo a cada 30 ms como no programa
        static List<(Shortcut Does, int Value)> Play(params (int Buttons, int Ms)[] keys)
        {
            var watch = new GuideWatch();
            var done = new List<(Shortcut, int)>();
            long now = 1000;
            foreach (var (buttons, ms) in keys)
                for (var end = now + ms; now < end; now += 30)
                    if (watch.Step(buttons, now, 5000) is var r && r.Does != Shortcut.None) done.Add(r);
            return done;
        }
        var full = Play((guide, 5200), (0, 60));
        Is(full.Count(x => x.Does == Shortcut.Home) == 1 && full.Count(x => x.Does == Shortcut.Hold) > 50, "segurar o botão Xbox por 5 s dispara uma vez");
        var early = Play((guide, 4800), (0, 60));
        Is(early.All(x => x.Does == Shortcut.Hold) && early[^1].Value == 0, "soltar antes do fim desiste e some com o aviso");
        Is(Play((guide, 300), (0, 60)).Count == 0, "toque rápido no botão Xbox não faz nada");
        Is(Play((guide, 200), (guide | y, 5500), (0, 60)) is [(Shortcut.Stats, 0)], "Xbox + Y dispara uma vez e não conta como segurar");
        Is(Play((y, 500), (y | guide, 5500)).Count == 0, "botão do jogo apertado antes não vira atalho");
        Is(Play((menu, 60), (menu | guide, 5500)) is [(Shortcut.Menu, 0)], "Menu e Xbox juntos valem mesmo se o Menu chegar primeiro");
        Is(Play((guide, 100), (guide | up, 700)).Count(x => x.Does == Shortcut.VolumeUp) is >= 3 and <= 5, "volume repete enquanto segura");
    }

    /// O jogo fecha entre uma leitura e outra, e a janela guardada deixa de existir.
    static void ClosedGame()
    {
        IntPtr gone;
        using (var game = new Form()) gone = game.Handle;
        var broke = "";
        try
        {
            using var ring = new HoldRing();
            ring.Update(50, "teste", gone);
            using var stats = new Overlay("linha", "tc", () => null, () => gone);
            stats.Flip();
        }
        catch (ArgumentException e) { broke = " (" + e.Message + ")"; }
        Is(broke == "", "faixa e aviso aguentam o jogo fechar" + broke);
    }

    /// O executável do jogo abre o programa da loja, em outra pasta, e sai; depois a loja abre o jogo.
    static void Shop(string tmp)
    {
        string root = Path.Combine(tmp, "Cidade"), shop = Path.Combine(tmp, "Loja", "loja.exe"), start = Path.Combine(root, "abrir.exe"), play = Path.Combine(root, "cidade.exe");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.GetDirectoryName(shop)!);
        foreach (var to in new[] { shop, start, play }) File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), to);
        File.WriteAllText(Path.Combine(root, "1.cmd"), $"@start \"\" /b \"{shop}\" /c 2.cmd\r\n");
        File.WriteAllText(Path.Combine(root, "2.cmd"), $"@ping -n 3 127.0.0.1 >nul\r\n@start \"\" /b \"{play}\" /c ping -n 3 127.0.0.1 >nul\r\n");

        var tree = new GameTree(root, start);
        using (var p = Process.Start(new ProcessStartInfo(start, "/c 1.cmd") { WorkingDirectory = root, CreateNoWindow = true, UseShellExecute = false })!) tree.Started(p.Id);
        bool waited = false, found = false, over = false;
        for (int i = 0; i < 150 && !over; i++)
        {
            Thread.Sleep(100);
            tree.Look();
            using var main = tree.Main(0);
            waited |= main is null && tree is { Outside: true, Moved: false };
            found |= waited && tree.Moved && main?.ProcessName == "cidade";
            over = found && tree.Mine.Length == 0;
        }
        Is(waited && found && over, $"acompanha o jogo aberto pelo programa da loja (espera {waited}, achou {found}, fechou {over})");
        Is(new GameTree(tmp, Path.Combine(tmp, "x.exe")) is var none && none.Mine.Length == 0 && !none.Outside, "sem jogo aberto não acompanha nada");
    }

    static void Matches(string tmp)
    {
        static Machine Pc(double free = 5, int gpu = 70) => new(40, 11, free, 99, gpu, 90, 3);
        static Sample Second(double fps, double low, params double[] ms) => new(80, [5000], fps, low, ms, true);

        var log = new MatchLog("Equilibrado");
        for (int i = 0; i < 10; i++) log.Add(null, Pc(), true); // carregando, sem quadros
        for (int i = 0; i < 100; i++) log.Add(Second(100, 80, 10, 11), Pc(), true);
        for (int i = 0; i < 40; i++) log.Add(Second(1, 1), Pc(0.1, 99), false); // outro programa na frente
        var hitch = Second(60, 20, 10, 120, 90);
        log.Add(hitch, Pc(0.8, 81), true);
        log.Add(hitch, Pc(), true); // a mesma leitura outra vez
        for (int i = 0; i < 98; i++) log.Add(Second(50, 40, 20), Pc(), true);
        for (int i = 0; i < 25; i++) log.Add(null, Pc(), false); // o launcher na frente, no fim
        var m = log.Finish()!;
        Is(m.Seconds == 210 && Math.Abs(m.Fps - 75.1) < .2 && m.Low == 80 && m is { Gpu: 81, Cpu: 80, Free: 0.8 }, $"resume a partida só com o jogo na frente ({m.Seconds} s, {m.Fps} FPS, 1% {m.Low})");
        Is(m.Stutters == 0.6, $"conta cada travada uma vez ({m.Stutters} por minuto)");
        Is(m is { Line.Length: 120, Span: 240 } && m.Line[0] == 100 && m.Line[^1] == 50 && m.Line.Count(x => x is null) is >= 18 and <= 21, "o gráfico começa no primeiro quadro e mostra as pausas");
        var brief = new MatchLog("x");
        for (int i = 0; i < 59; i++) brief.Add(Second(60, 60), Pc(), true);
        Is(brief.Finish() is null, "abrir e fechar não conta como partida");
        var blind = new MatchLog("x");
        for (int i = 0; i < 60; i++) blind.Add(null, Pc(), true);
        Is(blind.Finish() is { Fps: 0, Line.Length: 0, Seconds: 60, Gpu: 70 }, "sem administrador guarda tempo e temperatura");

        var file = Path.Combine(tmp, "history.json");
        var history = new History(file);
        for (int i = 0; i < 35; i++) history.Add("a", m with { Seconds = 100 + i });
        var again = new History(file).Of("a");
        Is(again.Count == 30 && again[0].Seconds == 134 && again[0].Line.SequenceEqual(m.Line), "guarda as 30 últimas partidas");
        File.WriteAllText(file, "{quebrado");
        Is(new History(file).Of("a").Count == 0 && File.Exists(file + ".ruim"), "histórico estragado não impede de abrir");
    }

    static void Quality(string tmp)
    {
        // o começo dos arquivos de verdade, com comentário, acento e a mesma chave em outra seção
        string root = Path.Combine(tmp, "jogos"), gow = Path.Combine(root, "gow", "GoW.exe"), ini = Path.Combine(root, "gow", "settings.ini"), kept = Path.Combine(tmp, "originais", "a.ini");
        string bat = Path.Combine(root, "bat", "Binaries", "Win64", "BatmanAK.exe"), sys = Path.Combine(root, "bat", "BmGame", "Config", "BmSystemSettings.ini");
        const string before = "[Settings]\r\nMonitor=0\r\nDLSSQuality=Balanced          ; Values: Off, Performance\r\nFSRQuality=Off                ; Values: Off\r\nRenderScale=100\r\nPreset=Original               ; Valores é\r\nTextureQuality=High           ; Values: Min\r\nShadowQuality=Ultra";
        Directory.CreateDirectory(Path.GetDirectoryName(ini)!);
        Directory.CreateDirectory(Path.GetDirectoryName(sys)!);
        File.WriteAllText(ini, before);
        var tune = new Tune { Goal = 60, Level = 0 };
        Pc intel = new(0, 0), dell = new(6, 30);
        Tuner.Apply(gow, kept, tune, intel);
        var low = File.ReadAllText(ini);
        Is(low.Contains("FSRQuality=Performance                ; Values: Off") && low.Contains("DLSSQuality=Off          ;") && low.Contains("TextureQuality=Min ") && low.EndsWith("ShadowQuality=Low") && low.Contains("Valores é"), "vídeo integrado: nível mínimo com FSR, sem mexer no resto do arquivo");
        tune.Level = 3;
        Tuner.Apply(gow, kept, tune, dell);
        Is(File.ReadAllText(ini) is var high && high.Contains("DLSSQuality=Quality") && high.Contains("FSRQuality=Off") && high.Contains("TextureQuality=High"), "placa RTX: nível alto com DLSS");
        File.WriteAllText(ini, File.ReadAllText(ini).Replace("Monitor=0", "Monitor=1")); // o jogador mudou outra coisa no meio
        Tuner.Restore(gow, kept);
        Is(File.ReadAllText(ini) == before.Replace("Monitor=0", "Monitor=1") && !File.Exists(kept), "devolve os ajustes originais e mantém o que o jogador mudou");

        File.WriteAllText(sys, "[SystemSettings]\r\nMaxFPS=30.000000\r\nMotionBlur=True\r\nMotionBlurPause=True\r\nTextureResolution=2\r\nDefaultMaxFPS=30.000000\r\n\r\n[SystemSettingsMobile]\r\nMotionBlur=True\r\nMaxFPS=30.000000\r\n");
        Tuner.Apply(bat, kept, new() { Goal = 90, Level = 2 }, new(2, 0));
        Is(File.ReadAllText(sys) == "[SystemSettings]\r\nMaxFPS=90.000000\r\nMotionBlur=True\r\nMotionBlurPause=True\r\nTextureResolution=0\r\nDefaultMaxFPS=30.000000\r\n\r\n[SystemSettingsMobile]\r\nMotionBlur=True\r\nMaxFPS=30.000000\r\n", "Batman: solta o limite de FPS, texturas cabem na placa e as outras seções ficam iguais");
        Is(Tuner.For(@"C:\x\GOW.EXE") != null && Tuner.For("outro.exe") is null, "só ajusta jogos que conhece");

        static Match Played(int fps, int low, int seconds = 300) => new(DateTime.Now, seconds, seconds, "x", fps, low, 0, 0, 0, 5, [20, fps, fps, null, fps, fps], []);
        static (int Level, int Top) After(int level, int fps, int low, int top = 4, int cap = 120, int seconds = 300) { var t = new Tune { Goal = 60, Level = level, Top = top }; Tuner.Learn(t, Played(fps, low, seconds), cap); return (t.Level, t.Top); }
        Is(After(3, 48, 40) == (2, 2) && After(3, 30, 20) == (1, 2) && After(0, 20, 10) == (0, 0), "abaixo da meta desce, e bem abaixo desce dois");
        Is(After(2, 103, 85) == (3, 4) && After(2, 60, 58) == (3, 4) && After(2, 60, 40) == (2, 4) && After(2, 65, 50) == (2, 4), "com folga sobe; no limite, só se ficou liso");
        Is(After(2, 103, 85, top: 2) == (2, 2), "não volta a um nível que já ficou pesado");
        Is(After(3, 40, 38, cap: 40) == (4, 4) && After(3, 20, 10, seconds: 119) == (3, 4), "não culpa o jogo pelo limite de FPS nem por partida curta");
        Is(Tuner.Start(intel, 60) == 0 && Tuner.Start(dell, 60) == 3 && Tuner.Start(dell, 90) == 2 && Tuner.Start(new(12, 40), 60) == 4, "começa pelo tamanho da placa");
        Is(Tuner.Hz() >= 24 && Tuner.Vram() >= 0, $"lê a tela ({Tuner.Hz()} Hz) e a memória da placa ({Tuner.Vram():0.0} GB)");
    }

    static void Upgrade()
    {
        const string good = "https://github.com/matheusps98/mt-launcher/releases/download/v1.3.1/MT-Launcher-Setup.exe";
        static string Json(string tag, string url, string digest) => $$"""{"tag_name":"{{tag}}","assets":[{"name":"leia.txt","digest":null,"browser_download_url":""},{"name":"MT-Launcher-Setup.exe","digest":{{digest}},"browser_download_url":"{{url}}"}]}""";
        var now = new Version(1, 3, 0, 0);
        Is(Updater.Pick(Json("v1.3.1", good, "\"sha256:ab\""), now) is { Version: "1.3.1", Sha256: "ab" }, "acha a versão nova");
        Is(new[] { "v1.3.0", "v1.2.9", "teste" }.All(t => Updater.Pick(Json(t, good, "\"sha256:ab\""), now) is null), "ignora versão igual ou antiga");
        Is(Updater.Pick(Json("v1.3.1", good.Replace("matheusps98", "outro"), "\"sha256:ab\""), now) is null && Updater.Pick(Json("v1.3.1", good, "null"), now) is null, "recusa instalador de outro lugar ou sem conferência");
        using var abc = new MemoryStream("abc"u8.ToArray());
        Is(Updater.Matches(abc, "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD") && !Updater.Matches(abc, "00"), "confere o arquivo baixado");
    }

    static void Machine()
    {
        const long s = TimeSpan.TicksPerSecond;
        List<long> steady = [.. Enumerable.Range(0, 301).Select(i => i * s / 60)], hitch = [.. steady, steady[^1] + s / 10];
        var (fps, low, ms) = FrameTrace.Measure(steady, steady[^1]);
        Is(Math.Abs(fps - 60) < 1 && Math.Abs(low - 60) < 1 && ms.Length is >= 29 and <= 32, "60 quadros por segundo são medidos como 60 FPS");
        Is(FrameTrace.Measure(hitch, hitch[^1]) is var h && h.Low < 30 && h.Ms.Max() > 90, "uma travada aparece no 1% e no gráfico");
        Is(FrameTrace.Measure(steady, steady[^1] + 5 * s).Fps == 0, "jogo parado não mostra FPS antigo");

        var before = Settings.ActivePlan();
        try
        {
            var plan = Ultra.CreatePlan();
            Settings.PowerCfg("/setactive " + plan);
            Is(Ultra.CreatePlan() == Settings.ActivePlan(), "cria e ativa o plano de energia máximo");
        }
        finally { Settings.PowerCfg("/setactive " + before); Ultra.DeletePlan(); }
        Is(!Ultra.PlanExists && Settings.ActivePlan() == before, "devolve o plano que estava ativo e apaga o outro");

        using var other = Process.Start(new ProcessStartInfo("ping", "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            var count = Ultra.SlowOthers(@"C:\nenhum-jogo", "nenhum-jogo");
            var slow = Ultra.IsSlow(other);
            Ultra.RestoreOthers();
            Is(count > 0 && slow && !Ultra.IsSlow(other), $"modo econômico liga e desliga em {count} programas");
        }
        finally { Ultra.RestoreOthers(); other.Kill(); }

        var m = Stats.Read();
        Is(m.Ram > 0 && (Library.Gpu().Name == "" || m.GpuTemp is > 0 and < 120), $"lê a máquina: {m}");
    }

    /// Só roda em terminal de administrador: contador de FPS e ventoinhas de verdade.
    static void Admin()
    {
        if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) { Console.WriteLine("--    sem administrador, FPS e ventoinhas não testados"); return; }
        using (var trace = new FrameTrace())
        {
            trace.Watch(Environment.ProcessId);
            var real = Present(50, 5000);
            Thread.Sleep(1200);
            var (fps, low, _) = trace.Read();
            Is(real > 0 && Math.Abs(fps - real) < 4, $"FPS medido {fps}, apresentado {real:0.0}, 1% {low}");
        }
        if (Cooler.Open() is not { } cooler) { Console.WriteLine("--    este computador não tem o controle térmico da Dell"); return; }
        int mode = cooler.Mode;
        Console.WriteLine($"      perfil {mode:X2}, processador {cooler.CpuTemp()} °C, ventoinhas {string.Join(" e ", cooler.Rpm())} rpm");
        Is(cooler.CpuTemp() > 0 && cooler.Rpm().Length > 0, "lê temperatura e rotação");
        try
        {
            Is(cooler.Max() && cooler.Mode != 0 && cooler.Mode != -1, $"liga o modo mais forte: {cooler.Mode:X2}");
            Thread.Sleep(8000);
            Console.WriteLine($"      depois de 8 s, ventoinhas {string.Join(" e ", cooler.Rpm())} rpm");
        }
        finally { cooler.Restore(); }
        Is(cooler.Mode == mode, "devolve o perfil que estava antes");
    }

    [DllImport("d3d11.dll")] static extern int D3D11CreateDeviceAndSwapChain(IntPtr adapter, int driver, IntPtr software, uint flags, IntPtr levels, uint count, uint sdk, IntPtr about, out IntPtr chain, out IntPtr device, IntPtr level, IntPtr context);

    /// Apresenta quadros num ritmo conhecido, por software, e devolve os FPS reais do último segundo.
    static unsafe double Present(int fps, int ms)
    {
        using var window = new Form { Size = new(320, 200), ShowInTaskbar = false, StartPosition = FormStartPosition.Manual };
        window.Show();
        var about = stackalloc uint[18]; // DXGI_SWAP_CHAIN_DESC
        new Span<uint>(about, 18).Clear();
        (about[0], about[1], about[4], about[7], about[9], about[10], about[14]) = (320, 200, 28, 1, 0x20, 2, 1);
        *(IntPtr*)(about + 12) = window.Handle;
        if (D3D11CreateDeviceAndSwapChain(0, 5, 0, 0, 0, 0, 7, (IntPtr)about, out var chain, out var device, 0, 0) != 0) return 0;
        var present = (delegate* unmanaged<IntPtr, uint, uint, int>)(*(void***)chain)[8];
        var clock = Stopwatch.StartNew();
        List<double> at = [];
        while (clock.ElapsedMilliseconds < ms)
        {
            present(chain, 0, 0);
            at.Add(clock.Elapsed.TotalSeconds);
            Application.DoEvents();
            while (clock.Elapsed.TotalSeconds < at.Count / (double)fps) Thread.Sleep(1);
        }
        Marshal.Release(chain);
        Marshal.Release(device);
        var last = at.Where(t => t >= at[^1] - 1).ToList();
        return (last.Count - 1) / (last[^1] - last[0]);
    }

    static void Driver()
    {
        const string exe = "launcher-selftest.exe";
        const uint fps = 0x10835002;
        Nvapi.Apply(exe, new Dictionary<uint, uint?> { [fps] = 60 });
        try
        {
            Is(Nvapi.Read(exe, fps) == 60, "grava e lê ajuste no driver NVIDIA");
            Nvapi.Apply(exe, new Dictionary<uint, uint?> { [fps] = null });
            Is(Nvapi.Read(exe, fps) is null or 0, "devolve o ajuste ao padrão");
        }
        finally { Nvapi.DeleteOwnProfile(exe); }
        Is(Nvapi.Read(exe, fps) is null, "perfil de teste apagado");
    }
}
