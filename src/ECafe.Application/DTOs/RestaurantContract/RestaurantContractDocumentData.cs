using ECafe.Application.DTOs.Packages;

namespace ECafe.Application.DTOs.RestaurantContract
{
    public class RestaurantContractDocumentData
    {
        public string ContractNumber { get; set; } = null!;

        public string RestaurantName { get; set; } = null!;

        public string LegalName { get; set; } = null!;

        public string BranchName { get; set; } = null!;

        public string Location { get; set; } = null!;

        public string Phone { get; set; } = null!;

        public string? Email { get; set; } 

        public DateTime StartDate { get; set; }

        public DateTime? EndDate { get; set; }

        public decimal Amount { get; set; }

        public ContractPricingResponse? Pricing { get; set; }

        public ContractPackageResponse? Package { get; set; }

        public bool FloorPlanIncluded { get; set; }

        public bool PanoramaAgreed { get; set; }

        public decimal? CommissionPercent { get; set; }

        public int? StaffSettlementPeriod { get; set; }

        public int PaymentPolicyId { get; set; }
    }
}
