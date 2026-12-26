using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

/// O que o controle pede ao launcher com qualquer programa na frente. Hold leva o quanto já segurou, de 0 a 100, e Charge, a carga da bateria.
enum Shortcut { None, Show, Home, Hold, Menu, Stats, VolumeUp, VolumeDown, Mute, Found, Charge }

/// Transforma o estado dos botões em atalhos: Xbox tocado, segurado ou junto com outro botão.
class GuideWatch
{
    const int Guide = 0x400, Tap = 700; // ms: os toques medidos num controle de verdade foram até 610
    static readonly (int Button, Shortcut Does)[] Combos = [(0x10, Shortcut.Menu), (0x8000, Shortcut.Stats), (0x4000, Shortcut.Mute), (1, Shortcut.VolumeUp), (2, Shortcut.VolumeDown)];
    long since, repeat, earlyAt;
    int before, shown, early;
    bool used; // depois de um atalho, o mesmo aperto não conta como segurar

    public (Shortcut Does, int Value) Step(int buttons, long now, int holdMs)
    {
        var fresh = buttons & ~before;
        before = buttons;
        if ((buttons & Guide) == 0)
        {
            var tap = since != 0 && !used && holdMs != 0 && now - since < Tap;
            since = 0;
            if (fresh != 0) (early, earlyAt) = (fresh, now);
            if (!tap) return Ring(0);
            shown = 0;
            return (Shortcut.Menu, 0); // o mesmo que Xbox + Menu: vai ao launcher ou volta ao jogo
        }
        if (since == 0)
        {
            (since, used) = (now, (buttons & ~Guide) != 0); // só vale se o Xbox veio primeiro
            if (now - earlyAt <= 250) fresh |= early & buttons; // ou junto: o outro dedo pode chegar um instante antes
        }
        foreach (var (button, does) in Combos)
        {
            var held = (buttons & button) != 0 && does is Shortcut.VolumeUp or Shortcut.VolumeDown && now >= repeat;
            if ((fresh & button) == 0 && !held) continue;
            (used, repeat, shown) = (true, now + 180, 0);
            return (does, 0);
        }
        if (used || holdMs == 0) return default;
        var pct = (int)((now - since) * 100 / holdMs);
        if (pct < 100) return pct < 15 ? default : Ring(pct); // um toque rápido não mostra nada
        (used, shown) = (true, 0);
        return (Shortcut.Home, 0);
    }

    (Shortcut, int) Ring(int pct) => pct == shown ? default : (Shortcut.Hold, shown = pct);
}

/// Decide quando vale contar a carga. Ao ligar, um controle pode dizer "vazia" por um instante: carga baixa só vale na segunda leitura seguida.
class ChargeWatch
{
    int before = -1, said = -1;

    public bool News(int charge)
    {
        var sure = charge is not (0 or 1) || charge == before;
        before = charge;
        if (charge == said || !sure) return false;
        said = charge;
        return true;
    }
}

