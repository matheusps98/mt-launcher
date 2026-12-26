using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Hit = System.Text.RegularExpressions.Match;

/// Algo que o jogo pode deixar de desenhar. Cost é quanto a imagem perde: 1 quase nada, 2 um pouco, 3 muito.
record Cut(string Id, int Cost, string Name, string Help);

/// Como o arquivo de ajustes é escrito. No Unreal 4 e 5 o ajuste não vem no arquivo: é acrescentado.
enum Layout { Ini, Unreal, Cities, Cyberpunk }

/// Onde o jogo guarda a qualidade.
record Spot(string File, string Section, Layout Form = Layout.Ini);

/// O que a análise descobriu: o que dá para tirar deste jogo, o que gravar para isso e, se não der, por quê.
record Found(string Engine, Spot? At, Dictionary<string, Dictionary<string, string>> Cuts, string Why = "");

/// Descobre o motor do jogo e o que ele permite simplificar.
static class Analysis
{
    public const string Screen = "screen"; // vale para qualquer jogo: é a tela do Windows que muda

    public static readonly Cut[] All =
    [
        new("dof", 1, "Tirar profundidade de campo", "O fundo deixa de ficar desfocado."),
        new("blur", 1, "Tirar desfoque de movimento", "A imagem não borra quando a câmera gira."),
        new("lens", 1, "Tirar brilho e efeitos de lente", "Sem halo nas luzes, granulado e reflexo de câmera."),
        new("edge", 2, "Tirar suavização de bordas", "Os contornos ficam serrilhados."),
        new("ao", 2, "Tirar sombra de contato", "Cantos e objetos encostados perdem um pouco de volume."),
        new("ssr", 2, "Tirar reflexos", "Água e chão molhado não refletem a cena."),
        new("fog", 2, "Tirar névoa e raios de luz", "O ar fica limpo, e as nuvens podem sumir."),
        new("shade", 2, "Simplificar sombras", "As sombras ficam borradas e aparecem só de perto."),
        new("tex", 2, "Texturas mais leves", "Perdem nitidez de perto e gastam bem menos memória."),
        new("fx", 2, "Menos partículas", "Fumaça, chuva, faíscas e marcas no chão diminuem."),
        new("noshade", 3, "Tirar sombras", "Nada projeta sombra em movimento."),
        new("light", 3, "Tirar luz indireta", "Interiores ficam mais escuros. Costuma pesar muito em jogos novos."),
        new("grass", 3, "Tirar grama e folhas", "O chão fica liso, e as árvores, mais peladas."),
        new("far", 3, "Detalhar só de perto", "Objetos distantes ficam simples ou somem."),
        new("pixel", 3, "Texturas pixeladas", "Paredes, chão e plantas ficam borrados ou quadriculados."),
        new("clay", 3, "Personagens de massinha", "Rostos e roupas quase sem textura, com modelos simples."),
        new("res", 3, "Resolução 3D pela metade", "A cena fica borrada, mas os menus continuam nítidos."),
        new(Screen, 3, "Tela em baixa resolução", "O Windows baixa a resolução da tela só enquanto o jogo está aberto. Serve para qualquer jogo."),
    ];

    // Unreal 4 e 5: nomes oficiais dos ajustes do motor. O que uma versão não tem é ignorado por ela.
    static readonly Dictionary<string, string> Unreal = new()
    {
        ["dof"] = "r.DepthOfFieldQuality=0",
        ["blur"] = "r.MotionBlurQuality=0",
        ["lens"] = "r.BloomQuality=0 r.LensFlareQuality=0 r.SceneColorFringeQuality=0 r.FilmGrain=0",
        ["edge"] = "r.PostProcessAAQuality=0 r.AntiAliasingMethod=0",
        ["ao"] = "r.AmbientOcclusionLevels=0",
        ["ssr"] = "r.SSR.Quality=0 r.Lumen.Reflections.Allow=0",
        ["fog"] = "r.VolumetricFog=0 r.LightShaftQuality=0 r.VolumetricCloud=0",
        ["shade"] = "r.Shadow.MaxResolution=512 r.Shadow.MaxCSMResolution=512 r.Shadow.CSM.MaxCascades=1 r.Shadow.DistanceScale=0.5 r.Shadow.Virtual.Enable=0",
        ["tex"] = "r.Streaming.MipBias=1 r.Streaming.LimitPoolSizeToVRAM=1",
        ["fx"] = "r.EmitterSpawnRateScale=0.3 r.ParticleLightQuality=0 r.RefractionQuality=0 fx.Niagara.QualityLevel=0",
        ["noshade"] = "r.ShadowQuality=0",
        ["light"] = "r.Lumen.DiffuseIndirect.Allow=0",
        ["grass"] = "grass.DensityScale=0 foliage.DensityScale=0",
        ["far"] = "r.ViewDistanceScale=0.4 foliage.LODDistanceScale=0.5",
        ["pixel"] = "r.Streaming.MipBias=5 r.MipMapLODBias=5 r.MaxAnisotropy=0",
        ["clay"] = "r.MaterialQualityLevel=0 r.DetailMode=0 r.SkeletalMeshLODBias=2 r.StaticMeshLODDistanceScale=3 r.SSS.Quality=0",
        ["res"] = "r.ScreenPercentage=50",
    };

