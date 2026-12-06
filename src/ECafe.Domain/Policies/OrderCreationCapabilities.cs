using ECafe.Domain.Enums;

namespace ECafe.Domain.Policies;

public sealed record OrderCreationCapability(OrderSource Source, RoleCode CreatorRole, string Code)
{
    public int SourceId => (int)Source;
}

public static class OrderCreationCapabilities
{
    public static readonly OrderCreationCapability Customer = new(OrderSource.Customer, RoleCode.Customer, "customer");
    public static readonly OrderCreationCapability Waiter = new(OrderSource.Waiter, RoleCode.Waiter, "waiter");
    public static IReadOnlyList<OrderCreationCapability> All { get; } = Array.AsReadOnly(new[] { Customer, Waiter });

    /// <summary>Yalniz tetbiqde faktiki yaratma axini olan menbeni qebul edir; legacy enum deyerleri yeni imkan sayilmir.</summary>
    public static bool SupportsSource(int sourceId) => All.Any(capability => capability.SourceId == sourceId);
}
