using ECafe.Domain.Entities.Base;

namespace ECafe.Domain.Entities
{
    public partial class File : AuditableSoftDeletableEntity<int>
    {
        public string Token { get; set; } = null!;

        public string Name { get; set; } = null!;

        public string Extension { get; set; } = null!;

        public long Size { get; set; }

        public string Url { get; set; } = null!;

        public int FileTypeId { get; set; }

        public virtual FileType FileType { get; set; } = null!;

        public virtual ICollection<Item> Items { get; set; } = new List<Item>();

        public ICollection<RestaurantCampaign> RestaurantCampaigns { get; set; } = new List<RestaurantCampaign>();
        public ICollection<ProductAnnouncement> ProductAnnouncements { get; set; } = new List<ProductAnnouncement>();
        public ICollection<FeedbackEntry> FeedbackEntries { get; set; } = new List<FeedbackEntry>();
        public ICollection<TablePanorama> TablePanoramas { get; set; } = new List<TablePanorama>();

        public virtual User? User { get; set; }

        public virtual Restaurant? Restaurant { get; set; }

        public virtual ICollection<RestaurantContract> RestaurantContracts { get; set; } = new List<RestaurantContract>();

        public virtual ICollection<ReservationPaymentProof> ReservationPaymentProofs { get; set; } = new List<ReservationPaymentProof>();

        public virtual ICollection<ReservationRefundTransfer> ReservationRefundTransferProofs { get; set; } = new List<ReservationRefundTransfer>();
    }
}
