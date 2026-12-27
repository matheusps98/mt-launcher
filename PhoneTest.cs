using System.Security.Cryptography;

/// O papel do celular, feito aqui, nos dois sistemas: só entra quem tem o código, e só vale comando assinado e novo.
static class PhoneTest
{
#if LINUX
    const bool Plain = true; // quem protege a chave é a permissão do arquivo
#else
    const bool Plain = false; // cifrada pela conta do Windows
#endif

    public static Phone Run(Action<bool, string> Is)
    {
        List<PhoneLink> kept = [];
        var phone = new Phone([], "0011223344556677", l => kept = l, () => { }, listen: false);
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
        Is(right is { Length: 37 } && kept is [{ Name: "eu" }] && kept[0].Key.Contains(Convert.ToBase64String(key)) == Plain, "celular: o código certo entra, e a chave fica guardada como este sistema protege");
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
        return phone;
    }
}
