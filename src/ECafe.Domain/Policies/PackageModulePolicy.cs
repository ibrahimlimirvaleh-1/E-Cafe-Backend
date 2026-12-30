using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Application.Common.Exceptions;

namespace ECafe.Domain.Policies;

public static class PackageModulePolicy
{
    public const int NameMaxLength = 160;
    public const int DescriptionMaxLength = 1000;

    private static readonly (string Code, PackageModule Module)[] Modules =
    [
        ("orders", PackageModule.Orders),
        ("kitchen", PackageModule.Kitchen),
        ("reports", PackageModule.Reports)
    ];

    /// <summary>Yalnız dəstəklənən modulları və onların mövcud asılılığını qəbul edir.</summary>
    public static PackageModule Parse(IReadOnlyCollection<string>? values)
    {
        if (values is null || values.Count > Modules.Length)
            throw new BadRequestException(ErrorCode.PackageInvalidModules);

        var result = PackageModule.None;
        foreach (var value in values)
        {
            var module = Modules.FirstOrDefault(pair => pair.Code == value).Module;
            if (module == PackageModule.None || result.HasFlag(module))
                throw new BadRequestException(ErrorCode.PackageInvalidModules);
            result |= module;
        }

        if (result.HasFlag(PackageModule.Kitchen) && !result.HasFlag(PackageModule.Orders))
            throw new BadRequestException(ErrorCode.PackageInvalidModules);
        return result;
    }

    /// <summary>Modul kodlarını API üçün sabit ardıcıllıqda qaytarır.</summary>
    public static string[] Codes(PackageModule modules)
        => Modules.Where(pair => modules.HasFlag(pair.Module)).Select(pair => pair.Code).ToArray();

    /// <summary>Mətnin saxlanma həddini yoxlayır və boş kənarları təmizləyir.</summary>
    public static (string Name, string? Description) Metadata(string? name, string? description)
    {
        name = name?.Trim();
        description = description?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > NameMaxLength || description?.Length > DescriptionMaxLength)
            throw new BadRequestException(ErrorCode.PackageInvalidMetadata);
        return (name, string.IsNullOrEmpty(description) ? null : description);
    }
}
