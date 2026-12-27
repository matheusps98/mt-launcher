using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

/// O MT OS, o MT Launcher como interface do sistema: serve a mesma página do Windows a um Chromium em tela cheia, dentro do gamescope.
static class Program
{
    static async Task<int> Main(string[] args)
    {
        if (args.Contains("--selftest")) return SelfTest.Run();
        return await new Host().Run();
    }
}

class Host
{
    const int Port = 47613; // fixa: a página guarda nela o último jogo escolhido
    static readonly string Site = $"http://127.0.0.1:{Port}";
    static readonly string Ui = Path.Combine(AppContext.BaseDirectory, "ui");
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    readonly string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    readonly Games lib = new();
    readonly Screen screen;
    readonly Stream stream;
    readonly Phone phone;
    string? late; // aviso que chegou com a página fechada
    bool fresh = true; // a abertura animada é só ao ligar, e não a cada jogo fechado
    readonly SemaphoreSlim sending = new(1, 1);
    WebSocket? page;
    CancellationTokenSource? near;
    string jobKind = "", jobGame = "";
    bool jobLive;

    public Host()
    {
        screen = new($"{Site}/?{token}");
        stream = new(() => { screen.Show(); Post(new { ev = "cloud", id = "" }); });
        Hands.Home = Tap;
        phone = new(lib.C.Phones, lib.C.PcId, links => lib.Change(() => lib.C.Phones = links), () => Post(new { ev = "phone", phone = phone!.View() }));
    }

    public async Task<int> Run()
    {
        using var http = new HttpListener();
        http.Prefixes.Add(Site + "/");
        http.Start();
        _ = Task.Run(async () => { while (true) { var c = await http.GetContextAsync(); _ = Task.Run(() => Serve(c)); } });
        new Thread(() => Pad.Listen(() => lib.C.PadHold == 0 && stream.Id != "" ? 3000 : lib.C.PadHold, on => Post(new { ev = "pad", on, charge = -1 }), Tap, Hold)) { IsBackground = true }.Start();
        _ = Task.Run(() => Disks.Watch(() => Post(new { ev = "drives" })));
        screen.Show();
        return await screen.Broken; // a tela não abre: a sessão tenta de novo e, se insistir, vai para a área de trabalho
    }

    async Task Serve(HttpListenerContext c)
    {
        try
        {
            // Outro site aberto num navegador não pode falar com o launcher: endereço, origem e senha da vez precisam bater.
            if (c.Request.Headers["Host"] != $"127.0.0.1:{Port}") { c.Response.StatusCode = 403; c.Response.Close(); return; }
            var path = c.Request.Url!.AbsolutePath;
            if (path == "/ws")
            {
                if (!c.Request.IsWebSocketRequest || c.Request.Headers["Origin"] != Site || c.Request.Url.Query != "?" + token) { c.Response.StatusCode = 403; c.Response.Close(); return; }
                await Talk((await c.AcceptWebSocketAsync(null)).WebSocket);
                return;
            }
            var (root, name) = path.StartsWith("/art/") ? (Games.ArtDir, path[5..]) : (Ui, path == "/" ? "index.html" : path[1..]);
            var file = Path.Combine(root, Path.GetFileName(name)); // as duas pastas são rasas: só o nome vale
            if (!File.Exists(file)) { c.Response.StatusCode = 404; c.Response.Close(); return; }
            c.Response.ContentType = Path.GetExtension(file) switch { ".html" => "text/html; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".css" => "text/css; charset=utf-8", ".svg" => "image/svg+xml", ".png" => "image/png", _ => "image/jpeg" };
            c.Response.Headers["Cache-Control"] = root == Ui ? "no-cache" : "max-age=31536000";
            var bytes = await File.ReadAllBytesAsync(file);
            c.Response.ContentLength64 = bytes.Length;
            await c.Response.OutputStream.WriteAsync(bytes);
            c.Response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or IOException or WebSocketException or ObjectDisposedException) { } // a página fechou no meio
    }

    async Task Talk(WebSocket ws)
    {
        page = ws;
        if (Interlocked.Exchange(ref late, null) is { } text) Post(new { ev = "error", text });
        var part = new byte[16384];
        while (ws.State == WebSocketState.Open)
        {
            using var all = new MemoryStream();
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(part, default);
                if (r.MessageType == WebSocketMessageType.Close) return;
                all.Write(part, 0, r.Count);
            } while (!r.EndOfMessage);
            var m = JsonDocument.Parse(all.ToArray()).RootElement;
            _ = Task.Run(async () =>
            {
                var id = m.GetProperty("id").GetInt32();
                try { Post(new { id, data = await Dispatch(m.GetProperty("m").GetString()!, m.GetProperty("a")) }, ws); }
                catch (Exception x) when (x is InvalidOperationException or IOException or UnauthorizedAccessException) { Post(new { id, error = x.Message }, ws); }
                catch (Exception x) { Post(new { id, error = "Erro do MT OS: " + x.Message }, ws); } // sem resposta, a página ficaria esperando para sempre
            });
        }
    }

