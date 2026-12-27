/// Confere o que lê as respostas dos programas do Linux, sem precisar de Wi-Fi, Bluetooth nem controle.
static class SelfTest
{
    public static int Run()
    {
        var bad = 0;
        void Is(bool ok, string what) { if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FALHOU ") + what); }

        Is(Wifi.Fields(@"*:70:WPA2:Casa\: 5G\\x") is ["*", "70", "WPA2", @"Casa: 5G\x"], "nmcli: dois-pontos e barra no nome da rede");
        var nets = Wifi.Nets([["", "40", "WPA2", "Casa"], ["*", "80", "WPA2", "Casa"], ["", "90", "", "Praça"], ["", "99", "WPA2", ""], ["", "50", "WPA2 802.1X", "Escola"]], ["Casa"]);
        Is(nets.Count == 3 && nets[0] is { Ssid: "Casa", Signal: 80, On: true, Known: true, Locked: true }, "Wi-Fi: a mesma rede só uma vez, e a conectada primeiro");
        Is(nets[1] is { Ssid: "Praça", Locked: false } && nets[2].Company, "Wi-Fi: aberta e de empresa");

        var pad = Bluetooth.Read("AA", "Device AA (public)\n\tName: Xbox Wireless Controller\n\tAlias: Outro\n\tPaired: yes\n\tConnected: yes\n\tBattery Percentage: 0x55 (85)\n");
        Is(pad is { Name: "Xbox Wireless Controller", On: true, Paired: true, Battery: 85 }, "Bluetooth: nome, conexão e bateria");
        Is(Bluetooth.Read("AA", "\tAlias: AA-BB\n\tConnected: no\n") is null, "Bluetooth: sem nome fica de fora");

        var sinks = Sound.Read("""[{"name":"alsa.1","description":"Alto-falantes","mute":false,"volume":{"front-left":{"value_percent":"45%"},"front-right":{"value_percent":"50%"}}}]""");
        Is(sinks is [{ Id: "alsa.1", Volume: 50, Mute: false }], "som: volume do canal mais alto");

        var disks = Disks.Read("""{"blockdevices":[{"path":"/dev/sdb","fstype":null,"label":null,"mountpoint":null,"hotplug":true,"children":[{"path":"/dev/sdb1","fstype":"ntfs","label":"JOGOS","mountpoint":null,"hotplug":true}]},{"path":"/dev/zram0","fstype":"swap","label":null,"mountpoint":"[SWAP]","hotplug":false}]}""");
        Is(disks is [{ Path: "/dev/sdb1", Label: "JOGOS", At: null, Usb: true }], "discos: acha a partição do HD externo");
        Is(Disks.Name("/run/media/ana/JOGOS/x") == "JOGOS" && Disks.Name("/var/home/ana/x") == "Disco do PC", "discos: nome para a tela");

        Is(Games.Words("-dx11 -mod \"a b\"") is ["-dx11", "-mod", "a b"], "opções de abertura com aspas");
        Is(Games.Short("BatmanArkhamKnight.exe") == "BatmanArkhamKni", "nome do processo cortado em 15");

        var dir = Directory.CreateTempSubdirectory().FullName;
        foreach (var f in (string[])["estante/Um/um.EXE", "estante/Um/unins000.exe", "estante/Dois/Binaries/Win64/dois.exe", "estante/Notas/leia.txt"])
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, f))!);
            File.WriteAllText(Path.Combine(dir, f), f);
        }
        Is(Games.Sort(dir + "/estante") is { Shelf: true, Roots.Count: 3 }, "pasta de jogos: cada subpasta é um");
        Is(Games.Sort(dir + "/estante/Um") is { Shelf: false, Roots.Count: 1 } && Games.Sort(dir + "/estante/Dois") is { Shelf: false, Roots.Count: 1 }, "a pasta de um jogo é um jogo só");
        Directory.Delete(dir, true);

        using (PhoneTest.Run(Is)) { }
        unsafe { Is(sizeof(Virtual.Event) == 24 && sizeof(Virtual.Setup) == 92 && sizeof(Virtual.Axis) == 28 && sizeof(Virtual.Upload) == 104 && sizeof(Virtual.Erase) == 12, "controle virtual: tamanhos que o Linux espera"); }
        var sent = VirtualPad.Read(new() { Buttons = 0x1000 | 1 | 8, LY = 32767, RY = -32768, RT = 255 });
        Is(sent.Contains((Virtual.Key, (ushort)0x130, 1)) && sent.Contains((Virtual.Key, (ushort)0x131, 0)) && sent.Contains((Virtual.Abs, (ushort)1, -32768)) && sent.Contains((Virtual.Abs, (ushort)4, 32767)) && sent.Contains((Virtual.Abs, (ushort)5, 255)) && sent.Contains((Virtual.Abs, (ushort)0x10, 1)) && sent.Contains((Virtual.Abs, (ushort)0x11, -1)), "controle virtual: botões, analógicos, gatilho e direcional");
        var (steps, down) = Hands.Read([1, 0xFF, 0xFE, 0, 3, 2, 1, 1, 3, 0, 120, 5, 0x25], 0);
        Is(steps is [[(2, 0, -2), (2, 1, 3)], [(1, 0x110, 1)], [(2, 11, 120), (2, 8, 1)], [(1, 105, 1)], [(1, 105, 0)]] && down == 1, "celular: touchpad, clique, rolagem e setas");
        string Typed(string text) => string.Join(" ", Hands.Read([4, 0, (byte)System.Text.Encoding.UTF8.GetByteCount(text), .. System.Text.Encoding.UTF8.GetBytes(text)], 0).All.Select(x => (x[0].Value == 1 ? "+" : "-") + x[0].Code));
        Is(Typed("ã") == "+40 -40 +30 -30" && Typed("Ç@") == "+42 +39 -39 -42 +42 +3 -3 -42" && Typed("Ê") == "+42 +40 -40 -42 +42 +18 -18 -42" && Typed("😀") == "", "celular: acentos e símbolos no teclado brasileiro");
        Is("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 !\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~".All(c => Typed(c.ToString()) != ""), "celular: todo caractere de senha tem tecla");
        var refused = 0;
        foreach (byte[] odd in (byte[][])[[1, 0], [2, 3, 1], [4, 0, 9, 65], [5, 0x73], [9]]) try { Hands.Read(odd, 0); } catch (Exception) { refused++; }
        Is(refused == 5, "celular: lote torto é recusado inteiro");

        Is(Health.Cpu("cpu  10 0 20 60 10 0 0 0 0 0") == (30, 100) && Health.Kb("MemTotal:       8000 kB\nMemAvailable:    3000 kB\n", "MemAvailable") == 3000, "estado do PC: processador e memória");

        var home = Directory.CreateTempSubdirectory().FullName;
        Directory.CreateDirectory(home + "/jogo");
        Directory.CreateDirectory(home + "/docs/My Test Game/Saves");
        File.WriteAllText(home + "/jogo/test.exe", "x");
        File.WriteAllText(home + "/docs/My Test Game/Saves/1.sav", "antes");
        var saves = new Saves(home + "/copias", home + "/jogo", home + "/jogo/test.exe", ["My Test Game"], [("Documentos", home + "/docs")]);
        Is(saves.Keep() && !saves.Keep() && Saves.Copies(home + "/copias").Length == 1, "saves: copia uma vez, e não de novo sem mudança");
        File.WriteAllText(home + "/docs/My Test Game/Saves/1.sav", "depois!");
        saves.Restore(Saves.Copies(home + "/copias")[0].Name);
        Is(File.ReadAllText(home + "/docs/My Test Game/Saves/1.sav") == "antes" && Saves.Copies(home + "/copias").Length == 2, "saves: volta a cópia e guarda o que estava no lugar");
        Directory.Delete(home, true);

        if (OperatingSystem.IsLinux())
        {
            Is(File.ReadAllText("/proc/stat").StartsWith("cpu ") && System.Text.Json.JsonSerializer.Serialize(Health.Read().Result).Contains("memory"), "estado do PC: lido de verdade");
            // um programa qualquer com nome de jogo: é assim que o launcher sabe que o jogo já abriu
            var fake = Path.Combine(Directory.CreateTempSubdirectory().FullName, "JogoDeTesteComNomeLongo.exe");
            File.Copy("/usr/bin/sleep", fake);
            using var p = System.Diagnostics.Process.Start(fake, "30");
            Thread.Sleep(300);
            Is(Games.Running(fake), "jogo aberto: achado pelo nome do processo");
            p.Kill();
            p.WaitForExit();
            Is(!Games.Running(fake), "jogo fechado: não é mais achado");
        }

        Console.WriteLine(bad == 0 ? "Tudo certo" : $"{bad} falharam");
        return bad == 0 ? 0 : 1;
    }
}
