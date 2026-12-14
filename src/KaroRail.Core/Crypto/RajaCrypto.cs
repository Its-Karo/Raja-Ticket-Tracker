using System.Security.Cryptography;
using System.Text;
using KaroRail.Core.Models;

namespace KaroRail.Core.Crypto;

public static class RajaCrypto
{
    public static string BuildPlaintext(TrainSearchQuery query)
    {
        var ticketType = query.TicketType == TicketType.Car ? "Car" : "Family";
        return string.Join('-',
            query.FromCode,
            query.ToCode,
            ticketType,
            "1",
            query.GoDate,
            string.Empty,
            query.Passengers,
            "false",
            "0",
            "0",
            "L1");
    }

    public static string EncryptQ(string plaintext, string passphrase)
    {
        Span<byte> salt = stackalloc byte[16];
        Span<byte> iv = stackalloc byte[16];
        RandomNumberGenerator.Fill(salt);
        RandomNumberGenerator.Fill(iv);

        var key = DeriveKey(passphrase, salt);
        using var aes = Aes.Create();
        aes.KeySize = 256;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.Key = key;
        aes.IV = iv.ToArray();

        using var encryptor = aes.CreateEncryptor();
        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var cipherBytes = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);

        var result = new byte[32 + cipherBytes.Length];
        salt.CopyTo(result.AsSpan(0, 16));
        iv.CopyTo(result.AsSpan(16, 16));
        cipherBytes.CopyTo(result.AsSpan(32));
        return Convert.ToBase64String(result);
    }

    public static string DecryptQ(string blobBase64, string passphrase)
    {
        var raw = Convert.FromBase64String(blobBase64);
        if (raw.Length < 48)
            throw new FormatException("Encrypted q payload is too short.");

        var salt = raw.AsSpan(0, 16);
        var iv = raw.AsSpan(16, 16);
        var ct = raw.AsSpan(32);

        var key = DeriveKey(passphrase, salt);
        using var aes = Aes.Create();
        aes.KeySize = 256;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.Key = key;
        aes.IV = iv.ToArray();

        using var decryptor = aes.CreateDecryptor();
        var plainBytes = decryptor.TransformFinalBlock(ct.ToArray(), 0, ct.Length);
        return Encoding.UTF8.GetString(plainBytes);
    }

    // Matches Raja frontend CryptoJS PBKDF2-SHA1 (100 iterations, 256-bit key).
    private static byte[] DeriveKey(string passphrase, ReadOnlySpan<byte> salt)
        => Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(passphrase),
            salt,
            iterations: 100,
            HashAlgorithmName.SHA1,
            outputLength: 32);
}
