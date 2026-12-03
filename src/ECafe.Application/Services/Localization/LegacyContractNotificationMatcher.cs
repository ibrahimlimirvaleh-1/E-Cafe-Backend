using System.Text.Json;
using ECafe.Application.Common.Audit;
using ECafe.Application.Services.Localization.Abstract;
using ECafe.Domain.Enums;
using NotificationEntity = ECafe.Domain.Entities.Notification;

namespace ECafe.Application.Services.Localization;

/// <summary>Yalniz tipi, payload-u ve metni bir-birine uygun kohne sistem muqavile bildirisini taniyir; DB yazisi etmir.</summary>
public static class LegacyContractNotificationMatcher
{
    /// <summary>Tam acarsiz muqavile tarixcesini ehtiyatla taniyir; serbest metni ve basqa bildiris novlerini deyismir.</summary>
    public static (TranslationMatch Title, TranslationMatch Message)? Match(NotificationEntity notification, ITextLocalizer text)
    {
        var prefix = KeyPrefix(notification.TypeId);
        if (notification.TitleKey != null || notification.MessageKey != null
            || prefix == null || notification.ChannelId != (int)NotificationChannel.InApp
            || notification.RelatedEntityType != AuditEntityTypes.Contract || notification.RelatedEntityId is not > 0
            || notification.RestaurantId is not > 0 || !TryContractNumber(notification, out var contractNumber)) return null;
        var title = text.ResolveNotificationSource(notification.Title);
        if (title?.Key != prefix + ".title") return null;
        var message = text.ResolveNotificationSource(notification.Message);
        return message?.Key == prefix + ".message"
            && message.Arguments.TryGetValue("contractNumber", out var number)
            && string.Equals(number as string, contractNumber, StringComparison.Ordinal)
            ? (title, message) : null;
    }

    /// <summary>Yalniz muqavile axininin alti sistem novune aciq icaze verir.</summary>
    private static string? KeyPrefix(int typeId) => (NotificationType)typeId switch
    {
        NotificationType.ContractPendingApproval => "notification.contractPendingApproval",
        NotificationType.ContractOwnerApproved => "notification.contractOwnerApproved",
        NotificationType.ContractActivated => "notification.contractActivated",
        NotificationType.ContractTerminated => "notification.contractTerminated",
        NotificationType.ContractExpired => "notification.contractExpired",
        NotificationType.ContractExpiryReminder => "notification.contractExpiryReminder",
        _ => null
    };

    /// <summary>Mehdud olculu JSON-u parser ile oxuyur; muqavile ve restoran ID-leri movcud metadata ile eyni olmalidir.</summary>
    private static bool TryContractNumber(NotificationEntity notification, out string? number)
    {
        number = null;
        if (notification.PayloadJson is not { Length: > 0 and <= 4096 } payload) return false;
        try
        {
            using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("contractId", out var contract) || contract.ValueKind != JsonValueKind.Number
                || !contract.TryGetInt64(out var contractId) || contractId != notification.RelatedEntityId
                || !root.TryGetProperty("restaurantId", out var restaurant) || restaurant.ValueKind != JsonValueKind.Number
                || !restaurant.TryGetInt32(out var restaurantId) || restaurantId != notification.RestaurantId
                || !root.TryGetProperty("contractNumber", out var value) || value.ValueKind != JsonValueKind.String) return false;
            number = value.GetString();
            return !string.IsNullOrWhiteSpace(number);
        }
        catch (JsonException) { return false; }
    }
}
