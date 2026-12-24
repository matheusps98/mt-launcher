using System.Runtime.InteropServices;

/// Perfis do driver NVIDIA (DRS). IDs de github.com/NVIDIA/nvapi: nvapi_interface.h e NvApiDriverSettings.h.
static unsafe class Nvapi
{
    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    static extern nint Query(uint id);

    // Tamanhos das structs V1 do nvapi.h (versão = tamanho | 1 << 16).
    const int Name = 4096, SettingSize = 12320, ProfileSize = 4116, AppSize = 12296;
    const int SettingId = 4 + Name, CurrentValue = 4 + Name + 20 + 4100;

    static nint Fn(uint id) => Query(id) is var p and not 0 ? p : throw new InvalidOperationException($"Este driver não tem a função 0x{id:X8}.");

    static string Error(int code)
    {
        var text = stackalloc byte[64];
        ((delegate* unmanaged[Cdecl]<int, byte*, int>)Fn(0x6C2D048C))(code, text);
        return Marshal.PtrToStringAnsi((nint)text) ?? code.ToString();
    }

    static void Check(int code) { if (code != 0) throw new InvalidOperationException("Driver NVIDIA: " + Error(code)); }

    static byte[] Struct(int size)
    {
        var b = new byte[size];
        BitConverter.TryWriteBytes(b, (uint)size | 1u << 16);
        return b;
    }

    static void PutName(byte[] b, int offset, string s) =>
        System.Text.Encoding.Unicode.GetBytes(s.Length > 2047 ? s[..2047] : s, 0, Math.Min(s.Length, 2047), b, offset);

    static void Session(Action<nint> work)
    {
        nint s;
        Check(((delegate* unmanaged[Cdecl]<int>)Fn(0x0150E828))());
        Check(((delegate* unmanaged[Cdecl]<nint*, int>)Fn(0x0694D52E))(&s));
        try
        {
            Check(((delegate* unmanaged[Cdecl]<nint, int>)Fn(0x375DBD6B))(s));
            work(s);
        }
        finally { ((delegate* unmanaged[Cdecl]<nint, int>)Fn(0xDAD9CFF8))(s); }
    }

    /// exe = null usa o perfil global. create = cria o perfil se o driver não conhecer o jogo.
    static nint Profile(nint s, string? exe, bool create)
    {
        nint p = 0;
        if (exe is null)
        {
            Check(((delegate* unmanaged[Cdecl]<nint, nint*, int>)Fn(0xDA8466A0))(s, &p));
            return p;
        }
        var name = new byte[Name];
        PutName(name, 0, exe);
        var app = Struct(AppSize);
        fixed (byte* n = name, a = app)
        {
            int r = ((delegate* unmanaged[Cdecl]<nint, byte*, nint*, byte*, int>)Fn(0xEEE566B2))(s, n, &p, a);
            if (r == 0) return p;
            if (Error(r) != "NVAPI_EXECUTABLE_NOT_FOUND") Check(r);
        }
        if (!create) return 0;

        var profile = Struct(ProfileSize);
        PutName(profile, 4, "Launcher - " + Path.GetFileName(exe));
        PutName(app, 8, Path.GetFileName(exe).ToLowerInvariant());
        fixed (byte* pr = profile, a = app)
        {
            Check(((delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)Fn(0xCC176068))(s, pr, &p));
            Check(((delegate* unmanaged[Cdecl]<nint, nint, byte*, int>)Fn(0x4347A9DE))(s, p, a));
        }
        return p;
    }

    /// Valor null devolve o ajuste ao padrão da NVIDIA.
    public static void Apply(string? exe, IReadOnlyDictionary<uint, uint?> values) => Session(s =>
    {
        var p = Profile(s, exe, create: values.Values.Any(v => v != null));
        if (p == 0) return;
        foreach (var (id, value) in values)
        {
            if (value is null)
            {
                int r = ((delegate* unmanaged[Cdecl]<nint, nint, uint, int>)Fn(0xE4A26362))(s, p, id);
                if (r != 0 && Error(r) != "NVAPI_SETTING_NOT_FOUND") Check(r);
                continue;
            }
            var b = Struct(SettingSize);
            BitConverter.TryWriteBytes(b.AsSpan(SettingId), id); // tipo 0 = DWORD
            BitConverter.TryWriteBytes(b.AsSpan(CurrentValue), value.Value);
            fixed (byte* x = b) Check(((delegate* unmanaged[Cdecl]<nint, nint, byte*, int>)Fn(0x577DD202))(s, p, x));
        }
        Check(((delegate* unmanaged[Cdecl]<nint, int>)Fn(0xFCBC7E14))(s));
    });

    public static uint? Read(string? exe, uint id)
    {
        uint? result = null;
        Session(s =>
        {
            var p = Profile(s, exe, create: false);
            if (p == 0) return;
            var b = Struct(SettingSize);
            fixed (byte* x = b)
            {
                int r = ((delegate* unmanaged[Cdecl]<nint, nint, uint, byte*, int>)Fn(0x73BF8338))(s, p, id, x);
                if (r == 0) result = BitConverter.ToUInt32(b, CurrentValue);
                else if (Error(r) != "NVAPI_SETTING_NOT_FOUND") Check(r);
            }
        });
        return result;
    }

    /// Apaga o perfil que Apply criou. Perfis da própria NVIDIA têm outro nome e ficam.
    public static void DeleteOwnProfile(string exe) => Session(s =>
    {
        nint p;
        var name = new byte[Name];
        PutName(name, 0, "Launcher - " + exe);
        fixed (byte* n = name)
            if (((delegate* unmanaged[Cdecl]<nint, byte*, nint*, int>)Fn(0x7E4A9A0B))(s, n, &p) != 0) return;
        Check(((delegate* unmanaged[Cdecl]<nint, nint, int>)Fn(0x17093206))(s, p));
        Check(((delegate* unmanaged[Cdecl]<nint, int>)Fn(0xFCBC7E14))(s));
    });
}
