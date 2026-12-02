using System.Security.Cryptography;

namespace LedgerHub.Infrastructure.Services;

public static class PasswordHasher
{
    public static string Hash(string password, int iterations = 100_000)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var h = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32);
        return $"v1.{iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(h)}";
    }

    public static bool Verify(string password, string stored)
    {
        var p = stored.Split('.');
        if (p.Length != 4 || p[0] != "v1") return false;
        var h = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(p[2]), int.Parse(p[1]),
            HashAlgorithmName.SHA256, 32);
        return CryptographicOperations.FixedTimeEquals(h, Convert.FromBase64String(p[3]));
    }
}

/// <summary>RFC 6238 TOTP (SHA1, 6 digits, 30 s), compatible with common authenticator apps.</summary>
public static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string NewSecret() => Base32(RandomNumberGenerator.GetBytes(20));

    public static string Code(string secret, DateTime utc)
        => Compute(Decode(secret), (long)(utc - DateTime.UnixEpoch).TotalSeconds / 30);

    public static bool Verify(string secret, string code, DateTime utc, int window = 1)
    {
        var step = (long)(utc - DateTime.UnixEpoch).TotalSeconds / 30;
        var key = Decode(secret);
        for (var i = -window; i <= window; i++)
            if (CryptographicOperations.FixedTimeEquals(
                    System.Text.Encoding.ASCII.GetBytes(Compute(key, step + i)),
                    System.Text.Encoding.ASCII.GetBytes(code ?? ""))) return true;
        return false;
    }

    private static string Compute(byte[] key, long step)
    {
        var msg = BitConverter.GetBytes(step); if (BitConverter.IsLittleEndian) Array.Reverse(msg);
        var h = HMACSHA1.HashData(key, msg);
        var o = h[^1] & 0x0F;
        var n = ((h[o] & 0x7F) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
        return (n % 1_000_000).ToString("D6");
    }

    private static string Base32(byte[] d)
    {
        var sb = new System.Text.StringBuilder(); int buf = 0, bits = 0;
        foreach (var b in d) { buf = (buf << 8) | b; bits += 8; while (bits >= 5) { sb.Append(Alphabet[(buf >> (bits - 5)) & 31]); bits -= 5; } }
        if (bits > 0) sb.Append(Alphabet[(buf << (5 - bits)) & 31]);
        return sb.ToString();
    }

    private static byte[] Decode(string s)
    {
        var o = new List<byte>(); int buf = 0, bits = 0;
        foreach (var c in s.TrimEnd('=').ToUpperInvariant()) { buf = (buf << 5) | Alphabet.IndexOf(c); bits += 5; if (bits >= 8) { o.Add((byte)((buf >> (bits - 8)) & 0xFF)); bits -= 8; } }
        return o.ToArray();
    }
}
