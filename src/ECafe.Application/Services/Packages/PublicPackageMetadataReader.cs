namespace ECafe.Application.Services.Packages;

public static class PublicPackageMetadataReader
{
    /// <summary>İctimai məlumatı paket hüququ varsa oxuyur və dolu nəticəni qaytarmadan əvvəl hüququ yenidən yoxlayır.</summary>
    public static async Task<T?> ReadAsync<T>(Func<CancellationToken, Task<bool>> allowsRead,
        Func<CancellationToken, Task<T?>> read, CancellationToken token,
        Func<CancellationToken, Task>? validateAfterRead = null) where T : class
    {
        if (!await allowsRead(token))
            return null;

        var metadata = await read(token);
        var allowed = metadata is not null && await allowsRead(token);
        if (validateAfterRead is not null)
            await validateAfterRead(token);

        return allowed ? metadata : null;
    }
}
