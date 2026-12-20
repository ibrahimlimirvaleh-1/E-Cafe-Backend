using ECafe.Domain.Policies;

namespace ECafe.Application.DTOs.ProductAnnouncements;

public sealed record AnnouncementCapabilities(IReadOnlyList<int> RoleIds, int MaximumTargetPathLength,
    int MaximumTitleLength, int MaximumBodyLength, int MaximumButtonLabelLength = ProductAnnouncementPolicy.MaximumTitleLength, AnnouncementImagePolicy? Image = null);
