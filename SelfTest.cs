using System.Text.Json;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.RegularExpressions;

/// MTLauncher.exe --selftest: sai com 0 se tudo passar.
static class SelfTest
{
    static int failed;
    static void Is(bool ok, string what) { Console.WriteLine((ok ? "ok    " : "FALHA ") + what); if (!ok) failed++; }

    public static int Run()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var tmp = Directory.CreateTempSubdirectory("launcher-test").FullName;
        try { Page(); Cellphone(); Profiles(); Copy(tmp); Partly(tmp); Scan(tmp); SaveCopies(tmp); if (Library.Gpu().Name != "") Driver(); else Console.WriteLine("--    sem placa NVIDIA, driver não testado"); Controller(); ClosedGame(); Shop(tmp); Matches(tmp); Quality(tmp); Cuts(tmp); NothingToChange(); Upgrade(); Machine(); Admin(); }
        catch (Exception e) { Is(false, e.ToString()); }
        finally { Directory.Delete(tmp, true); }
        Console.WriteLine(failed == 0 ? "tudo certo" : failed + " falha(s)");
        return failed == 0 ? 0 : 1;
    }

    /// Os arquivos da tela dividem os mesmos nomes: com um repetido, o último vale no lugar do outro, sem erro nenhum.
    static void Page()
    {
        var names = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "ui"), "*.js").SelectMany(File.ReadLines)
            .Select(line => Regex.Match(line, @"^(?:async )?(?:function|const|let) (\w+)").Groups[1].Value).Where(n => n != "").ToList();
        Is(names.Count > 50 && names.Distinct().Count() == names.Count, "tela: nenhum nome repetido entre os arquivos " + string.Join(", ", names.GroupBy(n => n).Where(n => n.Count() > 1).Select(n => n.Key)));
    }

    /// O papel do celular, feito aqui: só entra quem tem o código, e só vale comando assinado e novo.
    static void Cellphone()
    {
        List<PhoneLink> kept = [];
        using var phone = new Phone([], "0011223344556677", l => kept = l, () => { }, listen: false);
        var here = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, Phone.Port);
        byte[] me = [1, 2, 3, 4, 5, 6, 7, 8], key = [];
        static byte[] Mac(byte[] key, params byte[] body) => HMACSHA256.HashData(key, body);
        byte[] Ask(string code)
        {
            var hello = phone.Hello();
            using var mine = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            using var theirs = ECDiffieHellman.Create();
            theirs.ImportSubjectPublicKeyInfo(hello.AsSpan(31 + hello[30]), out _);
            byte[] end = [2, (byte)'e', (byte)'u', .. mine.ExportSubjectPublicKeyInfo()], talk = SHA256.HashData([.. hello, .. me, .. end]);
            var secret = Mac(Rfc2898DeriveBytes.Pbkdf2(code, talk, 100000, HashAlgorithmName.SHA256, 32), mine.DeriveRawSecretAgreement(theirs.PublicKey));
            key = Mac(secret, [(byte)'k', .. talk]);
            return [.. "MTL1J"u8, .. me, .. Mac(secret, [(byte)'j', .. talk]), .. end];
        }
        phone.Pair();
        var wrong = Ask("ERRADO22");
        Is(phone.Hear(wrong, here).Reply is [.., (byte)'N', 4] && phone.Hear(wrong, here).Reply is [.., (byte)'N', 4], "celular: código errado gasta uma tentativa, e o pedido repetido não gasta outra");
        for (var i = 0; i < 4; i++) phone.Hear(Ask("ERRADO2" + i), here);
        Is(phone.Code == "" && kept.Count == 0, "celular: cinco erros cancelam o código");
        phone.Pair();
        using (var odd = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP384))
            Is(phone.Hear([.. "MTL1J"u8, .. me, .. new byte[32], 2, (byte)'e', (byte)'u', .. odd.ExportSubjectPublicKeyInfo()], here).Reply == null, "celular: um pedido malfeito é ignorado, sem derrubar o launcher");
        var right = phone.Hear(Ask(phone.Code), here).Reply;
        Is(right is { Length: 37 } && kept is [{ Name: "eu" }] && !kept[0].Key.Contains(Convert.ToBase64String(key)), "celular: o código certo entra, e a chave fica cifrada");
        byte[] both = [.. phone.Hello().AsSpan(13, 16), .. new byte[16]], enter = [.. "MTL1C"u8, .. me, .. new byte[16], .. Mac(key, [(byte)'c', .. both]).AsSpan(0, 16)], bad = [.. enter];
        bad[^1] ^= 1;
        Is(phone.Hear(bad, here).Reply == null && phone.Hear(enter, here).Reply is { Length: 21 }, "celular: só conecta com a chave certa");
        byte[] press = [.. "MTL1I"u8, 0, 0, 0, 0, 0, 0, 0, 1, .. new byte[12]];
        press = [.. press, .. Mac(Mac(key, [(byte)'s', .. both]), press).AsSpan(0, 16)];
        byte[] forged = [.. press];
        forged[^1] ^= 1;
        Is(!phone.Take(forged, here) && phone.Take(press, here) && !phone.Take(press, here), "celular: comando sem assinatura ou repetido não vale");
        List<byte[]> done = [];
        phone.Act = done.Add;
        byte[] Typed(byte count, params byte[] what)
        {
            byte[] head = [.. "MTL1T"u8, 0, 0, 0, 0, 0, 0, 0, count], hidden = new byte[what.Length], tag = new byte[16];
            using var box = new AesGcm(Mac(Mac(key, [(byte)'s', .. both]), (byte)'x'), 16);
            box.Encrypt((byte[])[0, 0, 0, 0, .. head.AsSpan(5)], what, hidden, tag, head);
            return [.. head, .. hidden, .. tag];
        }
        byte[] one = Typed(1, 5, 0x0D), spoiled = [.. one];
        spoiled[14] ^= 1;
        Is(phone.Hear(spoiled, here).Reply == null && done.Count == 0 && phone.Hear(one, here).Reply is { Length: 29 } && phone.Hear(one, here).Reply is { Length: 29 } && done is [[5, 0x0D]], "celular: teclado cifrado; o lote mexido não vale, e o repetido é confirmado sem digitar de novo");
        Is(phone.Hear(Typed(4, 1, 0, 1, 0, 2), here).Reply != null && phone.Hear(Typed(3, 5, 0x0D), here).Reply == null && done.Count == 2, "celular: um lote mais velho que o último não vale");
        var (all, held) = Hands.Read([1, 0xFF, 0xFE, 0, 3, 2, 1, 1, 3, 0, 120, 4, 0, 3, (byte)'a', 0xC3, 0xA7, 5, 0x25], 0);
        Is(all.Count == 9 && all[0] is { Kind: 0, X: -2, Y: 3, Mouse: 1 } && all[1].Mouse == 2 && all[2] is { Wheel: 120, Mouse: 0x800 } && all[3] is { Kind: 1, Letter: 'a', Stroke: 4 } && all[5].Letter == 'ç' && all[7] is { Key: 0x25, Stroke: 1 } && held == 1, "celular: touchpad, rolagem, texto com acento e setas");
        var refused = 0;
        foreach (byte[] odd in (byte[][])[[1, 0], [2, 3, 1], [4, 0, 9, 65], [5, 0x73], [9]]) try { Hands.Read(odd, 0); } catch (Exception) { refused++; }
        Is(refused == 5, "celular: lote torto ou tecla fora da lista é recusado inteiro");
        // o Windows 10 e o 11 trazem o driver da Microsoft para controles Xbox; sem ele, nenhum controle Xbox funciona, virtual ou não
        var xbox = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", "xusb22.inf"));
        var clock = Stopwatch.StartNew();
        while (xbox && phone.Works == null && clock.ElapsedMilliseconds < 25000) Thread.Sleep(50);
        if (!xbox) Console.WriteLine($"--    este Windows não traz o driver de controles Xbox ({Environment.OSVersion.Version}): controle virtual não testado");
        else if (VirtualPad.Installed) Is(phone.Works == "", $"celular: o driver cria o controle virtual ({clock.ElapsedMilliseconds} ms) {phone.Works}");
        else Console.WriteLine("--    sem o driver do controle virtual, essa parte não foi testada");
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

    static void SaveCopies(string tmp)
    {
        string game = Path.Combine(tmp, "saves", "jogo"), docs = Path.Combine(tmp, "saves", "docs"), store = Path.Combine(tmp, "saves", "copias");
        string Put(string path, string text, int minutes) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, text); File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(minutes)); return path; }
        var exe = Put(Path.Combine(game, "Duelo.exe"), "", -60);
        File.SetCreationTimeUtc(exe, DateTime.UtcNow.AddMinutes(-60));
        Put(Path.Combine(game, "Content", "save_icon.dds"), "da instalação", -90);
        var inside = Put(Path.Combine(game, "SaveData", "1.dat"), "dentro", -30);
        var mine = Put(Path.Combine(docs, "Produtora", "O Duelo", "Saved", "SaveGames", "1.sav"), "antigo", -30);
        Put(Path.Combine(docs, "Produtora", "O Duelo", "Saved", "Logs", "1.log"), "registro", -30);
        Put(Path.Combine(docs, "Produtora", "O Duelo 2", "Saves", "1.sav"), "de outro jogo", -30);
        var saves = new Saves(store, game, exe, ["O Duelo", "x"], [("Documentos", docs)]);
        string[] Kept() => Directory.Exists(store) ? [.. Directory.GetFiles(store).Order()] : [];
        Is(saves.Find().Values.Select(f => f.FullName).Order().SequenceEqual(new[] { inside, mine }.Order()), "acha só os saves deste jogo");
        Is(saves.Keep() && !saves.Keep() && Kept().Length == 1, "copia os saves uma vez, e de novo só se mudarem");
        var first = Kept()[0];
        for (int i = 0; i < 5; i++)
        {
            Put(mine, "novo " + i, 1 + i); // no futuro, porque a data da cópia é a de agora
            saves.Keep();
        }
        Is(Kept().Length == 5 && !File.Exists(first), "ficam as 5 últimas cópias");
        Put(mine, "estragado", 9);
        saves.Restore(Path.GetFileName(Kept()[0]));
        Is(File.ReadAllText(mine) == "novo 0" && File.ReadAllText(inside) == "dentro", "save de volta, mesmo sendo a cópia mais antiga");
        saves.Restore(Path.GetFileName(Kept()[^1]));
        Is(File.ReadAllText(mine) == "estragado" && Kept().Length == 5, "dá para desfazer a volta");
        string Inside(string copy) { using var zip = ZipFile.OpenRead(copy); using var text = new StreamReader(zip.Entries.First(e => e.Name == "1.sav").Open()); return text.ReadToEnd(); }
        Is(Kept().Any(c => Inside(c) == "novo 0"), "desfazer também guarda o que estava no lugar, mesmo com data antiga");
        File.WriteAllText(Path.Combine(store, "0.zip"), "cópia estragada");
        Put(mine, "atual", 10);
        var broken = false;
        try { saves.Restore("0.zip"); } catch (InvalidDataException) { broken = true; }
        Is(broken && File.ReadAllText(mine) == "atual" && saves.Keep(), "cópia estragada não mexe no save nem impede as próximas");

        string cloud = Path.Combine(tmp, "nuvem"), here = Path.Combine(tmp, "deste-pc"), other = Path.Combine(tmp, "pc-novo");
        void Zip(string dir, int day) { Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, $"2026-01-{day:00} 10-00-00-000.zip"), day.ToString()); }
        string Days(string dir) => string.Join(" ", Directory.GetFiles(dir).Order().Select(f => Path.GetFileName(f)[8..10]));
        for (int i = 1; i < 6; i++) Zip(here, i);
        Saves.Mirror(here, cloud); Zip(here, 9); File.WriteAllText(Path.Combine(cloud, "zz-minha.zip"), "da pessoa"); Saves.Mirror(here, cloud);
        Is(File.Exists(Path.Combine(cloud, "zz-minha.zip")) && !File.Exists(Path.Combine(cloud, "copiando.part")) && Directory.GetFiles(cloud).Length == 6 && File.ReadAllText(Path.Combine(cloud, "2026-01-09 10-00-00-000.zip")) == "9" && Days(here) == "01 02 03 04 05 09", "segunda cópia: ficam as 5 últimas e o que é da pessoa");
        Saves.Mirror(other, cloud);
        Is(Days(other) == "02 03 04 05 09", "PC novo traz as cópias da segunda pasta");
        using (var zip = ZipFile.Open(Path.Combine(store, "9.zip"), ZipArchiveMode.Create)) zip.CreateEntryFromFile(exe, "Documentos/../fora.txt");
        var refused = false;
        try { saves.Restore("9.zip"); } catch (InvalidOperationException) { refused = true; }
        Is(refused && !File.Exists(Path.Combine(tmp, "saves", "fora.txt")), "cópia que aponta para fora é recusada");
        var before = Kept();
        Directory.Move(game, game + "-desconectado");
        Put(mine, "sem o HD", 11);
        refused = false;
        try { saves.Keep(); } catch (InvalidOperationException) { refused = true; }
        Is(refused && Kept().SequenceEqual(before), "sem o HD, não guarda cópia pela metade");
    }

    static void Partly(string tmp)
    {
        string hd = Path.Combine(tmp, "parte", "hd"), ssd = Path.Combine(tmp, "parte", "LauncherSSD", Guid.NewGuid().ToString("N")), store = Path.Combine(tmp, "parte", "copias");
        void Put(string name, int size, int days) { var f = Path.Combine(hd, name); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllBytes(f, new byte[size]); File.SetLastAccessTimeUtc(f, DateTime.UtcNow.AddDays(-days)); }
        Put("Jogo.exe", 40, 90); Put(@"bin\motor.dll", 30, 90); Put(@"dados\menu.pak", 100, 90); Put(@"dados\fase1.pak", 60, 1); Put(@"dados\fase2.pak", 50, 80); Put(@"dados\mundo.pak", 900, 1);
        Put(@"filmes\fim.bik", 500, 90); Put(@"SaveData\1.sav", 400, 90);
        File.SetCreationTimeUtc(Path.Combine(hd, "Jogo.exe"), DateTime.UtcNow.AddDays(-1));
        var (stay, copied) = Part.Choose(hd, [@"dados\menu.pak"], 240);
        Is(copied == 230 && stay.Order().SequenceEqual(new[] { @"dados\fase2.pak", @"dados\mundo.pak", @"filmes\", @"SaveData\" }.Order()), "parte no SSD: programas, depois o que o jogo lê ao abrir, depois o lido há menos tempo, sem passar do tamanho");
        Is(Part.Choose(hd, [], 0).Copied == 70, "parte no SSD: os programas vão sempre");

        // Junção não pede administrador e, para apagar, se comporta como o atalho de pasta.
        void Junction(string at, string to) => Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{at}\" \"{to}\"") { CreateNoWindow = true })!.WaitForExit();
        Directory.CreateDirectory(ssd);
        Junction(Path.Combine(ssd, "filmes"), Path.Combine(hd, "filmes"));
        var inside = File.Exists(Path.Combine(ssd, "filmes", "fim.bik"));
        Library.Erase(ssd);
        Is(inside && !Directory.Exists(ssd) && new FileInfo(Path.Combine(hd, "filmes", "fim.bik")).Length == 500, "apagar a parte do SSD não apaga nada do HD");
        Junction(Path.Combine(hd, "volta"), hd);
        var refused = false;
        try { Part.Choose(hd, [], 240); } catch (InvalidOperationException) { refused = true; }
        Directory.Delete(Path.Combine(hd, "volta"));
        Is(refused, "pasta de jogo com atalho dentro não é dividida");

        try { Part.Link(hd, ssd, stay); }
        catch (IOException)
        {
            if (Directory.Exists(ssd)) Library.Erase(ssd);
            Console.WriteLine("--    sem administrador nem modo de desenvolvedor, os atalhos da parte no SSD não foram testados");
            return;
        }
        string In(string root, string name) => Path.Combine(root, name);
        string[] Own() => [.. new DirectoryInfo(ssd).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Select(f => Path.GetRelativePath(ssd, f.FullName)).Order()];
        long total = 0;
        Library.CopyNewer(hd, ssd, (_, all, _) => total = all, default);
        Is(total == 230 && Own().SequenceEqual(new[] { @"bin\motor.dll", @"dados\fase1.pak", @"dados\menu.pak", "Jogo.exe" }), "parte no SSD: copia só o escolhido");
        Is(Directory.EnumerateFiles(hd, "*", SearchOption.AllDirectories).All(f => File.ReadAllBytes(In(ssd, Path.GetRelativePath(hd, f))).Length == new FileInfo(f).Length), "parte no SSD: o jogo acha todos os arquivos");
        total = -1;
        Library.CopyNewer(hd, ssd, (_, all, _) => total = all, default);
        Is(total == -1, "parte no SSD: continuar a cópia não repete nem copia o que ficou no HD");

        File.WriteAllText(In(ssd, @"SaveData\1.sav"), "no HD");
        File.WriteAllText(In(ssd, @"dados\save2.sav"), "no SSD");
        var saves = new Saves(store, ssd, In(ssd, "Jogo.exe"), ["x"], [], true);
        Is(File.ReadAllText(In(hd, @"SaveData\1.sav")) == "no HD" && saves.Find().Count == 2 && saves.Keep(), "parte no SSD: acha os saves dos dois lados");
        File.WriteAllText(In(ssd, @"SaveData\1.sav"), "estragado");
        saves.Restore(Saves.Copies(store)[^1].Name);
        Is(File.ReadAllText(In(hd, @"SaveData\1.sav")) == "no HD", "parte no SSD: voltar um save grava no HD");
        Library.CopyNewer(ssd, hd, (_, _, _) => { }, default);
        Library.Erase(ssd);
        Is(File.ReadAllText(In(hd, @"dados\save2.sav")) == "no SSD" && File.ReadAllText(In(hd, @"SaveData\1.sav")) == "no HD" && new FileInfo(In(hd, @"dados\mundo.pak")).Length == 900 && new FileInfo(In(hd, @"dados\fase2.pak")).Length == 50, "parte no SSD: apagar devolve os saves e deixa o HD inteiro");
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

        using (File.Open(Path.Combine(hd, "b.bin"), FileMode.Open, FileAccess.Read, FileShare.None))
            Reads.Vet(hd, Path.Combine(hd, "a.bin"), default); // arquivo preso por outro programa não derruba a passagem
        File.Open(Path.Combine(hd, "a.bin"), FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
        Is(true, "a conferência antecipada não deixa arquivo preso");
        Is(Nearby.Say(0) is null && Nearby.Say(3) is null && Nearby.Say(2)!.Contains("parear") && Nearby.Say(-1) != null, "controle por Bluetooth: cada resposta do Windows vira um aviso");

        using var hung = new ManualResetEvent(false);
        var woke = new ManualResetEvent(false);
        Drives.Back += () => woke.Set();
        Is(Drives.Answers(Path.Combine(hd, "a.bin")).Result && Drives.Answers(Path.Combine(hd, "nao-existe.exe")).Result, "disco que responde, com ou sem o arquivo");
        var clock = Stopwatch.StartNew();
        Is(!Drives.Answers("X", 200, () => hung.WaitOne()).Result && !Drives.Answers("X", 200, () => hung.WaitOne()).Result && clock.ElapsedMilliseconds < 1500, "disco travado não prende o launcher");
        hung.Set();
        Is(woke.WaitOne(2000) && Drives.Answers("X", 200, () => { }).Result, "disco que volta a responder avisa a tela");
        var level = Path.Combine(hd, "nivel");
        Directory.CreateDirectory(Path.Combine(level, "Jogo"));
        foreach (var f in new[] { "jogo.exe", "leia.txt" }) File.WriteAllText(Path.Combine(level, f), "");
        var (_, up, all) = Drives.Look(level, true).Result;
        Is(up == hd && all.Select(p => (p.Name, p.File)).SequenceEqual([("Jogo", false), ("jogo.exe", true)]) && Drives.Look(level, false).Result.Places.Count == 1, "escolha pelo controle: mostra pastas, e executáveis só quando pede");
        Is(Drives.Look("", false).Result.Places.Any(p => p.Path == Path.GetPathRoot(hd)) && Drives.Look(Path.GetPathRoot(hd)!, false).Result.Up == "", "escolha pelo controle: começa nos discos e volta a eles");
        var lost = "";
        try { Drives.Look(level + "x", false).Wait(); } catch (AggregateException e) { lost = e.InnerException!.Message; }
        Is(lost == "Não achei essa pasta.", "escolha pelo controle: pasta que sumiu");

        var here = Path.Combine(hd, "a.bin");
        string away = (here[0] == 'Q' ? "R" : "Q") + here[1..];
        var disk = Drives.Serial(here);
        Is(disk != 0 && Drives.Elsewhere(away, disk) == here, "acha o mesmo disco quando a letra muda");
        Is(Drives.Elsewhere(away, disk + 1) == null && Drives.Elsewhere(away + "x", disk) == null && Drives.Serial(@"\\servidor\pasta\x") == 0, "não troca por outro disco, nem por arquivo que não existe");

        var opened = DateTime.UtcNow;
        File.SetLastAccessTimeUtc(Path.Combine(hd, "a.bin"), opened.AddMinutes(-5));
        File.SetLastAccessTimeUtc(Path.Combine(hd, "b.bin"), opened.AddSeconds(9));
        File.SetLastAccessTimeUtc(Path.Combine(hd, "saves", "s.sav"), opened.AddSeconds(5));
        Is(Reads.Since(hd, opened, []).SequenceEqual([@"saves\s.sav", "b.bin"]), "aprende só o que o jogo leu, na ordem");
        var mine = Reads.Ahead(hd, ["a.bin", "sumiu.bin", "b.bin"], 99, opened, default);
        File.SetLastAccessTimeUtc(Path.Combine(hd, "a.bin"), opened.AddSeconds(1));
        mine["a.bin"] = opened.AddSeconds(2);
        Is(mine.Keys.SequenceEqual(["a.bin"]) && !Reads.Since(hd, opened, mine).Contains("a.bin"), "arquivo que só o launcher leu sai da lista");
        Is(Reads.Ahead(hd, ["a.bin"], 99, opened.AddDays(1), stop.Token) is { Count: 1 } && Reads.Ahead(hd, ["a.bin", "b.bin"], 1, opened.AddDays(1), default).Count == 1, "a leitura para no limite e quando o jogo fecha");
    }

    static void Scan(string tmp)
    {
        var lib = Path.Combine(tmp, "jogos");
        void Exe(string rel, int size) { var f = Path.Combine(lib, rel); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllBytes(f, new byte[size]); }
        Exe(@"Um\bin\Um.exe", 500); Exe(@"Um\redist\vc_redist.x64.exe", 900); Exe(@"Dois\Dois.exe", 10); Directory.CreateDirectory(Path.Combine(lib, "Vazia"));
        var found = Library.Scan(lib, []).OrderBy(g => g.Name).ToList();
        Is(found.Count == 2 && found[1].Exe == @"bin\Um.exe", "acha um jogo por subpasta e ignora instaladores");
        Is(Library.Scan(Path.Combine(lib, "Dois"), []).Single().Name == "Dois", "aceita a pasta do próprio jogo");

        // procura de jogos novos na mesma pasta
        HashSet<string> mine = new([Path.Combine(lib, "Um")], StringComparer.OrdinalIgnoreCase);
        Exe(@"_CommonRedist\oalinst.exe", 900); Exe(@"solto.exe", 900); Exe(@"Crash Bandicoot\CrashBandicoot.exe", 10); Exe(@"Oculta\Oculta.exe", 10);
        new DirectoryInfo(Path.Combine(lib, "Oculta")).Attributes |= FileAttributes.Hidden;
        Is(Library.Scan(lib, mine).Select(g => g.Name).Order().SequenceEqual(["Crash Bandicoot", "Dois"]), "na pasta que já tem jogos da lista, acha só os novos, sem instaladores nem pastas ocultas");
        Is(Library.Scan(tmp, mine).All(g => g.Name != "jogos"), "não confunde a pasta dos jogos com um jogo");
        var dois = Path.Combine(lib, "Dois");
        var fresh = Library.Arriving(dois);
        void Age(string f) { File.SetCreationTimeUtc(f, DateTime.UtcNow.AddMinutes(-9)); File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-9)); }
        Age(Path.Combine(dois, "Dois.exe"));
        var still = Library.Arriving(dois);
        using (File.Open(Path.Combine(dois, "Dois.exe"), FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) Is(fresh && !still && Library.Arriving(dois), "espera o jogo que ainda está sendo copiado");
        File.WriteAllText(Path.Combine(dois, "dados.pak.!qB"), ""); Age(Path.Combine(dois, "dados.pak.!qB"));
        Is(Library.Arriving(dois), "espera o jogo que ainda está sendo baixado");
        File.Delete(Path.Combine(dois, "dados.pak.!qB")); File.Delete(Path.Combine(lib, "solto.exe"));

        // Steam e Epic: as anotações que cada uma deixa no disco
        string steam = Path.Combine(tmp, "Steam"), other = Path.Combine(tmp, "Outro disco"), epic = Path.Combine(tmp, "Epic");
        void Note(string file, string text) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, text); }
        void App(string where, string id, string name, string dir, int state, bool there = true)
        {
            Note(Path.Combine(where, "steamapps", $"appmanifest_{id}.acf"), $"\"AppState\"\n{{\n\t\"appid\"\t\t\"{id}\"\n\t\"name\"\t\t\"{name}\"\n\t\"StateFlags\"\t\t\"{state}\"\n\t\"installdir\"\t\t\"{dir}\"\n}}");
            if (there) Directory.CreateDirectory(Path.Combine(where, @"steamapps\common", dir));
        }
        Note(Path.Combine(steam, @"steamapps\libraryfolders.vdf"), $"\"libraryfolders\"\n{{\n\t\"0\"\n\t{{\n\t\t\"path\"\t\t\"{steam.Replace(@"\", @"\\")}\"\n\t}}\n\t\"1\"\n\t{{\n\t\t\"path\"\t\t\"{other.Replace(@"\", @"\\")}\"\n\t}}\n\t\"2\"\n\t{{\n\t\t\"path\"\t\t\"{tmp.Replace(@"\", @"\\")}\\\\sumiu\"\n\t}}\n}}");
        App(steam, "10", "Jogo \\\"A\\\"", "Jogo A", 4); App(other, "20", "Jogo B", "Jogo B", 6); App(other, "30", "Baixando", "Baixando", 1026); App(steam, "40", "Apagado", "Apagado", 4, false); App(steam, "228980", "Redistributables", "Shared", 4);
        Is(Stores.Steam(steam).Select(f => (f.Name, f.Root, f.Open)).SequenceEqual([("Jogo \"A\"", Path.Combine(steam, @"steamapps\common\Jogo A"), "steam://rungameid/10"), ("Jogo B", Path.Combine(other, @"steamapps\common\Jogo B"), "steam://rungameid/20")]) && !Stores.Steam("").Any(),
            "Steam: acha os jogos inteiros em todos os discos");
        void Item(string file, string more) => Note(Path.Combine(epic, file + ".item"), $"{{\"DisplayName\":\"{file}\",\"CatalogNamespace\":\"n\",\"CatalogItemId\":\"c\",\"AppName\":\"a&b\",\"InstallLocation\":\"{lib.Replace(@"\", @"\\")}\\\\Dois\\\\\",{more}}}");
        Item("Dois", "\"LaunchExecutable\":\"bin/Dois.exe\",\"AppCategories\":[\"public\",\"games\"]"); Item("Extra", "\"LaunchExecutable\":\"\",\"AppCategories\":[\"games\"]"); Item("Programa", "\"LaunchExecutable\":\"x.exe\",\"AppCategories\":[\"software\"]"); Item("Metade", "\"LaunchExecutable\":\"x.exe\",\"AppCategories\":[\"games\"],\"bIsIncompleteInstall\":true"); Note(Path.Combine(epic, "ruim.item"), "{");
        Is(Stores.Epic(epic).ToList() is [var one] && one == new Stores.Found("Epic", "Dois", Path.Combine(lib, "Dois"), @"bin\Dois.exe", "com.epicgames.launcher://apps/n%3Ac%3Aa%26b?action=launch&silent=true") && !Stores.Epic(epic + "x").Any(),
            "Epic: acha os jogos e pula extras, programas e downloads pela metade");

        // jogo da Paradox: o maior executável é o programa da loja, e a nota ao lado dele diz qual é o jogo
        Exe(@"Tres\Launcher\dowser.exe", 900); Exe(@"Tres\Tres.exe", 10);
        string tres = Path.Combine(lib, "Tres"), note = Path.Combine(tres, "Launcher", "launcher-settings.json"), dowser = Path.Combine(tres, "Launcher", "dowser.exe");
        string? Direct(string text) { File.WriteAllText(note, text); return Library.Direct(tres, dowser); }
        Is(Library.Scan(tres, []).Single().Exe == @"Launcher\dowser.exe", "Paradox: sem a nota, abre pelo programa da loja");
        Is(Direct("{\"exePath\": \"../Tres.exe\", \"exeArgs\": []}") == Path.Combine(tres, "Tres.exe") && Library.Scan(tres, []).Single().Exe == "Tres.exe", "Paradox: com a nota, abre o jogo direto");
        Is(new[] { "{\"exePath\": \"../../Dois/Dois.exe\"}", "{\"exePath\": \"../nada.exe\"}", "{\"exePath\": \"../Tres.exe\", \"exeArgs\": [\"-x\"]}", "{\"exePath\": 1}", "[]", "{" }.All(x => Direct(x) == null), "Paradox: recusa nota estragada, com opções ou que aponta para fora da pasta");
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
        Is(Play((guide, 30), (0, 400), (guide, 600), (0, 60)) is [(Shortcut.Menu, 0), (Shortcut.Menu, 0)], "cada toque no botão Xbox alterna entre o jogo e o launcher");
        Is(Play((guide, 2000), (0, 60)).All(x => x.Does == Shortcut.Hold) && full[^1].Does != Shortcut.Menu, "segurar, até o fim ou desistindo, não conta como toque");
        var off = new GuideWatch();
        Is(off.Step(guide, 1000, 0).Does == Shortcut.None && off.Step(0, 1100, 0).Does == Shortcut.None, "com o botão Xbox desligado nos ajustes, o toque não faz nada");
        Is(Play((guide, 200), (guide | y, 5500), (0, 60)) is [(Shortcut.Stats, 0)], "Xbox + Y dispara uma vez e não conta como segurar");
        Is(Play((y, 500), (y | guide, 5500)).Count == 0, "botão do jogo apertado antes não vira atalho");
        Is(Play((menu, 60), (menu | guide, 5500)) is [(Shortcut.Menu, 0)], "Menu e Xbox juntos valem mesmo se o Menu chegar primeiro");
        Is(Play((guide, 100), (guide | up, 700)).Count(x => x.Does == Shortcut.VolumeUp) is >= 3 and <= 5, "volume repete enquanto segura");

        var power = new ChargeWatch();
        Is(string.Join(" ", new[] { 0, 3, 3, 2, 1, 1, 1, 0, 1, 0, 0, 4 }.Where(power.News)) == "3 2 1 0 4", "bateria: conta só o que mudou, e carga baixa na segunda leitura");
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
            using var note = new Note();
            note.Say("A bateria do controle está baixa", 0, true);
            note.Say("O notebook saiu da tomada e vai render menos", gone);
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
        none.Look();
        Is(none.Main(0) is null, "esperando a loja, não confunde um programa do Windows com o jogo");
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
        Is(m.Held == "gpu", "diz que a placa de vídeo segurou o FPS");
        Is(Engines.Top([("pid_1_luid_0x0_0xA_phys_0_eng_0_engtype_3D", 61.2), ("pid_2_luid_0x0_0xA_phys_0_eng_0_engtype_3D", 30), ("pid_1_luid_0x0_0xB_phys_0_eng_0_engtype_3D", 40), ("pid_3_luid_0x0_0xA_phys_0_eng_5_engtype_VideoDecode", 99)]) == 91 && Engines.Top([]) == -1, "uso da placa: soma os programas no mesmo motor, sem contar vídeo");
        List<string> Told(int seconds, Func<int, (Machine Pc, int Cpu, bool Battery)> at) { var alarm = new Alarm(); return [.. Enumerable.Range(0, seconds).Select(i => { var x = at(i); return alarm.Next(x.Pc, x.Cpu, x.Battery) is { } t ? $"{i} {t.Split(' ')[0]}" : null; }).OfType<string>()]; }
        Is(Told(200, i => (Pc(.3, 88), 99, i > 5)).SequenceEqual(["6 O", "17 Só", "29 Placa", "59 Processador"]) && Told(200, i => (Pc(), 80, true)).Count == 0 && Told(200, i => (Pc(i % 9 == 0 ? 2 : .3, i % 29 == 0 ? 80 : 90), i % 50 == 0 ? 90 : 99, false)).Count == 0, "avisa uma vez de cada, um por vez, e não por um pico: " + string.Join(", ", Told(200, i => (Pc(.3, 88), 99, i > 5))));
        string Held(int cap, double fps, Machine pc) { var one = new MatchLog("x", cap); for (int i = 0; i < 70; i++) one.Add(fps > 0 ? Second(fps, fps) : null, pc, true); return one.Finish()!.Held; }
        Is(Held(60, 59.7, Pc()) == "limit" && Held(120, 70, Pc() with { Gpu = 60 }) == "other" && Held(120, 70, Pc() with { Gpu = 60, Cpu = 97 }) == "cpu" && Held(120, 0, Pc() with { Gpu = -1 }) == "" && Held(120, 70, Pc() with { Gpu = 89 }) == "",
            "quem segura o FPS: limite, processador, folga na placa ou sem como dizer");
        Is(JsonSerializer.Deserialize<Match>("{\"Seconds\":90,\"Line\":[],\"Slow\":[]}") is { Seconds: 90, Held: "" }, "partidas antigas continuam abrindo");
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

        var big = Directory.CreateTempSubdirectory("mt-disco").FullName;
        try
        {
            var small = "";
            File.WriteAllBytes(Path.Combine(big, "pequeno"), new byte[1000]);
            try { Drives.Speed(big); } catch (InvalidOperationException e) { small = e.Message; }
            File.WriteAllBytes(Path.Combine(big, "grande"), new byte[(64 << 20) + 7]);
            var speed = Drives.Speed(big);
            Is(small != "" && speed is > 5 and < 100000, $"mede a leitura do disco: {speed:0} MB/s");
        }
        finally { Directory.Delete(big, true); }
        Is(Drives.Verdict(60, 130) == Drives.Verdict(120, 0) && Drives.Verdict(50, 130).Contains("130") && Drives.Verdict(38, 40) != Drives.Verdict(120, 0), "velocidade: só avisa quando cai demais ou é lenta para um HD");

        Game Named(string name, int? daysAgo = null, bool favorite = false) => new() { Name = name, LastPlayed = daysAgo is { } d ? DateTime.Now.AddDays(-d) : null, Favorite = favorite };
        Is(string.Join(" ", Library.Sorted([Named("novo"), Named("velho", 9), Named("ontem", 1), Named("favorito", 30, true), Named("outro")]).Select(g => g.Name)) == "favorito ontem velho novo outro",
            "favoritos primeiro, depois os jogados há menos tempo");
    }

    static void Quality(string tmp)
    {
        // o começo dos arquivos de verdade, com comentário, acento e a mesma chave em outra seção
        string root = Path.Combine(tmp, "jogos"), gow = Path.Combine(root, "gow", "GoW.exe"), ini = Path.Combine(root, "gow", "settings.ini"), kept = Path.Combine(tmp, "originais", "a.ini");
        string bat = Path.Combine(root, "bat", "Binaries", "Win64", "BatmanAK.exe"), sys = Path.Combine(root, "bat", "BmGame", "Config", "BmSystemSettings.ini");
        const string before = "[Settings]\r\nMonitor=0\r\nDLSSQuality=Balanced          ; Values: Off, Performance\r\nFSRQuality=Off                ; Values: Off\r\nRenderScale=100\r\nPreset=Original               ; Valores é\r\nTextureQuality=High           ; Values: Min\r\nShadowQuality=Ultra";
        Directory.CreateDirectory(Path.GetDirectoryName(ini)!);
        Directory.CreateDirectory(Path.GetDirectoryName(sys)!);
        Analysis.Docs = Path.Combine(tmp, "usuario", "Documentos"); // o Batman guarda parte dos ajustes em Documentos
        File.WriteAllText(ini, before);
        var tune = new Tune { Goal = 60, Level = 0 };
        Pc intel = new(0, 0), dell = new(6, 30);
        // como a biblioteca faz: grava o nível e anota o que mudou
        string[] wrote = [];
        void Put(string exe, Tune t, Pc pc) { var r = Tuner.For(exe)!; var values = Tuner.Values(r, t, pc); Tuner.Apply(r.At(exe), kept, wrote, values); wrote = [.. values.Keys]; }
        Put(gow, tune, intel);
        var low = File.ReadAllText(ini);
        Is(low.Contains("FSRQuality=Performance                ; Values: Off") && low.Contains("DLSSQuality=Off          ;") && low.Contains("TextureQuality=Min ") && low.EndsWith("ShadowQuality=Low") && low.Contains("Valores é"), "vídeo integrado: nível mínimo com FSR, sem mexer no resto do arquivo");
        tune.Level = 3;
        Put(gow, tune, dell);
        Is(File.ReadAllText(ini) is var high && high.Contains("DLSSQuality=Quality") && high.Contains("FSRQuality=Off") && high.Contains("TextureQuality=High"), "placa RTX: nível alto com DLSS");
        File.WriteAllText(ini, File.ReadAllText(ini).Replace("Monitor=0", "Monitor=1")); // o jogador mudou outra coisa no meio
        Tuner.Restore(Tuner.For(gow)!.At(gow), kept, wrote);
        Is(File.ReadAllText(ini) == before.Replace("Monitor=0", "Monitor=1") && !File.Exists(kept), "devolve os ajustes originais e mantém o que o jogador mudou");

        File.WriteAllText(sys, "[SystemSettings]\r\nMaxFPS=30.000000\r\nMotionBlur=True\r\nMotionBlurPause=True\r\nTextureResolution=2\r\nDefaultMaxFPS=30.000000\r\n\r\n[SystemSettingsMobile]\r\nMotionBlur=True\r\nMaxFPS=30.000000\r\n");
        Put(bat, new() { Goal = 90, Level = 2 }, new(2, 0));
        Is(File.ReadAllText(sys) == "[SystemSettings]\r\nMaxFPS=90.000000\r\nMotionBlur=True\r\nMotionBlurPause=True\r\nTextureResolution=0\r\nDefaultMaxFPS=30.000000\r\n\r\n[SystemSettingsMobile]\r\nMotionBlur=True\r\nMaxFPS=30.000000\r\n", "Batman: solta o limite de FPS, texturas cabem na placa e as outras seções ficam iguais");
        Tuner.Restore(Tuner.For(bat)!.At(bat), kept, wrote);
        wrote = [];

        // o segundo arquivo do Batman: UTF-16 sem marca, com os mesmos ajustes em outros nomes
        var gfx = Path.Combine(Analysis.Docs, @"WB Games\Batman Arkham Knight\GFXSettings.BatmanArkhamKnight.xml");
        var utf16 = new System.Text.UnicodeEncoding(false, false);
        const string options = "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n<A Value=\"Batman®\" />\n<OPTION Name=\"Texture_Resolution\" Registered=\"True\" Type=\"Integer\" Value=\"2\">\n\t<RANGE MinValue=\"0\" />\n</OPTION>\n<OPTION Name=\"Vsync\" Registered=\"True\" Type=\"Bool\" Value=\"true\" />\n<OPTION Name=\"MotionBlur\" Registered=\"True\" Type=\"Bool\" Value=\"true\" />\n";
        Directory.CreateDirectory(Path.GetDirectoryName(gfx)!);
        File.WriteAllText(gfx, options, utf16);
        Put(bat, new() { Goal = 60, Level = 0 }, intel);
        Is(File.ReadAllText(gfx, utf16) == options.Replace("Value=\"2\"", "Value=\"0\"").Replace("\"MotionBlur\" Registered=\"True\" Type=\"Bool\" Value=\"true\"", "\"MotionBlur\" Registered=\"True\" Type=\"Bool\" Value=\"false\""), "Batman: repete os ajustes no segundo arquivo do jogo, sem mexer no resto");
        Is(Enumerable.Range(0, 5).All(l => !Tuner.Values(Tuner.For(bat)!, new() { Goal = 60, Level = l }, dell).ContainsKey("ScreenPercentage")), "Batman: não mexe no ajuste que apaga a cena");
        Tuner.Restore(Tuner.For(bat)!.At(bat), kept, wrote);
        Is(File.ReadAllBytes(gfx).SequenceEqual(utf16.GetBytes(options)), "Batman: o segundo arquivo volta igual");
        // Cyberpunk: cada lista guarda a escolha e a posição dela, e as duas precisam combinar
        wrote = [];
        Analysis.Local = Path.Combine(tmp, "usuario", "Local");
        string cp = Path.Combine(root, "cp", "bin", "x64", "Cyberpunk2077.exe"), cpFile = Tuner.For(cp)!.At(cp).File;
        static string Opt(string name, string value, string rest = "") => $"{{\n \"name\": \"{name}\",\n \"type\": \"x\",\n \"value\": {value}{rest}\n}}";
        var menu = "{\n\"data\": [\n" + string.Join(",\n", Opt("QuickPresets", "\"Ray Tracing Low\"", ",\n \"index\": 6"), Opt("RayTracing", "true", ",\n \"default_value\": false"), Opt("DLSS", "\"Auto\"", ",\n \"index\": 0"),
            Opt("TextureQuality", "\"High\"", ",\n \"index\": 2,\n \"default_index\": 2,\n \"values\": [\n \"Low\",\n \"Medium\",\n \"High\"\n ]"), Opt("Anisotropy", "16", ",\n \"index\": 3,\n \"values\": [\n 1,\n 4,\n 8,\n 16\n ]"),
            Opt("AmbientOcclusion", "\"High\"", ",\n \"index\": 1,\n \"values\": [\n \"Low\",\n \"High\"\n ]"), Opt("Gamma", "1.0")) + "\n]\n}";
        Directory.CreateDirectory(Path.GetDirectoryName(cpFile)!);
        File.WriteAllText(cpFile, menu);
        string Menu(string name) { using var d = System.Text.Json.JsonDocument.Parse(File.ReadAllText(cpFile)); var o = d.RootElement.GetProperty("data").EnumerateArray().First(o => o.GetProperty("name").GetString() == name); return o.GetProperty("value") + (o.TryGetProperty("index", out var i) ? "#" + i : ""); }
        Put(cp, new() { Goal = 60, Level = 0 }, dell);
        Is(string.Join(' ', new[] { "QuickPresets", "RayTracing", "DLSS", "TextureQuality", "Anisotropy", "Gamma" }.Select(Menu)) == "Custom#0 False Performance#4 Low#0 1#0 1.0", "Cyberpunk: troca a escolha e a posição dela, sem ray tracing");
        Is(Menu("AmbientOcclusion") == "High#1", "Cyberpunk: escolha que esta versão não tem fica como estava");
        Put(cp, new() { Goal = 60, Level = 3 }, dell);
        Is(Menu("DLSS") == "Quality#2" && Menu("Anisotropy") == "16#3" && Menu("TextureQuality") == "High#2", "Cyberpunk: sobe de nível a partir dos originais");
        Tuner.Restore(Tuner.For(cp)!.At(cp), kept, wrote);
        Is(File.ReadAllText(cpFile) == menu, "Cyberpunk: o arquivo volta igual");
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

    /// Um jogo falso de cada motor, com o ajuste no formato dele.
    static void Cuts(string tmp)
    {
        string root = Path.Combine(tmp, "motores"), kept = Path.Combine(tmp, "originais", "cortes.ini");
        Analysis.Local = Path.Combine(tmp, "usuario", "Local");
        Analysis.Docs = Path.Combine(tmp, "usuario", "Documentos");
        string Fake(string file, string text = "") { file = Path.Combine(root, file); Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, text); return file; }
        static Found Look(string dir, string exe) => Analysis.Look(dir, exe, new(0, 0));
        // liga tudo, confere, desliga metade e volta ao original
        (string All, bool Back) Trip(Found f)
        {
            var file = f.At!.File;
            var before = File.Exists(file) ? File.ReadAllBytes(file) : null;
            Dictionary<string, string> all = [];
            foreach (var (k, v) in f.Cuts.Values.SelectMany(x => x)) all[k] = v;
            Tuner.Apply(f.At, kept, [], all);
            var on = Tuner.Read(file);
            Tuner.Apply(f.At, kept, all.Keys, f.Cuts["blur"]);
            var some = Tuner.Read(file);
            Tuner.Restore(f.At, kept, f.Cuts["blur"].Keys);
            var back = File.Exists(file) ? File.ReadAllBytes(file) : null;
            return (on, on != some && (before is null ? back is null : back != null && before.SequenceEqual(back)) && !File.Exists(kept));
        }

        // Unreal 3, com os ajustes na pasta do jogo
        const string group = "(MinLODSize=128,MaxLODSize=1024,LODBias=0,MinMagFilter=Linear,MipFilter=Linear)";
        var exe3 = Fake(@"u3\Binaries\Win64\Heroi.exe");
        Fake(@"u3\HeroiGame\CookedPCConsole\a.upk");
        var ini3 = Fake(@"u3\HeroiGame\Config\HeroiSystemSettings.ini", $"[SystemSettings]\r\nDepthOfField=True\r\nMotionBlur=True\r\nSpeedTreeLeaves=True\r\nResX=1920\r\nTEXTUREGROUP_World={group}\r\nTEXTUREGROUP_Character={group}\r\nTEXTUREGROUP_UI={group}\r\n\r\n[SystemSettingsMobile]\r\nDepthOfField=True\r\n");
        var u3 = Look(Path.Combine(root, "u3"), exe3);
        Is(u3.Engine == "Unreal Engine 3" && new[] { "dof", "blur", "grass", "pixel", "clay" }.All(u3.Cuts.ContainsKey) && !u3.Cuts.ContainsKey("fog") && !u3.Cuts.ContainsKey("light"), "Unreal 3: só oferece o que existe no arquivo do jogo");
        var (on3, back3) = Trip(u3);
        Is(on3.Contains("DepthOfField=False") && on3.Contains("[SystemSettingsMobile]\r\nDepthOfField=True") && on3.Contains("TEXTUREGROUP_World=(MinLODSize=1,MaxLODSize=64,LODBias=0,MinMagFilter=Point,")
            && on3.Contains("TEXTUREGROUP_Character=(MinLODSize=1,MaxLODSize=16,") && on3.Contains("TEXTUREGROUP_UI=" + group) && back3, "Unreal 3: texturas pixeladas e massinha, menus intactos, e volta igual");

        // Unreal 3 com os ajustes em Documentos: dois jogos da mesma série
        var exeB = Fake(@"Serie 2\Binaries\Win32\Serie.exe");
        Fake(@"Serie 2\SagaGame\CookedPCConsole\a.upk");
        foreach (var d in new[] { "Serie 2", "Serie 3" })
        {
            var f = Path.Combine(Analysis.Docs, "My Games", d, "SagaGame", "Config", "SagaEngine.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, "[SystemSettings]\r\nMotionBlur=True\r\nDepthOfField=True\r\n", System.Text.Encoding.Unicode);
        }
        var saga = Look(Path.Combine(root, "Serie 2"), exeB);
        Is(saga.At?.File.Contains(@"\Serie 2\") == true && Trip(saga) is ({ } onB, true) && onB.Contains("MotionBlur=False"), "Unreal 3 em Documentos: acha o jogo certo da série e respeita UTF-16");

        // Unreal 4 e 5: o ajuste é acrescentado, e o arquivo pode nem existir
        var exe4 = Fake(@"u4\Aventura\Binaries\Win64\Aventura-Win64-Shipping.exe");
        Is(Look(Path.Combine(root, "u4"), exe4) is { At: null, Why: Analysis.Later }, "Unreal 4: pede para abrir o jogo uma vez antes");
        var config = Path.Combine(Analysis.Local, "Aventura", "Saved", "Config", "WindowsNoEditor");
        Directory.CreateDirectory(config);
        var u4 = Look(Path.Combine(root, "u4"), exe4);
        Is(u4.Engine == "Unreal Engine 4" && !u4.Cuts.ContainsKey("light") && Trip(u4) is ({ } on4, true) && on4.StartsWith("[SystemSettings]\r\n") && on4.Contains("\r\ngrass.DensityScale=0"), "Unreal 4: cria o arquivo e o apaga ao voltar");
        foreach (var text in new[] { "[Core.System]\r\nPaths=../../../Engine/Content\r\n\r\n", "[Core.System]\nPaths=a", "[SystemSettings]\r\nr.VSync=1\r\nr.MotionBlurQuality=4\r\n\r\n[Core.System]\r\nPaths=a\r\n" })
        {
            File.WriteAllText(Path.Combine(config, "Engine.ini"), text);
            var (on, back) = Trip(Look(Path.Combine(root, "u4"), exe4));
            Is(on.Contains("r.MotionBlurQuality=0") && !on.Contains("r.MotionBlurQuality=4") && on.Split("[SystemSettings]").Length == 2 && on.Contains("Paths=") && back, "Unreal 4: grava na seção certa e volta igual, " + text.Length + " letras");
        }

        File.WriteAllText(Path.Combine(config, "Engine.ini"), "[Core.System]\r\nPaths=a\r\n");
        Tuner.Apply(u4.At!, kept, [], Analysis.Shaders);
        Is(Tuner.Read(u4.At!.File) is var warm && warm.IndexOf("r.CreateShadersOnLoad=1") > warm.IndexOf("[SystemSettings]") && warm.Contains("[SystemSettings]"), "Unreal 4: pede os shaders no carregamento");
        Tuner.Restore(u4.At!, kept, Analysis.Shaders.Keys);
        Is(File.ReadAllText(u4.At!.File) == "[Core.System]\r\nPaths=a\r\n", "Unreal 4: os shaders voltam a ser como o jogo quer");

        // Cities: Skylines II: cada grupo é um bloco com o nome no fim
        var exeC = Fake(@"cs2\Cities2.exe");
        Directory.CreateDirectory(Path.Combine(root, "cs2", "Cities2_Data"));
        var coc = Path.Combine(tmp, "usuario", @"LocalLow\Colossal Order\Cities Skylines II\Settings.coc");
        Directory.CreateDirectory(Path.GetDirectoryName(coc)!);
        File.WriteAllText(coc, "Graphics Settings\n{\n    \"qualitySettings\": [\n        {\n            \"enabled\": true,\n            \"@type\": \"Game.Settings.FogQualitySettings\"\n        },\n        {\n            \"enabled\": true,\n            \"sampleCount\": 8,\n            \"@type\": \"Game.Settings.MotionBlurQualitySettings\"\n        }\n    ],\n    \"vSync\": true\n}\n");
        var cs = Look(Path.Combine(root, "cs2"), exeC);
        Tuner.Apply(cs.At!, kept, [], cs.Cuts["blur"]);
        Is(Tuner.Read(coc) is var once && once.Contains("\"enabled\": true,\n            \"@type\": \"Game.Settings.Fog") && once.Contains("\"enabled\": false,\n            \"sampleCount\""), "Cities: muda só o bloco certo");
        Tuner.Restore(cs.At!, kept, cs.Cuts["blur"].Keys);
        Is(!cs.Cuts.ContainsKey("noshade") && Trip(cs).Back, "Cities: volta igual");

        // proteção contra trapaça e motor desconhecido: só a resolução da tela
        var exeG = Fake(@"online\Arena\Binaries\Win64\Arena-Win64-Shipping.exe");
        Fake(@"online\EasyAntiCheat\Settings.json");
        Directory.CreateDirectory(Path.Combine(Analysis.Local, "Arena", "Saved", "Config", "Windows"));
        Is(Look(Path.Combine(root, "online"), exeG) is { At: null } g && g.Cuts.Keys.All(k => k == Analysis.Screen) && g.Why.Contains("trapaça"), "com proteção contra trapaça, não mexe nos arquivos");
        Is(Look(Path.Combine(root, "nada"), Fake(@"nada\jogo.exe")) is { At: null, Engine: "Não reconhecido" }, "motor desconhecido não inventa ajuste");
        Fake(@"uni\Jogo_Data\globalgamemanagers");
        Is(Look(Path.Combine(root, "uni"), Fake(@"uni\Jogo.exe")).Engine == "Unity", "reconhece Unity");
        Is(Analysis.All.Select(c => c.Id).Distinct().Count() == Analysis.All.Length, "cada corte tem um nome só");

        static Display.Mode M(int w, int h, int hz, int bits = 32) => new() { Width = w, Height = h, Hz = hz, Bits = bits };
        Display.Mode[] modes = [M(640, 480, 60), M(1280, 720, 60), M(1280, 720, 120), M(1366, 768, 60), M(1600, 900, 120), M(1024, 768, 60), M(1920, 1080, 120)];
        Is(Display.Pick(M(1920, 1080, 120), modes) is { Width: 1280, Height: 720, Hz: 120 } && Display.Pick(M(1366, 768, 60), modes) is null && Display.Pick(M(1920, 1200, 60), modes) is null, "tela: perto de 720 linhas, no mesmo formato");
    }

    /// O caso mais comum: jogo sem nenhum corte e sem nível.
    static void NothingToChange()
    {
        var lib = (Library)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Library)); // sem ler nem gravar a biblioteca de verdade
        typeof(Library).GetField("C")!.SetValue(lib, new Config());
        Is(lib.Quality(new(), Settings.Defaults()[0], @"C:\nenhum-jogo\jogo.exe", (_, _, _, _) => { }) is (false, { Length: 0 }), "jogo sem cortes abre como está");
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
            other.Refresh();
            var used = other.WorkingSet64;
            var watch = Stopwatch.StartNew();
            var failing = Drives.Failing();
            Is(watch.ElapsedMilliseconds < 5000, $"lê as falhas de disco do Windows em {watch.ElapsedMilliseconds} ms ({(failing ? "há" : "sem")} falhas no último dia)");
            var (faults, lastFault) = Drives.Faults();
            Is(faults == 0 == (lastFault == null) && (!failing || faults > 0), $"conta as falhas de disco do mês: {faults}");
            Is(Ultra.Programs().All(a => a.Name != "" && (a.Path.StartsWith(@"shell:AppsFolder\") || File.Exists(a.Path))), "sabe por onde reabrir cada programa com janela");
            var (free, heavy) = Ultra.Crowd();
            Is(free > 0 && heavy.Length <= 2 && heavy.All(h => h.Bytes > 700L << 20 && h.Name != "" && h.Id != Process.GetCurrentProcess().ProcessName), $"aviso de memória só aponta programas pesados com janela ({heavy.Length} agora)");
            var freed = Ultra.FreeMemory(@"C:\nenhum-jogo");
            other.Refresh();
            Is(!other.HasExited && other.WorkingSet64 < used, $"programas parados devolvem memória sem fechar: {freed / (1 << 20)} MB");
        }
        finally { Ultra.RestoreOthers(); other.Kill(); }

        for (int i = 0; i < 30 && Engines.Busy() < 0; i++) Thread.Sleep(100);
        Is(Engines.Busy() is >= -1 and <= 100, $"lê o uso da placa pelo Windows ({Engines.Busy()}%)"); // o GitHub não tem placa: -1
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
