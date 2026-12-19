using ECafe.Domain.Enums;

namespace ECafe.Domain.Policies;

public sealed record AnnouncementDestinationDefinition(string Key, IReadOnlyList<int> RoleIds, PermissionCode? Permission = null);
