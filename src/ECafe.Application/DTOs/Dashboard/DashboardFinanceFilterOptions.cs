namespace ECafe.Application.DTOs.Dashboard;

public sealed record DashboardFinanceFilterOptions(IReadOnlyList<int> PaymentMethodIds,
    IReadOnlyList<DashboardActorOption> SalesWaiters, IReadOnlyList<DashboardActorOption> PaymentRecorders);
