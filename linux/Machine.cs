using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

/// Os programas do próprio Linux que cuidam de rede, Bluetooth, som, discos e energia.
static class Tool
{
    public record Said(int Code, string Out, string Err) { public bool Ok => Code == 0; }

    public static async Task<Said> Run(string file, int seconds, params string[] args)
    {
        var info = new ProcessStartInfo(file, args) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        info.Environment["LC_ALL"] = "C.UTF-8"; // as respostas são lidas aqui: têm de vir sempre em inglês
        Process p;
        try { p = Process.Start(info)!; }
        catch (System.ComponentModel.Win32Exception) { return new(127, "", file + " não está instalado"); }
        using (p)
        {
            p.StandardInput.Close();
            var (text, bad) = (p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
            using var late = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            try { await p.WaitForExitAsync(late.Token); }
            catch (OperationCanceledException) { p.Kill(true); return new(124, "", "demorou demais"); }
            return new(p.ExitCode, await text, await bad);
        }
    }
}

/// Como o PC está: uso do processador, temperatura, memória e espaço.
static class Health
{
    static (long Busy, long All) before;

    /// A primeira linha de /proc/stat: tempo gasto em cada coisa desde que ligou. A quarta e a quinta são tempo parado.
    public static (long Busy, long All) Cpu(string line)
    {
        var n = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(8).Select(long.Parse).ToArray();
        return (n.Sum() - n[3] - n[4], n.Sum());
    }

    public static long Kb(string info, string name) => long.Parse(Regex.Match(info, $@"^{name}:\s+(\d+) kB", RegexOptions.Multiline).Groups[1].Value);

    static int? Heat()
    {
        foreach (var dir in Directory.Exists("/sys/class/hwmon") ? Directory.GetDirectories("/sys/class/hwmon") : [])
            try { if (File.ReadAllText(dir + "/name").Trim() is "coretemp" or "k10temp") return int.Parse(File.ReadAllText(dir + "/temp1_input")) / 1000; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { } // sensor sem leitura agora
        return null;
    }

    public static async Task<object> Read()
    {
        var now = Cpu((await File.ReadAllLinesAsync("/proc/stat"))[0]);
        var (busy, all) = (now.Busy - before.Busy, now.All - before.All);
        before = now;
        var memory = await File.ReadAllTextAsync("/proc/meminfo");
        var (total, free) = (Kb(memory, "MemTotal") * 1024, Kb(memory, "MemAvailable") * 1024);
        var disk = new DriveInfo(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        return new { cpu = all > 0 ? busy * 100 / all : 0, heat = Heat(), memory = new { used = total - free, total }, disk = new { used = disk.TotalSize - disk.AvailableFreeSpace, total = disk.TotalSize } };
    }
}

static class Wifi
{
    /// Uma linha do "nmcli -t": campos separados por dois-pontos, com \: e \\ dentro deles.
    public static string[] Fields(string line)
    {
        List<string> all = [];
        var now = new StringBuilder();
        for (var i = 0; i < line.Length; i++)
            if (line[i] == '\\' && i + 1 < line.Length) now.Append(line[++i]);
            else if (line[i] == ':') { all.Add(now.ToString()); now.Clear(); }
            else now.Append(line[i]);
        return [.. all, now.ToString()];
    }

    static async Task<string[][]> Ask(params string[] args) =>
        [.. (await Tool.Run("nmcli", 30, ["-t", .. args])).Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Fields)];

    public record Now(bool Has, bool On, string Name, bool Wired);
    public static async Task<Now> State()
    {
        var (devices, radio) = (Ask("-f", "TYPE,STATE,CONNECTION", "dev"), Ask("radio", "wifi"));
        await Task.WhenAll(devices, radio);
        var wifi = devices.Result.Where(d => d[0] == "wifi").ToList();
        return new(wifi.Count > 0, radio.Result is [["enabled"]], wifi.Find(d => d[1] == "connected")?[2] ?? "", devices.Result.Any(d => d[0] == "ethernet" && d[1] == "connected"));
    }

    public record Net(string Ssid, int Signal, bool Locked, bool Company, bool On, bool Known);
    public static async Task<List<Net>> List()
    {
        var known = (await Ask("-f", "TYPE,NAME", "con", "show")).Where(c => c[0] == "802-11-wireless").Select(c => c[1]).ToHashSet();
        return Nets(await Ask("-f", "IN-USE,SIGNAL,SECURITY,SSID", "dev", "wifi", "list", "--rescan", "yes"), known);
    }

    /// A mesma rede aparece uma vez por roteador e por frequência: fica a de sinal mais forte. Sem nome é rede oculta.
    public static List<Net> Nets(string[][] rows, HashSet<string> known) =>
        [.. rows.Where(r => r.Length == 4 && r[3] != "").GroupBy(r => r[3]).Select(g => new Net(g.Key, g.Max(r => int.Parse(r[1])), g.First()[2] is not ("" or "--"), g.First()[2].Contains("802.1X"), g.Any(r => r[0] == "*"), known.Contains(g.Key)))
            .OrderByDescending(n => n.On).ThenByDescending(n => n.Signal)];

    public static async Task Join(string ssid, string? pass)
    {
        // shortcut: a senha passa pela linha de comando do nmcli, visível por um instante a outros programas deste usuário, que já podem lê-la no NetworkManager; se o PC tiver mais usuários, trocar por D-Bus
        var said = pass == null ? await Tool.Run("nmcli", 60, "con", "up", "id", ssid) : await Tool.Run("nmcli", 60, "dev", "wifi", "connect", ssid, "password", pass);
        if (said.Ok) return;
        if (pass != null) await Forget(ssid); // senão a rede fica guardada com a senha errada
        throw new InvalidOperationException(said.Err.Contains("ecrets") || said.Err.Contains("802-11-wireless-security") ? "A senha não foi aceita. Confira e tente de novo." : $"Não deu para conectar em {ssid}. Chegue mais perto do roteador e tente de novo.");
    }

    public static async Task Open(string ssid)
    {
        if (!(await Tool.Run("nmcli", 60, "dev", "wifi", "connect", ssid)).Ok) { await Forget(ssid); throw new InvalidOperationException($"Não deu para conectar em {ssid}."); }
    }

    public static Task Forget(string ssid) => Tool.Run("nmcli", 20, "con", "delete", "id", ssid);
    public static Task Power(bool on) => Tool.Run("nmcli", 10, "radio", "wifi", on ? "on" : "off");
}

static class Bluetooth
{
    public record Device(string Id, string Name, bool On, bool Paired, int? Battery);
    static readonly Regex Address = new("^[0-9A-F]{2}(:[0-9A-F]{2}){5}$");