    /// Unreal 4 e 5 criam cada shader na hora em que ele aparece, e o jogo trava um instante. Isto adianta para o carregamento
    /// e guarda em disco os que já foram usados. No Unreal 3 já é assim.
    public static readonly Dictionary<string, string> Shaders = Pairs("r.CreateShadersOnLoad=1 niagara.CreateShadersOnLoad=1 D3D12.PSO.DiskCache=1 D3D12.PSO.DriverOptimizedDiskCache=1");

    // Unreal 3: seção [SystemSettings]. As texturas de cada grupo entram em Old().
    // Sem ScreenPercentage: no Batman, até 99% já apaga quase toda a cena.
    static readonly Dictionary<string, string> Unreal3 = new()
    {
        ["dof"] = "DepthOfField=False",
        ["blur"] = "MotionBlur=False MotionBlurPause=False MotionBlurSkinning=0 AllowRadialBlur=False",
        ["lens"] = "Bloom=False LensFlares=False FilmGrain=False ChromaticAberration=False",
        ["edge"] = "Antialiasing=0 bAllowPostprocessMLAA=False MaxMultiSamples=1",
        ["ao"] = "AmbientOcclusion=False",
        ["ssr"] = "Reflections=False AllowImageReflections=False AllowImageReflectionShadowing=False",
        ["fog"] = "FogVolumes=False bAllowLightShafts=False bEnableVolumetricLighting=False",
        ["shade"] = "ShadowQuality=0 MaxShadowResolution=256 MaxWholeSceneDominantShadowResolution=512 ShadowFilterQualityBias=-1",
        ["tex"] = "TextureResolution=0",
        ["fx"] = "ParticleLODBias=2 Distortion=False DropParticleDistortion=True DynamicDecals=False UnbatchedDecals=False bEnableRainFX=False bEnableInteractiveSmoke=False bEnableInteractivePaperDebris=False bAllowFracturedDamage=False",
        ["noshade"] = "DynamicShadows=False LightEnvironmentShadows=False bAllowWholeSceneDominantShadows=False",
        ["grass"] = "SpeedTreeLeaves=False SpeedTreeFronds=False",
        ["far"] = "MaxDrawDistanceScale=0.500000 DecalCullDistanceScale=0.500000 LevelOfDetail=0",
        ["pixel"] = "TextureResolution=0 MaxAnisotropy=1",
        ["clay"] = "SkeletalMeshLODBias=2 DetailMode=0 bAllowHighQualityMaterials=False AllowSubsurfaceScattering=False",
    };

    // Cities: Skylines II: os mesmos valores que o jogo grava quando o menu está no mais baixo.
    static readonly Dictionary<string, string> Cities = new()
    {
        ["dof"] = "DepthOfFieldQualitySettings.enabled=false",
        ["blur"] = "MotionBlurQualitySettings.enabled=false",
        ["edge"] = "AntiAliasingQualitySettings.antiAliasingMethod=\"None\"",
        ["ao"] = "SSAOQualitySettings.enabled=false",
        ["ssr"] = "SSRQualitySettings.enabled=false",
        ["fog"] = "FogQualitySettings.enabled=false VolumetricsQualitySettings.enabled=false CloudsQualitySettings.volumetricCloudsEnabled=false CloudsQualitySettings.distanceCloudsEnabled=false CloudsQualitySettings.volumetricCloudsShadows=false CloudsQualitySettings.distanceCloudsShadows=false",
        ["noshade"] = "ShadowsQualitySettings.enabled=false",
        ["light"] = "SSGIQualitySettings.enabled=false",
        ["far"] = "LevelOfDetailQualitySettings.levelOfDetail=0.25",
        ["pixel"] = "TextureQualitySettings.mipbias=3 TextureQualitySettings.terrainMipBias=3 TextureQualitySettings.filterMode=\"Bilinear\"",
        ["res"] = "DynamicResolutionScaleSettings.enabled=true DynamicResolutionScaleSettings.minScale=0.5",
    };

