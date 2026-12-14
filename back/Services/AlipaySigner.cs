using System.Security.Cryptography;
using System.Text;

namespace ERental.Services;

internal static class AlipaySigner
{
    public static string BuildSignContent(IDictionary<string, string?> parameters)
    {
        var filtered = parameters.Where(kv => kv.Key != "sign" && !string.IsNullOrEmpty(kv.Value)).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}");

        return string.Join("&", filtered);
    }

    public static string BuildSignContentForVerify(IDictionary<string, string?> parameters)
    {
        var filtered = parameters.Where(kv => kv.Key != "sign" && kv.Key != "sign_type" && !string.IsNullOrEmpty(kv.Value)).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}");

        return string.Join("&", filtered);
    }

    public static string Sign(string content, string privateKey)
    {
        using var rsa = CreateRsaFromPrivateKey(privateKey);
        var data = Encoding.UTF8.GetBytes(content);
        var signature = rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return Convert.ToBase64String(signature);
    }

    public static bool Verify(string content, string signature, string alipayPublicKey)
    {
        if (string.IsNullOrWhiteSpace(signature)) return false;
        try
        {
            using var rsa = CreateRsaFromPublicKey(alipayPublicKey);
            var data = Encoding.UTF8.GetBytes(content);
            var sig = Convert.FromBase64String(signature);
            return rsa.VerifyData(data, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch
        {
            return false;
        }
    }

    private static RSA CreateRsaFromPrivateKey(string privateKey)
    {
        var raw = Convert.FromBase64String(NormalizeKey(privateKey));
        var rsa = RSA.Create();
        try
        {
            rsa.ImportPkcs8PrivateKey(raw, out _);
        }
        catch (CryptographicException)
        {
            rsa.ImportRSAPrivateKey(raw, out _);
        }
        return rsa;
    }

    private static RSA CreateRsaFromPublicKey(string publicKey)
    {
        var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(NormalizeKey(publicKey)), out _);
        return rsa;
    }

    public static string DeriveApplicationPublicKey(string privateKey)
    {
        using var rsa = CreateRsaFromPrivateKey(privateKey);
        return Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
    }

    public static string PublicKeyFingerprint(string publicKey)
    {
        using var rsa = CreateRsaFromPublicKey(publicKey);
        var spki = rsa.ExportSubjectPublicKeyInfo();
        var modulus = ReadSpkiModulus(spki);
        var hash = SHA256.HashData(modulus);
        return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    private static byte[] ReadSpkiModulus(byte[] spki)
    {
        var (_, spkiStart, spkiEnd, _) = ReadTlv(spki, 0);

        var i = spkiStart;
        var bitContentStart = -1;
        while (i < spkiEnd)
        {
            var (tag, cs, _, next) = ReadTlv(spki, i);
            if (tag == 0x03) { bitContentStart = cs; break; }
            i = next;
        }
        if (bitContentStart < 0) throw new CryptographicException("SPKI 中未找到 BIT STRING");

        var rsapkPos = bitContentStart + 1;
        var (_, rsaStart, _, _) = ReadTlv(spki, rsapkPos);

        var (mTag, mStart, mEnd, _) = ReadTlv(spki, rsaStart);
        return mTag != 0x02 ? throw new CryptographicException("RSAPublicKey 首个元素不是 INTEGER") : spki[mStart..mEnd];
    }

    private static (byte Tag, int ContentStart, int ContentEnd, int Next) ReadTlv(byte[] b, int pos)
    {
        var tag = b[pos];
        int len = b[pos + 1];
        var lenBytes = 1;
        if (len >= 0x80)
        {
            var n = len & 0x7F;
            len = 0;
            for (var k = 0; k < n; k++) len = (len << 8) | b[pos + 2 + k];
            lenBytes = 1 + n;
        }
        var contentStart = pos + 1 + lenBytes;
        return (tag, contentStart, contentStart + len, contentStart + len);
    }

    public static string DetectPrivateKeyFormat(string privateKey)
    {
        var body = NormalizeKey(privateKey);
        if (string.IsNullOrEmpty(body)) return "空";
        if (body.StartsWith("MIIEow", StringComparison.Ordinal)) return "PKCS#1 (RSA PRIVATE KEY)";
        if (body.StartsWith("MIIEvQ", StringComparison.Ordinal)) return "PKCS#8 (PRIVATE KEY)";
        return body.Length > 1600 ? "PKCS#8 (PRIVATE KEY)" : "PKCS#1 (RSA PRIVATE KEY)";
    }

    private static string NormalizeKey(string key)
    {
        return key
            .Replace("-----BEGIN PRIVATE KEY-----", "")
            .Replace("-----END PRIVATE KEY-----", "")
            .Replace("-----BEGIN RSA PRIVATE KEY-----", "")
            .Replace("-----END RSA PRIVATE KEY-----", "")
            .Replace("-----BEGIN PUBLIC KEY-----", "")
            .Replace("-----END PUBLIC KEY-----", "")
            .Replace("\r", "")
            .Replace("\n", "")
            .Replace(" ", "")
            .Trim();
    }
}
