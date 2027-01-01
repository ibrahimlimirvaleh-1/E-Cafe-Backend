using ECafe.Application.DTOs.Workflow;
using ECafe.Application.DTOs.Packages;

namespace ECafe.Application.DTOs.RestaurantContract
{
    public class RestaurantContractResponse
    {
        public int Id { get; set; }

        public int RestaurantId { get; set; }

        public ContractPackageResponse? Package { get; set; }

        public bool FloorPlanIncluded { get; set; }

        public bool PanoramaAgreed { get; set; }

        public DateTime? PackageActivatedAt { get; set; }

        public DateTime? SupersededAt { get; set; }

        public string ContractNumber { get; set; } = null!;

        public DateTime StartDate { get; set; }

        public DateTime? EndDate { get; set; }

        public DateTime EffectiveStartAt { get; set; }

        public DateTime? EffectiveEndAt { get; set; }

        public decimal Amount { get; set; }

        public ContractPricingResponse? Pricing { get; set; }

        public decimal? CommissionPercent { get; set; }

        public int? StaffSettlementPeriod { get; set; }

        public int ExpiryReminderDaysBefore { get; set; }

        public DateTime? ExpiryReminderAt { get; set; }

        public DateTime? ExpiryReminderSentAt { get; set; }

        public int PaymentPolicyId { get; set; }

        public int StatusId { get; set; }

        public string? StatusName { get; set; }

        public int? FileId { get; set; }

        public string? FileUrl { get; set; }

        public string? FileDownloadUrl { get; set; }

        public DateTime? SignedAt { get; set; }

        public int? SignedByUserId { get; set; }

        public string? SignedByUserName { get; set; }

        public List<WorkflowActionResponse> AvailableActions { get; set; } = [];
    }
}
