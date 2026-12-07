namespace ECafe.Domain.Policies;

public sealed record OrderRefundBalance(decimal Completed, decimal Reserved, decimal Net, decimal Available);