    static bool Has => Directory.Exists("/sys/class/bluetooth") && Directory.EnumerateFileSystemEntries("/sys/class/bluetooth").Any();

    public static Device? Read(string id, string info)
    {
        string Field(string name) => Regex.Match(info, $@"^\s*{name}: (.*)$", RegexOptions.Multiline).Groups[1].Value.Trim();
        var name = Field("Name");
        // sem nome próprio, é um aparelho de vizinho que ninguém reconheceria na lista
        return name == "" ? null : new(id, name, Field("Connected") == "yes", Field("Paired") == "yes", Regex.Match(Field("Battery Percentage"), @"\((\d+)\)") is { Success: true } m ? int.Parse(m.Groups[1].Value) : null);
    }

    static async Task<List<Device>> List(params string[] which)
    {
        var ids = (await Tool.Run("bluetoothctl", 8, ["devices", .. which])).Out.Split('\n').Select(l => l.Split(' ')).Where(w => w is ["Device", var id, ..] && Address.IsMatch(id)).Select(w => w[1]);
        var all = await Task.WhenAll(ids.Select(async id => Read(id, (await Tool.Run("bluetoothctl", 8, "info", id)).Out)));
        return [.. all.OfType<Device>()];
    }

    public static async Task<object> State() => new { Has, Known = Has ? await List("Paired") : [] };

    public static async Task Look(Action<Device> found, CancellationToken stop)
    {
        if (!Has) throw new InvalidOperationException("Este PC não tem Bluetooth. Um adaptador USB resolve.");
        await Tool.Run("bluetoothctl", 8, "power", "on");
        var scan = Tool.Run("bluetoothctl", 40, "--timeout", "30", "scan", "on");
        var seen = new HashSet<string>();
        while (!scan.IsCompleted && !stop.IsCancellationRequested)
        {
            foreach (var d in await List()) if (!d.Paired && seen.Add(d.Id)) found(d);
            await Task.WhenAny(scan, Task.Delay(2000, stop));
        }
    }

    /// Nulo se conectou; senão, o que dizer à pessoa.
    public static async Task<string?> Join(string id)
    {
        if (!Address.IsMatch(id)) throw new InvalidOperationException("Aparelho desconhecido.");
        await Tool.Run("bluetoothctl", 30, "--agent", "NoInputNoOutput", "pair", id); // já pareado também dá erro: quem decide é a conexão
        await Tool.Run("bluetoothctl", 8, "trust", id); // para voltar sozinho ao ligar
        await Tool.Run("bluetoothctl", 20, "connect", id);
        return Read(id, (await Tool.Run("bluetoothctl", 8, "info", id)).Out) is { On: true } ? null : "Não conectou. Deixe o aparelho em modo de parear, com a luz piscando rápido, e tente de novo.";
    }

    public static async Task Forget(string id) { if (Address.IsMatch(id)) await Tool.Run("bluetoothctl", 10, "remove", id); }
}

static class Sound
{
    public record Sink(string Id, string Name, int Volume, bool Mute);