static class Pad
{
    [StructLayout(LayoutKind.Sequential)] struct State { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; public uint Reserved; }
    [StructLayout(LayoutKind.Sequential)] struct Motors { public ushort Left, Right; }
    // A função documentada esconde o botão Xbox; esta é a mesma que os navegadores usam.
    [DllImport("xinput1_4.dll", EntryPoint = "#100"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int GetState(int index, out State state);
    [DllImport("xinput1_4.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int XInputSetState(int index, ref Motors motors);
    [StructLayout(LayoutKind.Sequential)] struct Power { public byte Type, Level; }
    [DllImport("xinput1_4.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int XInputGetBatteryInformation(int index, byte device, out Power power);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);

    public static volatile int HoldMs = 5000;

    const int ChargeEvery = 30000;
    /// 0 acabando, 1 baixa, 2 média, 3 cheia, 4 ligado por cabo, -1 não informa. O Windows não dá a porcentagem.
    static int Charge(int index) => XInputGetBatteryInformation(index, 0, out var p) != 0 ? -1 : p.Type switch { 1 => 4, 2 or 3 => p.Level, _ => -1 };

    /// Fica lendo os controles até stop ser sinalizado. Sem controle ligado, só procura a cada 2 s.
    /// Por Bluetooth, um toque pode chegar com 15 ms: quem atende toques lê mais rápido.
    public static void Listen(WaitHandle stop, Action<Shortcut, int> act, int every = 10)
    {
        var watch = new GuideWatch?[4];
        var power = new ChargeWatch();
        long scan = 0, ask = 0;
        var found = false;
        do
        {
            var now = Environment.TickCount64;
            var look = now >= scan;
            if (look) scan = now + 2000; // perguntar por um controle ausente é lento
            for (int i = 0; i < 4; i++)
            {
                if (watch[i] == null && !look) continue;
                if (GetState(i, out var s) != 0) { if (watch[i] != null) act(Shortcut.Hold, 0); watch[i] = null; continue; }
                var (does, value) = (watch[i] ??= new()).Step(s.Buttons, now, HoldMs);
                if (does == Shortcut.None) continue;
                if (does == Shortcut.Home) Buzz(i); // avisa que já pode soltar: perto de 6 s o controle se desliga
                act(does, value);
            }
            if (found != watch.Any(w => w != null)) { act(Shortcut.Found, (found = !found) ? 1 : 0); (power, ask) = (new(), now); }
            if (!found || now < ask) continue;
            ask = now + ChargeEvery;
            var charge = Enumerable.Range(0, 4).Where(i => watch[i] != null).Select(Charge).Where(c => c >= 0).DefaultIfEmpty(-1).Min(); // com dois controles, vale o mais fraco
            if (power.News(charge)) act(Shortcut.Charge, charge);
        } while (!stop.WaitOne(watch.Any(w => w != null) ? every : 500));
    }

    public static void Buzz() { for (int i = 0; i < 4; i++) Buzz(i); }

    static void Buzz(int index)
    {
        var on = new Motors { Left = 30000, Right = 45000 };
        var off = new Motors();
        if (XInputSetState(index, ref on) != 0) return;
        Thread.Sleep(280);
        XInputSetState(index, ref off);
    }

    public static void Volume(Shortcut does)
    {
        var key = (byte)(does == Shortcut.VolumeUp ? 0xAF : does == Shortcut.VolumeDown ? 0xAE : 0xAD);
        keybd_event(key, 0, 0, 0);
        keybd_event(key, 0, 2, 0);
    }

    // ---- MTLauncher.exe --pad: abre o launcher pelo controle quando ele está fechado ----

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "MT Launcher", StopEvent = "MT Launcher pad stop";

    public static bool AgentOn { get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(Name) != null; } }

    /// Liga ou desliga junto com o Windows e já aplica agora.
    public static void SetAgent(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (EventWaitHandle.TryOpenExisting(StopEvent, out var old)) using (old) old.Set();
        if (on) { k.SetValue(Name, $"\"{Environment.ProcessPath}\" --pad {HoldMs}"); StartAgent(); }
        else k.DeleteValue(Name, false);
    }

    public static void StartAgent() => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--pad {HoldMs}") { UseShellExecute = false })?.Dispose();

    public static int Agent(string[] args)
    {
        if (int.TryParse(args.Last(), out var ms)) HoldMs = ms;
        using var one = new Mutex(false, "MT Launcher pad");
        try { if (!one.WaitOne(3000)) return 0; } catch (AbandonedMutexException) { } // o anterior pode estar saindo
        using var stop = new EventWaitHandle(false, EventResetMode.AutoReset, StopEvent);
        Listen(stop, (does, _) =>
        {
            if (does != Shortcut.Home || Mutex.TryOpenExisting(Name, out var open) && Close(open)) return; // aberto, o launcher cuida disso
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--big") { UseShellExecute = false })?.Dispose();
        }, 30);
        one.ReleaseMutex();
        return 0;
    }

    static bool Close(Mutex m) { m.Dispose(); return true; }
}
