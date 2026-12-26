using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

static class Program
{
    static Mutex? single; // enquanto existir, o instalador e um segundo launcher sabem que este está aberto
    public static bool Lock() { single = new(true, "MT Launcher", out var first); return first; }
    public static void Unlock() => single?.Dispose();

    [STAThread]
    static int Main(string[] args)
    {
        // Alguns programas ligam este ajuste para si e o passam a quem abrem. Herdado pelo jogo, ele impede
        // o programa da loja de achar o executável na própria pasta ("spawn Cities2.exe ENOENT").
        Environment.SetEnvironmentVariable("NoDefaultCurrentDirectoryInExePath", null);
        if (args.Contains("--selftest")) return SelfTest.Run();
        if (args.Contains("--helper")) return Helper.Run();
        if (args.Contains("--install-task")) return Helper.InstallTask();
        if (args.Contains("--pad")) return Pad.Agent(args);
        if (args is ["--links", var links]) return Part.Run(links);
        if (!Lock()) { global::Main.Tell(Shortcut.Show); return 0; } // já aberto: traz a janela para a frente
        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.Dark); // barra de título escura
        Application.Run(new Main(args.Contains("--big")));
        return 0;
    }
}

class Main : Form
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    const string Origin = "https://launcher.example/";

    readonly WebView2 web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(6, 10, 19) };
    readonly Library lib = new();
    readonly Updater update = new();
    Phone phone = null!;
    CancellationTokenSource? near; // procura de controles por Bluetooth
    CancellationTokenSource? job; // uma tarefa por vez: copiar e jogar disputariam o mesmo HD
    string jobKind = "", jobGame = "";
    bool jobLive; // o jogo já abriu
    long lastProgress;
    FormWindowState before;

    public Main(bool big)
    {
        Text = "MT Launcher";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        BackColor = web.DefaultBackgroundColor;
        ClientSize = LogicalToDeviceUnits(new Size(1280, 800));
        MinimumSize = LogicalToDeviceUnits(new Size(900, 620));
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(web);
        lib.Tell = text => note.Say(text, lib.GameWindow);
        Load += async (_, _) =>
        {
            Big(big || lib.C.BigStart);
            try { await Start(); }
            catch (WebView2RuntimeNotFoundException)
            {
                // o Windows 11 já traz; num Windows 10 desatualizado pode faltar
                if (MessageBox.Show("Falta o WebView2, um componente gratuito da Microsoft que desenha a tela do launcher.\n\nAbrir a página de download? Nela, baixe o Evergreen Bootstrapper, instale e abra o MT Launcher de novo.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    Process.Start(new ProcessStartInfo("https://developer.microsoft.com/microsoft-edge/webview2/") { UseShellExecute = true })?.Dispose();
                Close();
            }
        };
        Drives.Back += () => { if (IsHandleCreated) BeginInvoke(() => Post(new { ev = "drives" })); };
        Pad.HoldMs = lib.C.PadHold;
        if (lib.C.PcId == "") lib.C.PcId = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8));
        phone = new Phone(lib.C.Phones, lib.C.PcId, links => { if (IsHandleCreated) BeginInvoke(() => { lib.C.Phones = links; lib.Save(); }); }, () => { if (IsHandleCreated) BeginInvoke(() => Post(new { ev = "phone", phone = phone.View() })); });
        var window = Handle; // a leitura do controle roda fora da janela e só manda mensagens para ela
        new Thread(() => Pad.Listen(closing, (does, value) => PostMessage(window, PadMessage, (int)does, value))) { IsBackground = true }.Start();
        if (Pad.AgentOn) Pad.StartAgent(); // uma atualização pode ter encerrado o que fica em segundo plano
        FormClosing += (_, e) =>
        {
            if (Streaming && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; CloseCloud(); return; } // Alt+F4 fecha só o jogo em nuvem
            if (jobKind != "play") job?.Cancel();
        };
        FormClosed += (_, _) => { closing.Set(); phone.Dispose(); if (jobKind == "play") lib.EndSession(); }; // fechar no meio do jogo também devolve tudo
    }

    const int PadMessage = 0x8001;
    bool padOn;
    int charge = -1;
    long leftAt;
    readonly ManualResetEvent closing = new(false);
    readonly HoldRing ring = new();
    readonly Note note = new();
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr what, IntPtr value);

    /// Fala com o launcher que já está aberto.
    public static void Tell(Shortcut does)
    {
        using var me = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcessesByName(me.ProcessName))
            using (p) if (p.Id != me.Id && p.MainWindowHandle != 0) PostMessage(p.MainWindowHandle, PadMessage, (int)does, 0);
    }

    async void OnShortcut(Shortcut does, int value)
    {
        var name = stream != null ? cloud!.Name : jobLive ? lib.Find(jobGame).Name : "";
        var over = Streaming ? Handle : lib.GameWindow;
        ring.Update(does == Shortcut.Hold ? value : 0, name == "" ? "Segure para abrir o MT Launcher" : $"Segure para finalizar {name}", over);
        switch (does)
        {
            case Shortcut.Show: Front(); break;
            case Shortcut.Menu:
                if (Environment.TickCount64 - leftAt < 500) break; // a página já atendeu o Menu deste mesmo aperto
                if (ActiveForm != this || WindowState == FormWindowState.Minimized) Front();
                else if (stream != null) ShowCloud(!Streaming);
                else if (jobLive) BackToGame();
                else Front();
                break;
            case Shortcut.Stats: lib.Stats?.Flip(); break;
            // o navegador só mostra um controle à página depois do primeiro botão
            case Shortcut.Found: Post(new { ev = "pad", on = padOn = value == 1, charge = charge = -1 }); break;
            case Shortcut.Charge:
                Post(new { ev = "charge", charge = charge = value });
                if ((jobLive || Streaming) && value is 0 or 1) note.Say(value == 0 ? "A bateria do controle está acabando" : "A bateria do controle está baixa", over, true);
                break;
            case Shortcut.VolumeUp or Shortcut.VolumeDown or Shortcut.Mute: Pad.Volume(does); break;
            case Shortcut.Home:
                Front();
                if (stream != null) { CloseCloud(true); break; }
                Big(true); // quem chamou está com o controle na mão
                if (name == "") break;
                Post(new { ev = "ending" });
                try { await lib.EndGame(); }
                catch (InvalidOperationException e) { Post(new { ev = "error", text = e.Message }); }
                break;
        }
    }

    bool big;
    FormWindowState beforeBig;
    Rectangle boundsBig;

    /// Tela cheia para usar de longe com o controle: a mesma página, ampliada para caber como numa TV.
    void Big(bool on)
    {
        if (on == big) return;
        big = on;
        if (on)
        {
            beforeBig = WindowState;
            WindowState = FormWindowState.Normal;
            boundsBig = Bounds;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = Screen.FromControl(this).Bounds;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = boundsBig;
            WindowState = beforeBig;
        }
        web.ZoomFactor = on ? Math.Max(1, ClientSize.Height * 96.0 / DeviceDpi / 800) : 1;
        web.Focus();
        Post(new { ev = "big", on });
    }

    void Front()
    {
        if (WindowState == FormWindowState.Minimized) WindowState = before;
        Turn.Give(Handle);
        BringToFront();
        (Streaming ? stream! : web).Focus();
    }

    // ---- jogos em nuvem: outra página, por cima da do launcher ----
    WebView2? stream; // aberta, na tela ou escondida atrás do launcher
    Cloud? cloud;
    bool bigBefore;
    bool Streaming => stream is { Visible: true };

    /// É uma página da internet: não recebe as mensagens que mexem no driver e no disco, e o login fica num perfil só dela.
    async Task OpenCloud(Cloud c)
    {
        if (stream != null) { ShowCloud(true); return; }
        (cloud, bigBefore) = (c, big);
        var view = stream = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = BackColor };
        Controls.Add(view);
        ShowCloud(true);
        try
        {
            var env = web.CoreWebView2.Environment;
            var own = env.CreateCoreWebView2ControllerOptions();
            own.ProfileName = "nuvem";
            await view.EnsureCoreWebView2Async(env, own);
        }
        catch (Exception) when (stream != view) { return; } // fecharam antes de abrir
        catch (Exception e) { CloseCloud(); throw new InvalidOperationException($"Não deu para abrir o {c.Name}: {e.Message}"); }
        view.KeyDown += (_, e) => { if (e.KeyCode == Keys.F11) { e.Handled = true; ShowCloud(false); } };
        var core = view.CoreWebView2;
        core.Settings.IsStatusBarEnabled = false;
        var loaded = false; // depois da primeira página, um erro é do site, que mostra o dele
        core.NavigationCompleted += (_, e) =>
        {
            if (!(loaded |= e.IsSuccess) && e.WebErrorStatus is not (CoreWebView2WebErrorStatus.OperationCanceled or CoreWebView2WebErrorStatus.ConnectionAborted)) // interrompida para ir a outra página não é falha
            {
                BeginInvoke(() => { if (stream == view) CloseCloud(); }); // não dá para descartar a página de dentro do aviso dela
                Post(new { ev = "error", text = $"O {c.Name} não respondeu. Confira a internet e tente de novo." });
            }
            else if (view.Source.Host == "login.live.com") note.Say("Para entrar na conta, use o teclado e o mouse. É só na primeira vez.", Handle);
        };
        core.Navigate(c.Url);
        note.Say(lib.C.PadHold > 0 ? "Toque no botão Xbox para voltar ao launcher. Segure para fechar." : "Aperte F11 para voltar ao launcher", Handle);
    }

    void ShowCloud(bool on)
    {
        if (on) Big(true);
        stream!.Visible = on;
        web.Visible = !on; // escondida, a página do launcher deixa de ouvir o controle, e a do jogo também
        if (on) stream.BringToFront();
        (on ? stream : web).Focus();
        Post(new { ev = "cloud", id = cloud!.Id });
    }

    void CloseCloud(bool keepBig = false)
    {
        if (stream is not { } view) return;
        ShowCloud(false);
        (stream, cloud) = (null, null);
        Controls.Remove(view);
        view.Dispose();
        Big(keepBig || bigBefore);
        Post(new { ev = "cloud", id = "" });
    }

    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);

    protected override void WndProc(ref Message m)
    {
        const int DeviceChange = 0x219, Arrived = 0x8000, Removed = 0x8004, CalcSize = 0x83;
        // A barra de título é desenhada na página. Tirar só o topo mantém sombra, bordas e encaixe do Windows.
        if (m.Msg == CalcSize && m.WParam != 0)
        {
            var top = Marshal.ReadInt32(m.LParam, 4);
            base.WndProc(ref m);
            var hidden = IsZoomed(Handle) ? GetSystemMetricsForDpi(33, (uint)DeviceDpi) + GetSystemMetricsForDpi(92, (uint)DeviceDpi) : 0; // maximizada, a borda sai da tela
            Marshal.WriteInt32(m.LParam, 4, top + hidden);
            return;
        }
        if (m.Msg == PadMessage) { OnShortcut((Shortcut)(int)m.WParam, (int)m.LParam); return; }
        // O Windows avisa quando um disco entra ou sai: conectar o HD libera os jogos sem reabrir o launcher.
        if (m.Msg == DeviceChange && m.WParam is Arrived or Removed) BeginInvoke(() => Post(new { ev = "drives" }));
        base.WndProc(ref m);
    }

    async Task Start()
    {
        await web.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, Path.Combine(Library.Data, "webview"),
            new() { AllowSingleSignOnUsingOSPrimaryAccount = true })); // nos jogos em nuvem, entra com a conta Microsoft do Windows, se houver
        var core = web.CoreWebView2;
        core.SetVirtualHostNameToFolderMapping("launcher.example", Path.Combine(AppContext.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.DenyCors);
        core.SetVirtualHostNameToFolderMapping("art.example", Library.ArtDir, CoreWebView2HostResourceAccessKind.DenyCors);
        core.Settings.IsNonClientRegionSupportEnabled = true; // arrastar a janela pela barra desenhada
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        // A página fala com o driver e com o disco, então só o conteúdo local pode carregar.
        core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(Origin);
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.WebMessageReceived += async (_, e) =>
        {
            var m = JsonDocument.Parse(e.WebMessageAsJson).RootElement;
            await Task.Yield(); // diálogos não podem abrir de dentro do evento do WebView2
            var id = m.GetProperty("id").GetInt32();
            try { Post(new { id, data = await Dispatch(m.GetProperty("m").GetString()!, m.GetProperty("a")) }); }
            catch (OperationCanceledException) { Post(new { id, error = "Cancelado" }); }
            catch (Exception x) when (x is InvalidOperationException or IOException or UnauthorizedAccessException or DllNotFoundException) { Post(new { id, error = x.Message }); }
            catch (Exception x) { Post(new { id, error = "Erro do launcher: " + x.Message }); } // sem resposta, a página ficaria esperando para sempre
        };
        core.Navigate(Origin + "index.html");
    }

    void Post(object o) { if (!IsDisposed && web.CoreWebView2 is { } c) c.PostWebMessageAsJson(JsonSerializer.Serialize(o, Json)); }

    void Report(string step, string state, string text, double? pct = null)
    {
        if (pct is > 0 and < 1)
        {
            if (Environment.TickCount64 - lastProgress < 150) return;
            lastProgress = Environment.TickCount64;
        }
        var game = jobGame; // o aviso final só é entregue depois que a tarefa já saiu de jobGame
        if (IsHandleCreated) BeginInvoke(() => Post(new { ev = "step", game, step, state, text, pct }));
    }

    void Copying(long done, long total, double bps) =>
        Report("files", "run", $"{done / 1e9:0.0} de {total / 1e9:0.0} GB, {bps / 1e6:0} MB/s, faltam {TimeSpan.FromSeconds((total - done) / Math.Max(bps, 1)):h\\:mm\\:ss}", total == 0 ? 1 : (double)done / total);

    async Task<object?> Run(string kind, Game g, Func<CancellationToken, Task> work)
    {
        if (job != null) throw new InvalidOperationException("Espere a tarefa atual terminar.");
        using var cts = job = new();
        (jobKind, jobGame) = (kind, g.Id);
        try { await work(cts.Token); }
        finally { job = null; jobKind = jobGame = ""; jobLive = false; }
        return await State();
    }

    async Task<object?> Dispatch(string method, JsonElement a)
    {
        string Str(string k) => a.GetProperty(k).GetString()!;
        Game G() => lib.Find(Str("game"));
        string? Folder(string title) => a.TryGetProperty("path", out var chosen) ? chosen.GetString() : PickFolder(title); // pelo controle, a própria tela já perguntou
        void Idle() { if (job != null) throw new InvalidOperationException("Espere a tarefa atual terminar."); }

        // Com um jogo aberto não adianta: ao fechar, ele grava os ajustes dele por cima. Nesse caso volta na próxima vez que abrir.
        async Task Settle() { if (job == null) await Task.Run(lib.SettleQuality); }

        switch (method)
        {
            case "state": break;
            case "add":
                if (Folder("Escolha a pasta onde ficam seus jogos") is { } folder && await lib.Add(folder) == 0)
                    throw new InvalidOperationException("Não achei jogos novos nessa pasta.");
                break;
            case "scan":
                if (job != null) return null;
                var news = await lib.Refresh();
                return new { news.Added, news.Arriving, news.Away, lib.C.Shelves, State = news.Added.Count > 0 ? await State() : null };
            case "folders": { var (path, up, places) = await Drives.Look(Str("path"), a.GetProperty("exe").GetBoolean()); return new { path, up, places }; }
            case "stores": return (await Task.Run(lib.InStores)).Select(f => new { f.From, f.Name });
            case "addStores":
                if (await lib.AddStores() == 0) throw new InvalidOperationException("Não achei o executável desses jogos. Adicione pela pasta.");
                break;
            case "relocate":
                Idle();
                if (Folder("Escolha a pasta deste jogo") is { } to) await lib.Relocate(G(), to);
                break;
            case "exe":
                Idle();
                if (a.TryGetProperty("path", out var file)) { lib.SetExe(G(), file.GetString()!); break; }
                using (var d = new OpenFileDialog { Filter = "Executável|*.exe", InitialDirectory = Path.GetDirectoryName(lib.ExePath(G())) })
                    if (d.ShowDialog(this) == DialogResult.OK) lib.SetExe(G(), d.FileName);
                break;
            case "favorite": G().Favorite = !G().Favorite; lib.Save(); break;
            case "direct":
                Idle();
                { var g = G(); if (await Task.Run(() => Library.Direct(lib.RootOf(g), lib.ExePath(g))) is { } straight) lib.SetExe(g, straight); }
                break;
            case "rename": if (Str("name").Trim() is { Length: > 0 } n && n != G().Name) { G().Name = n; lib.Art.Forget(G().Id); lib.Save(); } break;
            case "args": G().Args = Str("args").Trim(); lib.Save(); break;
            case "batteryProfile": lib.C.BatteryProfile = Str("profile"); lib.Save(); break;
            case "remove": Idle(); lib.Remove(G()); break;
            case "analyze": { var g = G(); return await Task.Run(() => lib.Analyze(g)) is var f ? new { f.Engine, f.At?.File, Cuts = f.Cuts.Keys, f.Why, lib.Pc.Vram } : null; }
            case "cuts":
                lib.SetCuts(G(), a.GetProperty("cuts").Deserialize<string[]>()!);
                await Settle();
                break;
            case "useProfile": G().ProfileId = Str("profile"); lib.Save(); await Settle(); break;
            case "saveProfile":
                var p = a.GetProperty("profile").Deserialize<Profile>(Json)!;
                var at = lib.C.Profiles.FindIndex(x => x.Id == p.Id);
                if (at < 0) lib.C.Profiles.Add(p); else lib.C.Profiles[at] = p;
                lib.Save();
                await Settle();
                break;
            case "deleteProfile":
                if (lib.C.Profiles.Count == 1) throw new InvalidOperationException("Mantenha pelo menos um perfil.");
                lib.C.Profiles.RemoveAll(x => x.Id == Str("profile"));
                if (lib.C.BatteryProfile == Str("profile")) lib.C.BatteryProfile = "";
                lib.Save();
                await Settle();
                break;
            case "cache": Library.SetCacheUnlimited(a.GetProperty("on").GetBoolean()); break;
            case "matches": return lib.History.Of(Str("game"));
            case "icon": return await Task.Run(() => lib.IconOf(G()));
            case "poster": return await lib.Art.Poster(a.GetProperty("app").GetInt32());
            case "art": return await lib.Art.Get(G(), Str("kind"));
            case "toSsd": return await Run("copy", G(), ct => lib.CopyToSsd(G(), a.TryGetProperty("part", out var part) ? int.Parse(part.GetString()!) : 0, Copying, ct));
            case "dropSsd": return await Run("copy", G(), ct => lib.DropSsd(G(), Copying, ct));
            case "cloud":
                if (jobKind == "play") throw new InvalidOperationException("Feche o jogo antes de abrir os jogos em nuvem.");
                await OpenCloud(Cloud.All.First(c => c.Id == Str("cloud")));
                break;
            case "cloudOff": CloseCloud(); break;
            case "play":
                CloseCloud();
                return await Run("play", G(), async _ =>
                {
                    try
                    {
                        await lib.Play(G(), (step, state, text, pct) =>
                        {
                            Report(step, state, text, pct);
                            if (state == "live") { jobLive = true; BeginInvoke(() => Playing(true)); }
                        });
                        Playing(false);
                    }
                    finally { if (lib.C.Shut.Count > 0) Ultra.Hold(true); }
                    KeepSaves(G());
                });
            case "keepSaves":
                Idle();
                var kept = await Task.Run(() => Saves.Of(G(), lib.RootOf(G())).Keep());
                await Second(G());
                if (!kept) throw new InvalidOperationException(Saves.Copies(G()).Length > 0 ? "Nada mudou desde a última cópia." : "Não achei saves deste jogo.");
                break;
            case "savesTo":
                Idle();
                if (Folder("Escolha a pasta da segunda cópia dos saves") is not { } second) break;
                lib.C.SavesTo = second;
                lib.Save();
                foreach (var g in lib.C.Games.ToList()) await Second(g);
                break;
            case "savesToOff": lib.C.SavesTo = ""; lib.Save(); break;
            case "restoreSaves": Idle(); await Task.Run(() => Saves.Of(G(), lib.RootOf(G())).Restore(Str("copy"))); break;
            case "crowd": { var (free, apps) = await Task.Run(Ultra.Crowd); return new { free, apps }; }
            case "closeApp":
                if (await Task.Run(Ultra.Crowd) is var crowd && crowd.Apps.Any(x => x.Id == Str("app"))) await Ultra.CloseApp(Str("app"));
                return null;
            case "programs":
                var programs = (await Task.Run(Ultra.Programs)).Where(x => !lib.C.Games.Any(g => x.Path.StartsWith(g.Root + '\\', StringComparison.OrdinalIgnoreCase) || x.Path.StartsWith(lib.SsdDir(g) + '\\', StringComparison.OrdinalIgnoreCase))).ToArray();
                return programs.Select(x => new { x.Id, x.Name, x.Bytes, On = lib.C.Shut.ContainsKey(x.Id) })
                    .Concat(lib.C.Shut.Where(x => programs.All(o => o.Id != x.Key)).Select(x => new { Id = x.Key, Name = x.Value, Bytes = 0L, On = true }));
            case "shut":
                if (!lib.C.Shut.Remove(Str("app"))) lib.C.Shut[Str("app")] = Str("name");
                lib.Save();
                return null;
            case "vet": { var g = G(); if (job == null) lib.Vet(g, pct => { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => Post(new { ev = "vet", game = g.Id, pct })); }); return null; }
            case "cancel": job?.Cancel(); return null;
            case "end":
                await lib.EndGame();
                while (jobKind == "play") await Task.Delay(50); // só libera o próximo jogo depois de desfazer o modo ultra
                break;
            case "back": BackToGame(); return null;
            case "padHold":
                Pad.HoldMs = lib.C.PadHold = Math.Clamp(a.GetProperty("ms").GetInt32(), 0, 5000);
                lib.Save();
                if (Pad.AgentOn) Pad.SetAgent(true);
                break;
            case "bigStart": lib.C.BigStart = a.GetProperty("on").GetBoolean(); lib.Save(); break;
            case "rumble": _ = Task.Run(Pad.Buzz); break;
            case "near":
                near?.Cancel();
                var search = near = new();
                try { await Task.Run(() => Nearby.Look(f => { if (IsHandleCreated && !search.IsCancellationRequested) BeginInvoke(() => Post(new { ev = "near", id = f.Id, name = f.Name })); }, search.Token)); }
                catch (COMException) { throw new InvalidOperationException("O Bluetooth do Windows não respondeu. Veja se ele está ligado e tente de novo."); }
                return null;
            case "nearOff": near?.Cancel(); return null;
            case "phonePair": phone.Pair(); break;
            case "phoneStop": phone.Cancel(); break;
            case "phoneForget": phone.Forget(Str("phone")); break;
            case "join":
                near?.Cancel(); // procurar e conectar ao mesmo tempo atrapalha o rádio
                try { return await Task.Run(() => Nearby.Join(Str("device"))); }
                catch (COMException) { throw new InvalidOperationException(Nearby.Say(-1)); }
            case "padAlways": Pad.SetAgent(a.GetProperty("on").GetBoolean()); break;
            case "overlay":
                var shown = lib.ProfileOf(G());
                if (Settings.Get(shown, "ov") == "off") throw new InvalidOperationException("Escolha um formato para ver o exemplo.");
                using (var example = new Overlay(Settings.Get(shown, "ov"), Settings.Get(shown, "ovpos"), () => lib.Admin.Last, () => Handle))
                {
                    example.Show();
                    await Task.Delay(6000);
                }
                return null;
            case "speed": Idle(); await lib.Measure(G()); break;
            case "faults": { var (count, last) = await Task.Run(Drives.Faults); return new { count, last }; }
            case "failing": return lib.C.Games.Any(x => !Library.OnSystemDrive(x.Root)) && await Task.Run(Drives.Failing);
            case "newer": return await update.Find() is { } version ? new { version, auto = Helper.Installed } : null;
            case "upgrade":
                Idle();
                using (var cts = job = new())
                {
                    jobKind = "update";
                    try { await update.Install(pct => { if (pct < 1 && Environment.TickCount64 - lastProgress < 150) return; lastProgress = Environment.TickCount64; Post(new { ev = "update", pct }); }, cts.Token); }
                    finally { job = null; jobKind = ""; }
                }
                return null;
            case "window":
                if (Str("what") == "quit") Close();
                else if (Str("what") == "big" || big && Str("what") == "max") Big(!big);
                else WindowState = Str("what") == "min" ? FormWindowState.Minimized : WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
                return null;
            case "open":
                Process.Start(new ProcessStartInfo(Str("what") switch
                {
                    "nvidia" => NvidiaApp,
                    "update" => "ms-settings:windowsupdate-optionalupdates",
                    "release" => Updater.Page,
                    "gamebar" => "ms-settings:gaming-gamebar",
                    "saves" => Directory.CreateDirectory(Path.Combine(Library.Data, "saves")).FullName,
                    "xbox" => "ms-windows-store://pdp/?ProductId=9NBLGGH30XJ3", // Acessórios do Xbox
                    var x => throw new InvalidOperationException("Atalho desconhecido: " + x),
                }) { UseShellExecute = true })?.Dispose();
                return null;
            default: throw new InvalidOperationException("Comando desconhecido: " + method);
        }
        return await State();
    }

    async Task Second(Game g)
    {
        try { await Task.Run(() => Saves.Mirror(g, lib.C.SavesTo)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { throw new InvalidOperationException("A segunda cópia dos saves não foi feita. " + e.Message); }
    }

    /// Ao fechar o jogo, copia os saves sem fazer ninguém esperar.
    async void KeepSaves(Game g)
    {
        void Warn(string text) => Post(new { ev = "step", game = g.Id, step = "saves", state = "warn", text });
        try { if (await Task.Run(() => Saves.Of(g, lib.RootOf(g)).Keep())) Post(new { ev = "drives" }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Warn("Os saves não foram copiados. " + e.Message); return; }
        try { await Second(g); }
        catch (InvalidOperationException e) { Warn(e.Message); }
    }

    static readonly string NvidiaApp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"NVIDIA Corporation\NVIDIA App\CEF\NVIDIA App.exe");

    /// Durante o jogo o launcher some da frente e devolve memória ao sistema.
    void Playing(bool on)
    {
        if (on && WindowState != FormWindowState.Minimized) before = WindowState;
        WindowState = on ? FormWindowState.Minimized : before;
        if (!on) { Activate(); web.Focus(); }
    }

    /// Com o jogo aberto e o launcher minimizado, a tela dele dorme e devolve a memória. Voltar à janela, por onde for, acorda.
    protected override async void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (web.CoreWebView2 is not { } core || Streaming) return;
        var rest = jobLive && WindowState == FormWindowState.Minimized;
        if (rest != web.Visible) return;
        web.Visible = !rest;
        core.MemoryUsageTargetLevel = rest ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
        if (!rest) { web.Focus(); return; }
        try { if (await core.TrySuspendAsync()) Ultra.Trim(core.Environment.GetProcessInfos().Select(p => p.ProcessId).Append(Environment.ProcessId)); }
        catch (Exception x) when (x is InvalidOperationException or System.Runtime.InteropServices.COMException) { } // a janela voltou antes de dormir
    }

    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);

    void BackToGame()
    {
        if (IsIconic(lib.GameWindow)) ShowWindow(lib.GameWindow, 9);
        Playing(true);
        if (lib.GameWindow != 0) Turn.Give(lib.GameWindow); // depois de minimizar, senão o Windows devolve a vez ao launcher
        leftAt = Environment.TickCount64;
    }

    string? PickFolder(string title)
    {
        using var d = new FolderBrowserDialog { Description = title, UseDescriptionForTitle = true };
        return d.ShowDialog(this) == DialogResult.OK ? d.SelectedPath : null;
    }

    bool shown; // a tela já recebeu a lista de jogos
    async Task<object> State()
    {
        var games = Library.Sorted(lib.C.Games).Select(g => (g, exe: lib.Proof(g))).ToList();
        var quiet = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // discos que não respondem
        await Task.WhenAll(games.SelectMany(x => new[] { x.exe, Path.Combine(x.g.Root, x.g.Exe) }).DistinctBy(Path.GetPathRoot).ToList().Select(async f => { if (!await Drives.Answers(f, shown ? Drives.Patience : Drives.Opening)) quiet.Add(Path.GetPathRoot(f)!); }));
        shown = true;
        bool Stuck(string path) => quiet.Contains(Path.GetPathRoot(path)!);
        if (jobKind == "" && await lib.FindMoved(x => !Stuck(x)) is { } letter)
        {
            Post(new { ev = "moved", text = $"O disco dos jogos agora é {letter}. O launcher já abre de lá." });
            return await State();
        }
        // Um HD parado pode levar segundos para responder, então nada disso roda na janela.
        var (seen, cache, unlimited, xbox, free) = await Task.Run(() => (
            games.Select(x => (Found: !Stuck(x.exe) && File.Exists(x.exe), Direct: !Stuck(x.exe) && Library.Direct(lib.RootOf(x.g), lib.ExePath(x.g)) != null, Drive: Stuck(x.g.Root) ? $"{x.g.Root[..2]} sem resposta" : Drive(x.g.Root))).ToList(),
            Library.ShaderCache(), lib.GpuName != "" && Library.CacheUnlimited(), Library.XboxDriver(),
            new DriveInfo(Path.GetPathRoot(lib.C.SsdRoot)!).AvailableFreeSpace));
        return new
        {
            gpu = new { name = lib.GpuName, gen = lib.GpuGen, driver = lib.DriverVersion },
            settings = Settings.All, clouds = Cloud.All, cloud = cloud?.Id ?? "", cuts = Analysis.All, profiles = lib.C.Profiles, cache = new { bytes = cache, unlimited }, xbox, ssdFree = free,
            nvidiaApp = File.Exists(NvidiaApp), big, lib.C.BigStart, lib.C.SavesTo, battery = new { has = !SystemInformation.PowerStatus.BatteryChargeStatus.HasFlag(BatteryChargeStatus.NoSystemBattery), profile = lib.C.BatteryProfile }, phone = phone.View(), pad = new { on = padOn, charge, hold = lib.C.PadHold, always = Pad.AgentOn }, job = new { kind = jobKind, game = jobGame, live = jobLive },
            games = games.Zip(seen, (x, s) => new { x.g.Id, x.g.Name, x.g.Root, x.g.Exe, x.g.ProfileId, x.g.Size, x.g.Ssd, x.g.SsdPart, x.g.LastDriver, x.g.Tune, x.g.Cuts, x.g.Played, x.g.Favorite, x.g.Args, x.g.Store, Speed = lib.C.Speeds.GetValueOrDefault(x.g.Volume), Fresh = !x.g.Seen && x.g.LastDriver == "", Tuned = Library.Tuned(x.g), Tunable = Tuner.For(x.exe) != null, Last = lib.History.Of(x.g.Id).FirstOrDefault(), s.Found, s.Direct, s.Drive, Saves = Saves.Copies(x.g), Stuck = Stuck(x.exe), System = Library.OnSystemDrive(x.g.Root) }),
        };
    }

    static string Drive(string root)
    {
        if (root.StartsWith(@"\\")) return "Rede"; // pasta compartilhada não tem letra
        var d = new DriveInfo(Path.GetPathRoot(root)!);
        return d.IsReady ? d.VolumeLabel == "" ? $"Disco {d.Name[..2]}" : $"{d.VolumeLabel} ({d.Name[..2]})" : $"{d.Name[..2]} desconectado";
    }
}