    public static List<Sink> Read(string json) =>
        [.. JsonDocument.Parse(json).RootElement.EnumerateArray().Select(s => new Sink(s.GetProperty("name").GetString()!, s.GetProperty("description").GetString()!,
            s.GetProperty("volume").EnumerateObject().Select(v => int.Parse(v.Value.GetProperty("value_percent").GetString()!.TrimEnd('%'))).DefaultIfEmpty().Max(), s.GetProperty("mute").GetBoolean()))];

    public static async Task<object> State()
    {
        var (list, now) = (Tool.Run("pactl", 5, "-f", "json", "list", "sinks"), Tool.Run("pactl", 5, "get-default-sink"));
        await Task.WhenAll(list, now);
        return new { Sinks = list.Result.Ok ? Read(list.Result.Out) : [], Now = now.Result.Out.Trim() };
    }

    public static Task Volume(int to) => Tool.Run("pactl", 5, "set-sink-volume", "@DEFAULT_SINK@", Math.Clamp(to, 0, 100) + "%");
    public static Task Mute() => Tool.Run("pactl", 5, "set-sink-mute", "@DEFAULT_SINK@", "toggle");
    public static Task Use(string sink) => Tool.Run("pactl", 5, "set-default-sink", sink);
}

static class Power
{
    public static async Task Do(string what)
    {
        var said = what switch
        {
            "off" => await Tool.Run("systemctl", 20, "poweroff"),
            "restart" => await Tool.Run("systemctl", 20, "reboot"),
            "sleep" => await Tool.Run("systemctl", 20, "suspend"),
            "desktop" => await Tool.Run("steamosctl", 20, "switch-to-desktop-mode"),
            _ => throw new InvalidOperationException("Comando desconhecido: " + what),
        };
        if (!said.Ok) throw new InvalidOperationException("O sistema recusou: " + said.Err.Trim());
    }
}

static class Disks
{
    public record Disk(string Path, string Kind, string Label, string? At, bool Usb);
    static readonly string[] Kinds = ["ntfs", "exfat", "vfat", "ext4", "btrfs", "xfs"];

    public static List<Disk> Read(string json)
    {
        List<Disk> all = [];
        void Walk(JsonElement list)
        {
            foreach (var d in list.EnumerateArray())
            {
                string? Text(string k) => d.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                if (Text("fstype") is { } kind && Kinds.Contains(kind)) all.Add(new(Text("path")!, kind, Text("label") ?? "", Text("mountpoint"), d.GetProperty("hotplug").GetBoolean()));
                if (d.TryGetProperty("children", out var inside)) Walk(inside);
            }
        }
        Walk(JsonDocument.Parse(json).RootElement.GetProperty("blockdevices"));
        return all;
    }

    static async Task<List<Disk>> All() => await Tool.Run("lsblk", 10, "-J", "-o", "PATH,FSTYPE,LABEL,MOUNTPOINT,HOTPLUG") is { Ok: true } said ? Read(said.Out) : [];

    /// Na área de trabalho, quem monta um HD conectado é ela. Aqui não há área de trabalho.
    public static async Task Mount()
    {
        foreach (var d in await All())
            if (d.Usb && d.At == null) await Tool.Run("udisksctl", 30, "mount", "-b", d.Path, "--no-user-interaction");
    }

    public static async Task Watch(Action changed)
    {
        for (var last = ""; ; await Task.Delay(3000))
        {
            var now = File.ReadAllText("/proc/partitions");
            if (now == last) continue;
            last = now;
            await Mount();
            changed();
        }
    }

    /// Discos externos ficam em /run/media/pessoa/nome.
    public static string Name(string path) => path.Split('/') is ["", "run", "media", _, var label, ..] ? label : "Disco do PC";

    public record Place(string Name, string Path, bool File);

    /// Um nível de pastas, para escolher pelo controle. Caminho vazio: os discos e a pasta da pessoa.
    public static async Task<(string Path, string Up, List<Place> Places)> Look(string path, bool exes)
    {
        if (path == "")
        {
            await Mount();
            return ("", "", [.. (await All()).Where(d => d.At?.StartsWith("/run/media/") == true).Select(d => new Place(d.Label == "" ? "Disco sem nome" : d.Label, d.At!, false)), new("Sua pasta neste PC", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), false)]);
        }
        if (!Directory.Exists(path)) throw new InvalidOperationException("Não achei essa pasta.");
        var how = new EnumerationOptions { IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive };
        static IEnumerable<Place> List(IEnumerable<string> found, bool file) => found.Where(p => Path.GetFileName(p)[0] is not ('.' or '$')).Order(StringComparer.OrdinalIgnoreCase).Take(500).Select(p => new Place(Path.GetFileName(p), p, file));
        var top = path == Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) || path.Split('/') is ["", "run", "media", _, _];
        return await Task.Run(() => (path, top ? "" : Path.GetDirectoryName(path) ?? "", (List<Place>)[.. List(Directory.EnumerateDirectories(path, "*", how), false), .. exes ? List(Directory.EnumerateFiles(path, "*.exe", how), true) : []]));
    }
}