    static Dictionary<string, string> GodOfWar(Pc pc) => new()
    {
        ["blur"] = "MotionBlur=0",
        ["lens"] = "FilmGrain=0",
        ["ao"] = "Preset=Custom OcclusionQuality=Disable",
        ["ssr"] = "Preset=Custom ReflectionQuality=Disable",
        ["fog"] = "Preset=Custom AtmosphereQuality=Low",
        ["shade"] = "Preset=Custom ShadowQuality=Low",
        ["tex"] = "Preset=Custom TextureQuality=Low",
        ["far"] = "Preset=Custom ModelQuality=Original",
        ["pixel"] = "Preset=Custom TextureQuality=Min FilterQuality=Min",
        ["res"] = pc.Gen >= 20 ? "DLSSQuality=UltraPerformance FSRQuality=Off" : "DLSSQuality=Off FSRQuality=Performance",
    };

    // Os cortes de imagem precisam da predefinição em Custom, senão o jogo volta à que estava escolhida.
    static Dictionary<string, string> Cyberpunk(Pc pc) => new()
    {
        ["dof"] = "DepthOfField=false",
        ["blur"] = "MotionBlur=Off",
        ["lens"] = "FilmGrain=false ChromaticAberration=false LensFlares=false",
        ["ao"] = "QuickPresets=Custom#0 AmbientOcclusion=Off ContactShadows=false",
        ["ssr"] = "QuickPresets=Custom#0 ScreenSpaceReflectionsQuality=Off RayTracedReflections=false MirrorQuality=Low",
        ["fog"] = "QuickPresets=Custom#0 VolumetricFogResolution=Low VolumetricCloudsQuality=Off",
        ["shade"] = "QuickPresets=Custom#0 ShadowMeshQuality=Low LocalShadowsQuality=Low CascadedShadowsRange=Low CascadedShadowsResolution=Low DistantShadowsResolution=Low",
        ["tex"] = "QuickPresets=Custom#0 TextureQuality=Low",
        ["far"] = "QuickPresets=Custom#0 LODPreset=Low",
        ["res"] = "QuickPresets=Custom#0 " + (pc.Gen >= 20 ? "ResolutionScaling=DLSS#1 DLSS=Performance#4" : "ResolutionScaling=FSR2#1 FSR2=Performance#3"),
    };

    // trocadas no autoteste
    public static string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static string Docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    public const string Later = "Abra o jogo uma vez para ele criar o arquivo de ajustes e volte aqui.";
    static readonly Regex Guard = new(@"easyanticheat|battleye|anti-?cheat|start_protected_game|nprotect|gameguard|riot games", RegexOptions.IgnoreCase);

