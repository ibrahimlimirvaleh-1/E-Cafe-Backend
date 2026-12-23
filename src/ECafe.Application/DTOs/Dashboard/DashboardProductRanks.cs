namespace ECafe.Application.DTOs.Dashboard;

public sealed record DashboardProductRanks(IReadOnlyList<DashboardProductRank> Top,
    IReadOnlyList<DashboardProductRank> Least, int NeverSoldTotal);
