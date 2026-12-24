/// MTLauncher.exe --selftest: sai com 0 se tudo passar.
static class SelfTest
{
    static int failed;
    static void Is(bool ok, string what) { Console.WriteLine((ok ? "ok    " : "FALHA ") + what); if (!ok) failed++; }

    public static int Run()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var tmp = Directory.CreateTempSubdirectory("launcher-test").FullName;
        try { Profiles(); Copy(tmp); Scan(tmp); if (Library.Gpu().Name != "") Driver(); else Console.WriteLine("--    sem placa NVIDIA, driver não testado"); }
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