    /// Nomes até o terceiro nível da pasta. Num HD externo isso leva segundos, então cada pasta é lida uma vez só.
    static readonly ConcurrentDictionary<string, string[]> Seen = new(StringComparer.OrdinalIgnoreCase);
    static string[] Near(string root, string exe) => Seen.GetOrAdd(exe, _ =>
    [
        .. Directory.EnumerateFileSystemEntries(root, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, AttributesToSkip = 0 }).Select(f => Path.GetRelativePath(root, f)),
        .. Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(exe)!).Select(f => Path.GetFileName(f)),
    ]);

    public static Found Look(string root, string exe, Pc pc)
    {
        var near = Near(root, exe);
        var found = Engine(root, exe, near, pc);
        // Em jogo on-line, tirar grama ou sombra é vantagem, e a proteção pode banir a conta.
        if (near.Append(exe).Any(n => Guard.IsMatch(n)))
            found = new(found.Engine, null, [], "Este jogo tem proteção contra trapaça. Mudar os arquivos dele pode banir sua conta, então aqui só dá para baixar a resolução da tela.");
        if (Display.Smaller() is { } m)
        {
            // sem isto, um jogo em janela sem bordas continuaria do tamanho antigo e sobraria para fora da tela
            var text = found.At is { Form: Layout.Ini } at ? Tuner.Read(at.File) : "";
            found.Cuts[Screen] = Pairs($"ResX={m.Width} ResY={m.Height} WindowWidth={m.Width} WindowHeight={m.Height}").Where(x => text != "" && Tuner.Get(found.At!, text, x.Key) != null).ToDictionary();
        }
        return found;
    }

    static Found Engine(string root, string exe, string[] near, Pc pc)
    {
        Hit? Named(string pattern) => near.Select(n => Regex.Match(n, pattern, RegexOptions.IgnoreCase)).FirstOrDefault(m => m.Success);

        if (Path.GetFileName(exe).Equals("GoW.exe", StringComparison.OrdinalIgnoreCase))
            return Fit("Motor da Santa Monica", Tuner.For(exe)!.At(exe), GodOfWar(pc));
        if (Path.GetFileName(exe).Equals("Cyberpunk2077.exe", StringComparison.OrdinalIgnoreCase))
            return Fit("REDengine", Tuner.For(exe)!.At(exe), Cyberpunk(pc));
        if (Named(@"^Cities2_Data$") != null)
            return Fit("Unity", new(Path.Combine(Path.GetDirectoryName(Local)!, @"LocalLow\Colossal Order\Cities Skylines II\Settings.coc"), "", Layout.Cities), Cities);

        // Unreal 3: <Nome>Game\CookedPC..., com os ajustes na pasta do jogo ou em Documentos\My Games
        if (Named(@"^(.*\\)?([^\\]+)Game\\CookedPC\w*$") is { } old)
        {
            string name = old.Groups[2].Value, here = Path.Combine(root, Path.GetDirectoryName(old.Value)!, "Config"), mine = Path.Combine(Docs, "My Games");
            var saved = Directory.Exists(mine) ? Directory.GetDirectories(mine).Where(d => File.Exists(Path.Combine(d, name + "Game", "Config", name + "Engine.ini"))).ToArray() : [];
            // jogos da mesma série usam o mesmo nome por dentro: na dúvida, não mexe em nenhum
            static string Plain(string s) => Regex.Replace(Path.GetFileName(s.TrimEnd('\\')), @"[\W_]", "").ToLowerInvariant();
            if (saved.Length > 1) saved = [.. saved.Where(d => Plain(d) == Plain(root))];
            var files = new[] { Path.Combine(here, name + "SystemSettings.ini") }.Concat(saved.Select(d => Path.Combine(d, name + "Game", "Config", name + "Engine.ini")));
            return files.FirstOrDefault(File.Exists) is { } ini ? Fit("Unreal Engine 3", new(ini, "SystemSettings"), Unreal3) : new("Unreal Engine 3", null, [], Later);
        }

        // Unreal 4 e 5: <Projeto>\Binaries\Win64\...-Shipping.exe
        if (Regex.Match(exe, @"([^\\]+)\\Binaries\\Win\w+\\[^\\]+$", RegexOptions.IgnoreCase) is { Success: true } at
            && (exe.Contains("-Shipping", StringComparison.OrdinalIgnoreCase) || Named(@"\\Content\\Paks$") != null))
        {
            var config = new[] { "Windows", "WindowsNoEditor", "WinGDK", "WindowsClient" }.Select(d => Path.Combine(Local, at.Groups[1].Value, "Saved", "Config", d)).FirstOrDefault(Directory.Exists);
            var major = File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).FileMajorPart : 0;
            var engine = major is 4 or 5 ? $"Unreal Engine {major}" : config is null ? "Unreal Engine 4 ou 5" : config.EndsWith("NoEditor") ? "Unreal Engine 4" : "Unreal Engine 5";
            if (config is null) return new(engine, null, [], Later);
            var cuts = Unreal.Where(c => c.Key != "light" || !engine.EndsWith(" 4")).ToDictionary(c => c.Key, c => Pairs(c.Value));
            return new(engine, new(Path.Combine(config, "Engine.ini"), "SystemSettings", Layout.Unreal), cuts);
        }

        if (Named(@"(^|\\)UnityPlayer\.dll$|_Data\\(globalgamemanagers|mainData|data\.unity3d)$") != null)
            return new("Unity", null, [], "Cada jogo em Unity guarda a qualidade do próprio jeito, então aqui só dá para baixar a resolução da tela. Procure também a qualidade mais baixa no menu do jogo.");
        return new("Não reconhecido", null, [], "Não reconheci o motor deste jogo, então aqui só dá para baixar a resolução da tela. Procure também a qualidade mais baixa no menu do jogo.");
    }

    public static Dictionary<string, string> Pairs(string values) => values.Split(' ').Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => x[1]);

    /// Fica só com o que existe no arquivo deste jogo.
    static Found Fit(string engine, Spot at, Dictionary<string, string> cuts)
    {
        if (!File.Exists(at.File)) return new(engine, null, [], Later);
        var text = Tuner.Read(at.File);
        Dictionary<string, Dictionary<string, string>> fit = [];
        foreach (var (id, values) in cuts)
        {
            var keys = Pairs(values).Where(x => Tuner.Get(at, text, x.Key) != null).ToDictionary();
            if (cuts == Unreal3 && id is "pixel" or "clay") Old(text, at, id == "clay", keys);
            if (keys.Keys.Any(k => k != "Preset")) fit[id] = keys;
        }
        return new(engine, at, fit, fit.Count > 0 ? "" : "Não achei ajustes conhecidos no arquivo deste jogo, então aqui só dá para baixar a resolução da tela.");
    }

    /// Unreal 3 limita o tamanho das texturas por grupo. Personagens quase sem textura parecem massinha; o cenário fica quadriculado.
    static void Old(string text, Spot at, bool people, Dictionary<string, string> keys)
    {
        if (at.Form != Layout.Ini) return;
        foreach (Hit m in Regex.Matches(text, @"(?<=\n)TEXTUREGROUP_(\w+)(?=[ \t]*=)"))
        {
            var group = m.Groups[1].Value;
            if (keys.ContainsKey(m.Value) || group.StartsWith("Character") != people || Regex.IsMatch(group, "^(UI|Light|Shadow|Render|Mobile|Terrain|ImageBased|Bokeh|LOD1|Color|Sky)|LightMap|NotFiltered")) continue;
            if (Tuner.Get(at, text, m.Value) is not { } value) continue;
            value = Regex.Replace(Regex.Replace(value, @"MinLODSize=\d+", "MinLODSize=1"), @"MaxLODSize=\d+", $"MaxLODSize={(people ? 16 : 64)}");
            keys[m.Value] = people ? value : Regex.Replace(value, @"MinMagFilter=\w+", "MinMagFilter=Point");
        }
    }
}

