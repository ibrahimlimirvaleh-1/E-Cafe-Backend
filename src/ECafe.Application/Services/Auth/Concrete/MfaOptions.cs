namespace ECafe.Application.Services.Auth.Concrete;

public sealed class MfaOptions
{
    public const string SectionName = "Authentication:Mfa";
    // Ilk deploy-da adminler qeydiyyatdan kecir, sonra mecburi rejim aktivlesdirilir.
    public bool RequireForSuperAdmins { get; set; }
}
