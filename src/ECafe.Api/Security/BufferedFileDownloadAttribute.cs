namespace ECafe.Api.Security;

/// <summary>Əsas sorğu limitini saxlayaraq yaddaşda yığılan fayl cavabını ortaq paralel endirmə limitinə daxil edir.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class BufferedFileDownloadAttribute : Attribute;
