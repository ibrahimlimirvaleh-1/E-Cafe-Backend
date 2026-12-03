using System.Text.Json;
using ECafe.Application.DTOs.Auth;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Domain.Entities;
using Microsoft.AspNetCore.DataProtection;

namespace ECafe.Application.Services.Auth.Concrete;

/// <summary>MFA sirrini ve birdefelik kod veziyyetini idare edir; DB, sessiya, transaction ve bildiris xidmetlerini cagirmir.</summary>
public sealed class MfaCredentialService(IDataProtectionProvider protection) : IMfaCredentialService
{
    private const int EnrollmentMinutes = 10;
    private readonly IDataProtector protector = protection.CreateProtector("ECafe.AdminMfa.Secret.v1");

    /// <summary>Sifrelanmis gozleyen sirri cari cihaz ve versiyaya baglayir; aciq acar yalniz qurasdirma cavabina verilir.</summary>
    public MfaEnrollmentDto CreateEnrollment(UserMfa credential, string email, string sessionId, int sessionVersion, DateTime now)
        => CreatePendingSecret(credential, email, sessionId, sessionVersion, now.AddMinutes(EnrollmentMinutes), false);

    /// <summary>Yeni sirri berpa icazesinin ilk muddetine baglayir; aktiv kohne sirri ve kod kitabini deyismir.</summary>
    public MfaEnrollmentDto CreateReplacement(UserMfa credential, string email, string sessionId, int sessionVersion, DateTime expiresAt)
        => CreatePendingSecret(credential, email, sessionId, sessionVersion, expiresAt, true);

    /// <summary>Server baglari yoxlanandan sonra eyni gozleyen sirri qaytarir; muddeti ve cehd sayini deyismir.</summary>
    public MfaEnrollmentDto ResumePendingSetup(UserMfa credential, string email)
        => EnrollmentDto(protector.Unprotect(credential.PendingProtectedSecret!), email, credential.PendingExpiresAt!.Value);

    /// <summary>Qurasdirma ve evezleme ucun ortaq sifreli gozleyen veziyyet yaradir; hec bir aktiv faktoru silmir.</summary>
    private MfaEnrollmentDto CreatePendingSecret(UserMfa credential, string email, string sessionId, int sessionVersion,
        DateTime expiresAt, bool replacement)
    {
        var secret = MfaSecrets.CreateSecret();
        credential.PendingProtectedSecret = protector.Protect(secret);
        credential.PendingExpiresAt = expiresAt;
        credential.PendingSessionId = sessionId;
        credential.PendingSessionVersion = sessionVersion;
        credential.PendingIsReplacement = replacement;
        credential.PendingFailedAttempts = 0;
        return EnrollmentDto(secret, email, expiresAt);
    }

    /// <summary>Aciq sirri yalniz no-store qurasdirma cavabinda standart otpauth unvani ile qaytarir.</summary>
    private static MfaEnrollmentDto EnrollmentDto(string secret, string email, DateTime expiresAt)
    {
        var label = Uri.EscapeDataString("ECafe:" + email);
        return new(secret, $"otpauth://totp/{label}?secret={secret}&issuer=ECafe&algorithm=SHA1&digits=6&period=30", expiresAt);
    }

    /// <summary>Cagiran meqsed, muddet ve cihaz bagini yoxladiqdan sonra yeni OTP ile gozleyen sirri aktiv edir; DB-ni commit etmir.</summary>
    public bool TryActivatePendingSecret(UserMfa credential, string code, DateTime now)
    {
        if (credential.PendingProtectedSecret == null || !MfaSecrets.VerifyTotp(
            protector.Unprotect(credential.PendingProtectedSecret), code, now, -1, out var step)) return false;
        credential.ProtectedSecret = credential.PendingProtectedSecret;
        credential.PendingProtectedSecret = null;
        credential.PendingExpiresAt = null;
        credential.PendingSessionId = null;
        credential.PendingSessionVersion = 0;
        credential.PendingIsReplacement = false;
        credential.PendingFailedAttempts = 0;
        credential.EnabledAt = now;
        credential.LastUsedStep = step;
        credential.FailedAttempts = 0;
        return true;
    }

    /// <summary>User kilidi altinda ya yeni OTP addimini, ya da birdefelik berpa kodunu isledir; yazini cagiran saxlayir.</summary>
    public MfaVerificationKind VerifyLoginCode(UserMfa credential, string code, DateTime now)
    {
        if (!HasUsableSecret(credential, code)) return MfaVerificationKind.Invalid;
        if (TryUseAuthenticatorCode(credential, code, now)) return MfaVerificationKind.Authenticator;
        return TryUseRecoveryCode(credential, code) ? MfaVerificationKind.Recovery : MfaVerificationKind.Invalid;
    }

    /// <summary>Yalniz yeni Authenticator kodunu qebul edir; berpa kodlarini yenilemek ucun alternativ berpa girisi yoxdur.</summary>
    public bool TryUseAuthenticatorCode(UserMfa credential, string code, DateTime now)
    {
        if (!HasUsableSecret(credential, code) || !MfaSecrets.VerifyTotp(protector.Unprotect(credential.ProtectedSecret!),
            code, now, credential.LastUsedStep, out var step)) return false;
        credential.LastUsedStep = step;
        return true;
    }

    /// <summary>Kohne hash massivini yeni kodlarla evez edir; aciq kodlari yalniz birdefelik cavab ucun qaytarir.</summary>
    public string[] ReplaceRecoveryCodes(UserMfa credential)
    {
        var codes = MfaSecrets.CreateRecoveryCodes();
        credential.RecoveryCodeHashes = JsonSerializer.Serialize(codes.Select(MfaSecrets.Hash));
        return codes;
    }

    /// <summary>Status ucun yalniz qalan berpa hash-lerinin sayini qaytarir, kodlari acmir.</summary>
    public int CountRecoveryCodes(UserMfa credential) => ReadRecoveryHashes(credential).Count;

    /// <summary>Yanlis olculu input ve aktiv sirri olmayan qeyd ucun kod yoxlamasini dayandirir.</summary>
    private static bool HasUsableSecret(UserMfa credential, string code)
        => code is { Length: > 0 and <= 64 } && credential.ProtectedSecret != null;

    /// <summary>128-bit berpa kodunun hash-ini tapib siyahidan silir; ikinci cagiris eyni kodu qebul etmir.</summary>
    private static bool TryUseRecoveryCode(UserMfa credential, string code)
    {
        if (code.Length != 32 || !code.All(char.IsAsciiHexDigit)) return false;
        var hashes = ReadRecoveryHashes(credential);
        var index = hashes.FindIndex(hash => MfaSecrets.MatchesHash(hash, code.ToUpperInvariant()));
        if (index < 0) return false;
        hashes.RemoveAt(index);
        credential.RecoveryCodeHashes = JsonSerializer.Serialize(hashes);
        return true;
    }

    /// <summary>Berpa hash-lerini JSON parser ile oxuyur; DB ve ya aciq kod saxlanmasina muraciet etmir.</summary>
    private static List<string> ReadRecoveryHashes(UserMfa credential)
        => JsonSerializer.Deserialize<List<string>>(credential.RecoveryCodeHashes) ?? [];
}
