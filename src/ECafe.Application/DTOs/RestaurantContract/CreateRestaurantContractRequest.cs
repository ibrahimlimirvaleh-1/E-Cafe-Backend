using ECafe.Domain.Enums;
using ECafe.Application.DTOs.Packages;
using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.RestaurantContract
{
    public class CreateRestaurantContractRequest
    {
        public int PackageVersionId { get; set; }

        public bool FloorPlanIncluded { get; set; }

        public bool PanoramaAgreed { get; set; }

        [JsonIgnore]
        public ContractPackageResponse? PackageSnapshot { get; set; }

        public DateTime StartDate { get; set; }

        public DateTime EndDate { get; set; }

        public decimal Amount { get; set; }

        public decimal? PanoramaCaptureFee { get; set; }

        public decimal? ExpectedTotal { get; set; }

        [JsonIgnore]
        public ContractPricingResponse? Pricing { get; set; }

        public decimal? CommissionPercent { get; set; }

        public int? StaffSettlementPeriod { get; set; }

        public int ExpiryReminderDaysBefore { get; set; } = 1;

        public int PaymentPolicyId { get; set; } = (int)ContractPaymentPolicy.OnlineOnly;
    }
}
