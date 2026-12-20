using ECafe.Domain.Exceptions;
using ECafe.Application.Common.Exceptions;

namespace ECafe.Domain.Policies;

public static class CustomerFeedbackPolicy
{
    public const string Customer = "customer";
    public const string Manager = "manager";
    public const string Support = "support";
    public const string Oversight = "oversight";
    public const string Restaurant = "restaurant";
    public const string New = "new";
    public const string Active = "active";
    public const string Resolved = "resolved";
    public const int MaximumRequestBytes = 16384;
    public const int PageSize = 20;

    /// <summary>Boş və PostgreSQL text-də saxlanmayan NUL-u rədd edir; yeni mətn/simvol biznes limiti qoymur.</summary>
    public static string Text(string? value)
        => string.IsNullOrWhiteSpace(value) || value.Contains('\0') ? throw new BadRequestException(ErrorCode.FeedbackInvalid) : value.Trim();

    /// <summary>Yalnız üç təsdiqli vəziyyət və filtrsiz oxuma qəbul olunur.</summary>
    public static bool ValidStatus(string? value) => value is null or New or Active or Resolved;
}