/// Baixa a resolução da tela principal só enquanto o jogo está aberto. Se o launcher cair, o próprio Windows devolve.
static class Display
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct Mode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        public short Spec, Driver, Size, Extra;
        public int Fields, X, Y, Turn, Fixed;
        public short Color, Duplex, YRes, Font, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Paper;
        public short Dpi;
        public int Bits, Width, Height, Flags, Hz, R1, R2, R3, R4, R5, R6, R7, R8;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string? device, int index, ref Mode mode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string? device, ref Mode mode, IntPtr window, int flags, IntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string? device, IntPtr none, IntPtr window, int flags, IntPtr extra);
    const int Temporary = 4;

    static Mode? At(int index) { var m = new Mode { Size = (short)Marshal.SizeOf<Mode>() }; return EnumDisplaySettingsW(null, index, ref m) ? m : null; }

    /// Resolução com o mesmo formato da tela, perto de 720 linhas, na maior taxa. Nula se a tela já é pequena.
    public static Mode? Smaller()
    {
        if (At(-2) is not { Height: > 0 } now) return null; // -2 é a resolução de sempre, mesmo com um jogo aberto em outra
        List<Mode> all = [];
        for (int i = 0; At(i) is { } m; i++) all.Add(m);
        return Pick(now, all);
    }
    public static Mode? Pick(Mode now, IEnumerable<Mode> all) =>
        all.Where(m => m.Bits == now.Bits && m.Turn == now.Turn && m.Height >= 540 && m.Height <= now.Height * .85 && Math.Abs((double)m.Width / m.Height - (double)now.Width / now.Height) < .02)
            .OrderBy(m => Math.Abs(m.Height - 720)).ThenByDescending(m => m.Hz).Cast<Mode?>().FirstOrDefault();

    static bool lowered;
    public static bool Lower()
    {
        if (Smaller() is not { } m) return false;
        return lowered = ChangeDisplaySettingsExW(null, ref m, 0, Temporary, 0) == 0;
    }
    public static void Back()
    {
        if (!lowered) return;
        lowered = false;
        ChangeDisplaySettingsExW(null, 0, 0, 0, 0);
    }
}
