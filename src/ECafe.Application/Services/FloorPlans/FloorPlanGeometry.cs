using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.FloorPlans;
using ECafe.Domain.Exceptions;

namespace ECafe.Application.Services.FloorPlans;

public static class FloorPlanGeometry
{
    public const int MaxPoints = 256;

    /// <summary>Nöqtələri dəyişməz sıra ilə saxlayır; hər masa üçün bir nöqtə və normallaşdırılmış koordinat tələb edir.</summary>
    public static FloorPlanPoint[] Validate(FloorPlanPoint[]? points)
    {
        if (points is null || points.Length > MaxPoints ||
            points.Any(point => point is null || point.TableId <= 0 || !IsValid(point.X) || !IsValid(point.Y)) ||
            points.Select(point => point.TableId).Distinct().Count() != points.Length)
            throw new BadRequestException(ErrorCode.FloorPlanInvalid);
        return points.OrderBy(point => point.TableId).ToArray();
    }

    /// <summary>API koordinatını bazanın dəqiqliyi ilə tutuşdurur; server səssiz yuvarlaqlaşdırmır.</summary>
    private static bool IsValid(decimal value) => value is >= 0 and <= 1 && value == decimal.Round(value, 6);
}
