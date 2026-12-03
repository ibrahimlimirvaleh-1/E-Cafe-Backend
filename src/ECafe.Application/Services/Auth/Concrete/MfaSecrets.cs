using System.Security.Cryptography;
using System.Text;
using OtpNet;

namespace ECafe.Application.Services.Auth.Concrete;

public static class MfaSecrets
{
    public const int RecoveryCodeCount = 10;

    /// <summary>Authenticator ucun kriptoqrafik tesadufi 160-bit Base32 sirri yaradir.</summary>
    public static string CreateSecret() => Base32Encoding.ToString(RandomNumberGenerator.GetBytes(20));

    /// <summary>OTP.NET ile 30 saniyelik TOTP-ni yoxlayir; islenmis vaxt addimini tekrar qebul etmir.</summary>
    public static bool VerifyTotp(string secret, string code, DateTime now, long lastUsedStep, out long step)
    {
        step = -1;
        return code is { Length: 6 } && code.All(char.IsAsciiDigit)
            && new Totp(Base32Encoding.ToBytes(secret)).VerifyTotp(now, code, out step, new VerificationWindow(1, 1))
            && step > lastUsedStep;
    }

    /// <summary>Berpa ucun her biri 128-bit tesadufi, birdefelik on kod yaradir.</summary>
    public static string[] CreateRecoveryCodes() => Enumerable.Range(0, RecoveryCodeCount)
        .Select(_ => Convert.ToHexString(RandomNumberGenerator.GetBytes(16))).ToArray();

    /// <summary>Yuksek entropiyali token ve berpa kodunun aciq deyerini deyil, SHA-256 hash-ini saxlayir.</summary>
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>Hash muqayisesini sabit muddetli API ile edir; yanlis uzunlugu da redd edir.</summary>
    public static bool MatchesHash(string expected, string value)
        => expected.Length == 64 && CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(Hash(value)));
}