    async void Post(object o, WebSocket? to = null)
    {
        if ((to ?? page) is not { State: WebSocketState.Open } ws) return;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(o, Json);
        await sending.WaitAsync();
        try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, default); }
        catch (Exception e) when (e is WebSocketException or ObjectDisposedException or InvalidOperationException or IOException) { }
        finally { sending.Release(); }
    }

    // ---- botão Xbox ----

    void Tap()
    {
        if (!jobLive && stream.Id == "") return;
        if (screen.Open) screen.Hide(); else screen.Show();
    }

    async void Hold()
    {
        if (stream.Id != "") { stream.Close(); return; }
        if (jobKind != "play") return;
        screen.Show();
        await lib.End();
    }

    void Warn(string text)
    {
        if (page is { State: WebSocketState.Open }) Post(new { ev = "error", text }); else late = text;
    }

    /// Ao fechar o jogo, copia os saves sem fazer ninguém esperar.
    async Task KeepSaves(Game g)
    {
        try { if (await Task.Run(() => Saves.Of(g, g.Root).Keep())) Post(new { ev = "over" }); await Second(g); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Warn($"Saves de {g.Name}: {e.Message}"); }
    }

    async Task Second(Game g)
    {
        try { await Task.Run(() => Saves.Mirror(g, lib.C.SavesTo)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { throw new InvalidOperationException("A segunda cópia dos saves não foi feita. " + e.Message); }
    }

    // ---- pedidos da página ----

    async Task<object?> Dispatch(string method, JsonElement a)
    {
        string Str(string k) => a.GetProperty(k).GetString()!;
        Game G() => lib.Find(Str("game"));
        void Idle() { if (jobKind != "") throw new InvalidOperationException("Feche o jogo primeiro."); }

        switch (method)
        {
            case "state": break;
            case "add": if (lib.Add(Str("path")).Count == 0) throw new InvalidOperationException("Não achei jogos novos nessa pasta."); break;
            case "scan":
                if (jobKind != "") return null;
                await Disks.Mount();
                var (added, away) = await Task.Run(lib.Refresh);
                return new { Added = added, Arriving = Array.Empty<string>(), Away = away, lib.C.Shelves, State = added.Count > 0 ? await State() : null };
            case "folders": { var (path, up, places) = await Disks.Look(Str("path"), a.GetProperty("exe").GetBoolean()); return new { path, up, places }; }
            case "relocate": Idle(); lib.Relocate(G(), Str("path")); break;
            case "exe": Idle(); lib.SetExe(G(), Str("path")); break;
            case "favorite": lib.Change(() => G().Favorite ^= true); break;
            case "args": lib.Change(() => G().Args = Str("args").Trim()); break;
            case "rename": if (Str("name").Trim() is { Length: > 0 } n && n != G().Name) { lib.Art.Forget(G().Id); lib.Change(() => G().Name = n); } break;
            case "remove": Idle(); lib.Remove(G()); break;
            case "useProfile": break; // no sistema há um perfil só
            case "saveProfile":
                var values = a.GetProperty("profile").GetProperty("values").Deserialize<Dictionary<string, string>>()!;
                lib.Change(() => lib.C.Values = values);
                Games.Overlay(lib.Value("ov"));
                break;
            case "padHold": lib.Change(() => lib.C.PadHold = Math.Clamp(a.GetProperty("ms").GetInt32(), 0, 5000)); break;
            case "poster": return Here(await lib.Art.Poster(a.GetProperty("app").GetInt32()));
            case "art": return Here(await lib.Art.Get(G(), Str("kind")));
            case "play": await Play(G()); break;
            case "end": await lib.End(); while (jobKind != "") await Task.Delay(50); break;
            case "back": screen.Hide(); return null;
            case "cloud": Idle(); await stream.Open(Cloud.All.First(c => c.Id == Str("cloud"))); screen.Hide(); break;
            case "cloudOff": stream.Close(); break;

            case "keepSaves":
                Idle();
                var kept = await Task.Run(() => Saves.Of(G(), G().Root).Keep());
                await Second(G());
                if (!kept) throw new InvalidOperationException(Saves.Copies(G()).Length > 0 ? "Nada mudou desde a última cópia." : "Não achei saves deste jogo.");
                break;
            case "restoreSaves": Idle(); await Task.Run(() => Saves.Of(G(), G().Root).Restore(Str("copy"))); break;
            case "savesTo":
                Idle();
                if (!Directory.Exists(Str("path"))) throw new InvalidOperationException("Não achei essa pasta.");
                lib.Change(() => lib.C.SavesTo = Str("path"));
                foreach (var g in lib.Sorted()) await Second(g);
                break;
            case "savesToOff": lib.Change(() => lib.C.SavesTo = ""); break;

            case "phonePair": phone.Pair(); break;
            case "phoneStop": phone.Cancel(); break;
            case "phoneForget": phone.Forget(Str("phone")); break;
            case "health": return await Health.Read();

            case "wifi": return await Wifi.List();
            case "wifiJoin": await Wifi.Join(Str("ssid"), a.TryGetProperty("pass", out var pass) ? pass.GetString() : null); break;
            case "wifiOpen": await Wifi.Open(Str("ssid")); break;
            case "wifiForget": await Wifi.Forget(Str("ssid")); break;
            case "wifiOn": await Wifi.Power(a.GetProperty("on").GetBoolean()); break;
            case "near":
                near?.Cancel();
                var search = near = new();
                await Bluetooth.Look(d => { if (!search.IsCancellationRequested) Post(new { ev = "near", id = d.Id, name = d.Name }); }, search.Token);
                return null;
            case "nearOff": near?.Cancel(); return null;
            case "join": near?.Cancel(); return await Bluetooth.Join(Str("device"));
            case "btForget": await Bluetooth.Forget(Str("device")); break;
            case "volume": await Sound.Volume(a.GetProperty("to").GetInt32()); break;
            case "mute": await Sound.Mute(); break;
            case "sink": await Sound.Use(Str("sink")); break;
            case "power": await Power.Do(Str("what")); return null;

            // só fazem sentido no Windows: a página pergunta ao abrir e recebe "nada"
            case "crowd" or "newer" or "vet" or "icon" or "window" or "rumble": return null;
            case "failing": return false;
            case "stores": return Array.Empty<object>();
            default: throw new InvalidOperationException("Isso ainda não existe no sistema: " + method);
        }
        return await State();
    }

    static string? Here(string? art) => art?.Replace("https://art.example/", "/art/"); // a mesma pasta, servida por aqui

    readonly Lock starting = new();
    async Task Play(Game g)
    {
        lock (starting)
        {
            if (jobKind != "") throw new InvalidOperationException("Já há um jogo aberto.");
            stream.Close(); // a página já perguntou
            (jobKind, jobGame, jobLive) = ("play", g.Id, false);
        }
        void Report(string step, string state, string text) => Post(new { ev = "step", game = g.Id, step, state, text });
        try
        {
            await lib.Play(g, text => Report("system", "run", text), () =>
            {
                Report("system", "ok", "Pronto");
                jobLive = true;
                Report("start", "live", "Aberto");
                screen.Hide(); // a tela do launcher fecha de verdade: a memória dela fica para o jogo
            });
        }
        finally
        {
            (jobKind, jobGame, jobLive) = ("", "", false);
            screen.Show();
            Post(new { ev = "over" });
        }
        _ = KeepSaves(g);
    }

    async Task<object> State()
    {
        var games = lib.Sorted();
        var seen = Task.WhenAll(games.Select(lib.Seen));
        var (wifi, bt, sound) = (Wifi.State(), Bluetooth.State(), Sound.State());
        await Task.WhenAll(seen, wifi, bt, sound);
        return new
        {
            os = new { fresh = Interlocked.Exchange(ref fresh, false), wifi = wifi.Result, bt = bt.Result, sound = sound.Result },
            gpu = new { name = "", gen = 0, driver = "" }, settings = Games.Settings, profiles = new[] { new { id = "padrao", name = "Padrão", values = lib.C.Values } },
            clouds = Cloud.All, cloud = stream.Id, savesTo = lib.C.SavesTo, cuts = Array.Empty<object>(), cache = new { bytes = 0, unlimited = false }, big = true, battery = new { has = false, profile = "" }, phone = phone.View(),
            pad = new { on = Pad.On, charge = -1, hold = lib.C.PadHold }, job = new { kind = jobKind, game = jobGame, live = jobLive },
            games = games.Zip(seen.Result, (g, s) => new { g.Id, g.Name, g.Root, g.Exe, g.Args, g.Favorite, g.Size, g.Played, ProfileId = "padrao", Cuts = Array.Empty<string>(), Saves = Saves.Copies(g), Ssd = "", Store = "", Found = s == true, Stuck = s == null, Drive = Disks.Name(g.Root) }),
        };
    }
}

/// O serviço de jogos em nuvem, numa janela só dele: o login fica guardado à parte da tela do launcher.
class Stream(Action closed)
{
    readonly Lock door = new();
    Process? browser;
    public string Id { get; private set; } = "";

    /// Volta quando a janela já deve estar na tela. Se já estava aberta, basta o launcher sair da frente.
    public async Task Open(Cloud c)
    {
        Process p;
        lock (door)
        {
            if (Id == c.Id) return;
            try { p = Process.Start(Screen.Chromium(c.Url, "nuvem"))!; }
            catch (System.ComponentModel.Win32Exception e) { throw new InvalidOperationException("O navegador não abriu. " + e.Message); }
            (browser, Id) = (p, c.Id);
        }
        _ = Task.Run(async () =>
        {
            await p.WaitForExitAsync();
            lock (door) (browser, Id) = (null, "");
            closed();
        });
        await Task.Delay(3000);
        if (p.HasExited) throw new InvalidOperationException($"O {c.Name} fechou ao abrir.");
    }

    public void Close() { lock (door) if (browser is { HasExited: false } p) Screen.Quit(p); }
}

/// A janela do launcher. Fechada enquanto o jogo roda; o gamescope mostra sempre a janela mais nova, então reabrir a traz para a frente.
class Screen(string url)
{
    readonly Lock door = new();
    readonly TaskCompletionSource<int> broken = new();
    Process? browser;
    int falls;
    public Task<int> Broken => broken.Task;
    public bool Open { get { lock (door) return browser != null; } }

    public void Show()
    {
        lock (door)
        {
            if (browser != null) return;
            var info = Chromium(url, "tela", "--force-device-scale-factor=" + Scale().ToString("0.##"), "--disk-cache-size=33554432", "--renderer-process-limit=1", "--disable-background-networking");
            var at = Environment.TickCount64;
            Process p;
            try { p = Process.Start(info)!; }
            catch (System.ComponentModel.Win32Exception e) { Console.Error.WriteLine(e.Message); broken.TrySetResult(1); return; }
            browser = p;
            p.EnableRaisingEvents = true;
            p.Exited += (_, _) =>
            {
                lock (door)
                {
                    if (browser != p) return; // fechada de propósito
                    browser = null;
                    falls = Environment.TickCount64 - at < 20_000 ? falls + 1 : 0;
                }
                if (falls >= 5) broken.TrySetResult(1); else Show(); // caiu sozinha: sem ela não há como usar o PC
            };
            if (p.HasExited && browser == p) { browser = null; broken.TrySetResult(1); }
        }
    }

    public void Hide()
    {
        lock (door)
        {
            if (browser is not { } p) return;
            browser = null;
            Quit(p);
        }
    }

    public static ProcessStartInfo Chromium(string url, string folder, params string[] more) => new(Environment.GetEnvironmentVariable("MT_BROWSER") ?? "chromium-browser",
    [
        "--app=" + url, "--kiosk", "--user-data-dir=" + Path.Combine(Games.Data, folder), "--ozone-platform=x11", "--no-first-run", "--no-default-browser-check", "--password-store=basic",
        "--disable-extensions", "--disable-sync", "--disable-component-update", "--disable-session-crashed-bubble", "--disable-features=Translate,MediaRouter", .. more,
    ]);

    /// SIGTERM, e não SIGKILL: antes de sair, o Chromium grava no disco o último jogo escolhido e o login da nuvem.
    public static void Quit(Process p) => Process.Start("kill", ["-TERM", p.Id.ToString()])?.Dispose();

    /// A página foi desenhada para 800 pontos de altura: numa TV ou monitor maior, cresce junto.
    static double Scale()
    {
        try
        {
            foreach (var dir in Directory.GetDirectories("/sys/class/drm", "card*-*"))
                if (File.ReadAllText(Path.Combine(dir, "status")).Trim() == "connected" && File.ReadLines(Path.Combine(dir, "modes")).FirstOrDefault()?.Split('x') is [_, var tall] && int.TryParse(tall.TrimEnd('i', 'p'), out var h))
                    return Math.Max(1, h / 800.0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return 1;
    }
}
