namespace ECafe.Application.Common.Audit
{
    public static class AuditActions
    {
        public const string TablePanoramaChanged = "TablePanoramaChanged";
        public const string SiteHolidaySettingChanged = "SiteHolidaySettingChanged";
        public const string MfaEnabled = "MfaEnabled";
        public const string MfaRecoveryCodesRegenerated = "MfaRecoveryCodesRegenerated";
        public const string MfaAuthenticatorReplaced = "MfaAuthenticatorReplaced";
        public const string RestaurantCreated = "RestaurantCreated";
        public const string RestaurantUpdated = "RestaurantUpdated";
        public const string RestaurantCampaignCreated = "RestaurantCampaignCreated";
        public const string RestaurantCampaignUpdated = "RestaurantCampaignUpdated";
        public const string RestaurantCampaignPublished = "RestaurantCampaignPublished";
        public const string RestaurantCampaignUnpublished = "RestaurantCampaignUnpublished";
        public const string RestaurantReviewCreated = "Review.create";
        public const string RestaurantReviewEdited = "Review.edit";
        public const string RestaurantReviewDeleted = "Review.delete";
        public const string RestaurantReviewReactionChanged = "Review.like";
        public const string RestaurantReviewReplyChanged = "Review.reply";
        public const string RestaurantReviewReplyDeleted = "Review.deleteReply";
        public const string RestaurantReviewReported = "Review.report";
        public const string RestaurantReviewModerated = "ReviewModerated";
        public const string FeedbackCreated = "CustomerFeedback.create";
        public const string FeedbackMessageAdded = "CustomerFeedback.message";
        public const string FeedbackResolved = "CustomerFeedback.resolve";
        public const string FeedbackReopened = "CustomerFeedback.reopen";
        public const string ReservationPreselectionSettingChanged = "ReservationPreselectionSettingChanged";
        public const string RestaurantDeactivated = "RestaurantDeactivated";

        public const string ContractCreated = "ContractCreated";
        public const string ContractUpdated = "ContractUpdated";
        public const string ContractSentForSignature = "ContractSentForSignature";
        public const string ContractOwnerApproved = "ContractOwnerApproved";
        public const string ContractActivated = "ContractActivated";
        public const string ContractScheduled = "ContractScheduled";
        public const string ContractExpired = "ContractExpired";
        public const string ContractTerminated = "ContractTerminated";
        public const string ContractExpiryReminderSent = "ContractExpiryReminderSent";

        public const string CategoryCreated = "CategoryCreated";
        public const string CategoryUpdated = "CategoryUpdated";
        public const string CategoryActivated = "CategoryActivated";
        public const string CategoryDeactivated = "CategoryDeactivated";
        public const string CategoryDeleted = "CategoryDeleted";
        public const string ItemCreated = "ItemCreated";
        public const string ItemUpdated = "ItemUpdated";
        public const string ItemDeactivated = "ItemDeactivated";
        public const string ItemDeleted = "ItemDeleted";
        public const string StaffUpdated = "StaffUpdated";
        public const string StaffActivated = "StaffActivated";
        public const string StaffDeactivated = "StaffDeactivated";
        public const string TableUpdated = "TableUpdated";
        public const string TableCopied = "TableCopied";
        public const string TableActivated = "TableActivated";
        public const string TableDeactivated = "TableDeactivated";
        public const string TableDeleted = "TableDeleted";

        public const string ReservationCreated = "ReservationCreated";
        public const string ReservationPaymentProofSubmitted = "ReservationPaymentProofSubmitted";
        public const string ReservationPaymentProofApproved = "ReservationPaymentProofApproved";
        public const string ReservationPaymentProofRejected = "ReservationPaymentProofRejected";
        public const string ReservationCancelled = "ReservationCancelled";
        public const string ReservationCheckedIn = "ReservationCheckedIn";
        public const string ReservationArrived = "ReservationArrived";
        public const string ReservationTableChanged = "ReservationTableChanged";
        public const string ReservationArrivalAdjusted = "ReservationArrivalAdjusted";
        public const string ReservationCompleted = "ReservationCompleted";
        public const string ReservationDepositWaived = "ReservationDepositWaived";
        public const string ReservationRefundRequested = "ReservationRefundRequested";
        public const string ReservationRefundPayoutDetailsSubmitted = "ReservationRefundPayoutDetailsSubmitted";
        public const string ReservationRefundPayoutDetailsViewed = "ReservationRefundPayoutDetailsViewed";
        public const string ReservationRefundTransferSubmitted = "ReservationRefundTransferSubmitted";
        public const string ReservationRefundTransferConfirmed = "ReservationRefundTransferConfirmed";
        public const string ReservationRefundTransferDisputed = "ReservationRefundTransferDisputed";
        public const string OrderCreated = "OrderCreated";
        public const string OrderSentToKitchen = "OrderSentToKitchen";
        public const string OrderAcceptedByKitchen = "OrderAcceptedByKitchen";
        public const string OrderPreparationStarted = "OrderPreparationStarted";
        public const string OrderMarkedReady = "OrderMarkedReady";
        public const string OrderServed = "OrderServed";
        public const string OrderCancelled = "OrderCancelled";
        public const string OrderCancellationRequested = "OrderCancellationRequested";
        public const string OrderCancellationForwarded = "OrderCancellationForwarded";
        public const string OrderCancellationApproved = "OrderCancellationApproved";
        public const string OrderCancellationRejected = "OrderCancellationRejected";
        public const string OrderCancellationExpired = "OrderCancellationExpired";
        public const string ProviderPaymentAuthorized = "ProviderPaymentAuthorized";
        public const string ProviderPaymentUpdated = "ProviderPaymentUpdated";
        public const string ProviderRefundUpdated = "ProviderRefundUpdated";
        public const string ProviderCheckoutCreated = "ProviderCheckoutCreated";
        public const string SessionBillCheckoutCreated = "SessionBillCheckoutCreated";
        public const string SessionBillPaymentUpdated = "SessionBillPaymentUpdated";
        public const string ManualPaymentRecorded = "ManualPaymentRecorded";
        public const string ClosedSaleCorrected = "ClosedSaleCorrected";
        public const string FloorPlanChanged = "FloorPlanChanged";
        public const string TableSessionServiceContinued = "TableSessionServiceContinued";
        public const string WalkInTableOpened = "WalkInTableOpened";
        public const string WalkInTableCompleted = "WalkInTableCompleted";
        public const string OrderItemsCancelled = "OrderItemsCancelled";
        public const string OrderItemsCancellationRequested = "OrderItemsCancellationRequested";
        public const string RestaurantScheduleProposed = "RestaurantScheduleProposed";
        public const string RestaurantScheduleApplied = "RestaurantScheduleApplied";
        public const string RestaurantScheduleWithdrawn = "RestaurantScheduleWithdrawn";
        public const string RestaurantScheduleCustomerResponded = "RestaurantScheduleCustomerResponded";
        public const string RestaurantScheduleWalkInAcknowledged = "RestaurantScheduleWalkInAcknowledged";

        public const string EmailChangeRequested = "EmailChangeRequested";
        public const string EmailChangeConfirmed = "EmailChangeConfirmed";
        public const string CustomerAccountDeleted = "CustomerAccountDeleted";
        public const string ProductAnnouncementCreated = "ProductAnnouncementCreated";
        public const string ProductAnnouncementUpdated = "ProductAnnouncementUpdated";
        public const string ProductAnnouncementPublished = "ProductAnnouncementPublished";
        public const string ProductAnnouncementUnpublished = "ProductAnnouncementUnpublished";

        public static IReadOnlyCollection<AuditActionDefinition> All { get; } =
        [
            new(1, RestaurantCreated, "Restoran yaradıldı"),
            new(2, RestaurantUpdated, "Restoran yeniləndi"),
            new(3, RestaurantDeactivated, "Restoran deaktiv edildi"),
            new(10, ContractCreated, "Müqavilə yaradıldı"),
            new(11, ContractUpdated, "Müqavilə yeniləndi"),
            new(12, ContractSentForSignature, "Sahibkar təsdiqinə göndərildi"),
            new(13, ContractOwnerApproved, "Sahibkar təsdiqlədi"),
            new(14, ContractActivated, "Müqavilə aktivləşdirildi"),
            new(15, ContractScheduled, "Müqavilə planlandı"),
            new(16, ContractExpired, "Müqavilənin müddəti bitdi"),
            new(17, ContractTerminated, "Müqavilə ləğv edildi"),
            new(18, ContractExpiryReminderSent, "Müqavilə bitmə xatırlatması göndərildi"),
            new(30, CategoryCreated, "Kateqoriya yaradıldı"),
            new(37, CategoryUpdated, "Kateqoriya yeniləndi"),
            new(41, CategoryActivated, "Kateqoriya aktiv edildi"),
            new(38, CategoryDeactivated, "Kateqoriya deaktiv edildi"),
            new(39, CategoryDeleted, "Kateqoriya silindi"),
            new(31, ItemCreated, "Menyu elementi yaradıldı"),
            new(51, ItemUpdated, "Menyu elementi yeniləndi"),
            new(52, ItemDeactivated, "Menyu elementi deaktiv edildi"),
            new(53, ItemDeleted, "Menyu elementi silindi"),
            new(33, StaffUpdated, "İşçi yeniləndi"),
            new(42, StaffActivated, "İşçi aktiv edildi"),
            new(32, StaffDeactivated, "İşçi deaktiv edildi"),
            new(34, TableUpdated, "Masa yeniləndi"),
            new(44, TableCopied, "Masa kopyalandı"),
            new(43, TableActivated, "Masa aktiv edildi"),
            new(35, TableDeactivated, "Masa deaktiv edildi"),
            new(36, TableDeleted, "Masa silindi"),
            new(40, ReservationCreated, "Rezervasiya yaradıldı"),
            new(45, ReservationPaymentProofSubmitted, "Rezervasiya ödəniş çeki göndərildi"),
            new(46, ReservationPaymentProofApproved, "Rezervasiya ödənişi təsdiqləndi"),
            new(47, ReservationPaymentProofRejected, "Rezervasiya ödəniş çeki rədd edildi"),
            new(48, ReservationCancelled, "Rezervasiya ləğv edildi"),
            new(49, ReservationCheckedIn, "Rezervasiya check-in edildi"),
            new(66, ReservationArrived, "Müştərinin restorana gəlişi qeyd edildi"),
            new(68, ReservationTableChanged, "Müştərinin razılığı ilə masa dəyişdirildi"),
            new(50, ReservationCompleted, "Rezervasiya tamamlandı"),
            new(60, ReservationDepositWaived, "Rezervasiya depozitindən imtina edildi"),
            new(54, ReservationRefundRequested, "Rezervasiya geri ödənişi soruşuldu"),
            new(55, ReservationRefundPayoutDetailsSubmitted, "Rezervasiya geri ödəniş məlumatları göndərildi"),
            new(56, ReservationRefundPayoutDetailsViewed, "Rezervasiya geri ödəniş məlumatlarına baxıldı"),
            new(57, ReservationRefundTransferSubmitted, "Rezervasiya geri ödəniş çeki göndərildi"),
            new(58, ReservationRefundTransferConfirmed, "Rezervasiya geri ödənişi müştəri tərəfindən təsdiqləndi"),
            new(59, ReservationRefundTransferDisputed, "Rezervasiya geri ödənişinə etiraz edildi"),
            new(50, OrderCreated, "Sifariş yaradıldı"),
            new(61, RestaurantScheduleProposed, "İş saatı dəyişikliyi təklif edildi"),
            new(62, RestaurantScheduleApplied, "İş saatı dəyişikliyi tətbiq edildi"),
            new(63, RestaurantScheduleWithdrawn, "İş saatı dəyişikliyi geri götürüldü"),
            new(64, RestaurantScheduleCustomerResponded, "Müştəri iş saatı təklifinə cavab verdi"),
            new(65, RestaurantScheduleWalkInAcknowledged, "Masa sessiyası üzrə razılaşma qeyd edildi"),
            new(69, TableSessionServiceContinued, "Masa sessiyasında xidmətin davamı təsdiqləndi"),
            new(70, OrderSentToKitchen, "Sifariş mətbəxə göndərildi"),
            new(71, OrderAcceptedByKitchen, "Sifariş mətbəxdə qəbul edildi"),
            new(72, OrderPreparationStarted, "Sifarişin hazırlanmasına başlanıldı"),
            new(73, OrderMarkedReady, "Sifariş hazır qeyd edildi"),
            new(74, OrderServed, "Sifariş müştəriyə təqdim edildi"),
            new(75, ProviderPaymentAuthorized, "Depozitin onlayn ödənişinə icazə verildi"),
            new(76, ProviderPaymentUpdated, "Provayder ödənişi yeniləndi"),
            new(77, ProviderRefundUpdated, "Provayder geri ödənişi yeniləndi"),
            new(78, ProviderCheckoutCreated, "Ödəniş sessiyası yaradıldı"),
            new(79, SessionBillCheckoutCreated, "Yekun hesab üçün ödəniş sessiyası yaradıldı"),
            new(80, SessionBillPaymentUpdated, "Yekun hesab ödənişi yeniləndi"),
            new(81, OrderCancelled, "Hazırlanmamış sifariş ləğv edildi"),
            new(82, OrderCancellationRequested, "Sifariş üçün ləğv sorğusu yaradıldı"),
            new(83, OrderCancellationForwarded, "Ləğv sorğusu mətbəxə ötürüldü"),
            new(84, OrderCancellationApproved, "Mətbəx sifarişin ləğvini təsdiqlədi"),
            new(85, OrderCancellationRejected, "Mətbəx sifarişin ləğvini rədd etdi"),
            new(86, OrderCancellationExpired, "Sifarişin ləğv sorğusu aktuallığını itirdi"),
            new(87, EmailChangeRequested, "E-poçt dəyişikliyi soruşuldu"),
            new(88, EmailChangeConfirmed, "E-poçt dəyişikliyi təsdiqləndi"),
            new(89, CustomerAccountDeleted, "Müştəri öz hesabını bağladı"),
            new(90, ProductAnnouncementCreated, "Yenilik draftı yaradıldı"),
            new(91, ProductAnnouncementUpdated, "Yenilik draftı yeniləndi"),
            new(92, ProductAnnouncementPublished, "Yenilik yayımlandı"),
            new(93, ProductAnnouncementUnpublished, "Yenilik yayımdan çıxarıldı"),
            new(94, WalkInTableOpened, "Rezervasiyasız masa açıldı"),
            new(95, WalkInTableCompleted, "Rezervasiyasız masa xidməti bitdi"),
            new(96, OrderItemsCancelled, "Seçilmiş məhsullar ləğv edildi"),
            new(97, OrderItemsCancellationRequested, "Seçilmiş məhsullara ləğv sorğusu yaradıldı"),
            new(98, OrderRefundAuditActions.Requested, "Məhsul üzrə geri ödəniş yaradıldı"),
            new(99, OrderRefundAuditActions.Updated, "Məhsul üzrə geri ödəniş yeniləndi"),
            new(100, ReservationPreselectionSettingChanged, "Rezervasiya ön seçim ayarı dəyişdirildi"),
            new(101, RestaurantCampaignCreated, "Kampaniya qaralaması yaradıldı"),
            new(102, RestaurantCampaignUpdated, "Kampaniya yeniləndi"),
            new(103, RestaurantCampaignPublished, "Kampaniya yayımlandı"),
            new(104, RestaurantCampaignUnpublished, "Kampaniya yayımdan götürüldü"),
            new(105, RestaurantReviewCreated, "Restoran rəyi yaradıldı"),
            new(106, RestaurantReviewEdited, "Restoran rəyi redaktə edildi"),
            new(107, RestaurantReviewDeleted, "Restoran rəyi silindi"),
            new(108, RestaurantReviewReactionChanged, "Rəy reaksiyası yeniləndi"),
            new(109, RestaurantReviewReplyChanged, "Restoranın rəyə cavabı saxlanıldı"),
            new(110, RestaurantReviewReplyDeleted, "Restoranın rəyə cavabı silindi"),
            new(111, RestaurantReviewReported, "Rəy üzrə şikayət qeydə alındı"),
            new(112, RestaurantReviewModerated, "Rəy üzrə moderasiya qərarı qeydə alındı"),
            new(113, FeedbackCreated, "Məxfi müştəri müraciəti yaradıldı"),
            new(114, FeedbackMessageAdded, "Müraciətə mesaj əlavə edildi"),
            new(115, FeedbackResolved, "Müraciət həll edildi"),
            new(116, FeedbackReopened, "Müraciət yenidən açıldı"),
            new(117, ManualPaymentRecorded, "Faktiki nağd/POS ödənişi qeydə alındı"),
            new(118, ClosedSaleCorrected, "Bağlanmış satış üçün uçot düzəlişi qeydə alındı"),
            new(119, FloorPlanChanged, "Restoranın zal planı yeniləndi")
        ];

        public static string GetDisplayName(string? action)
        {
            if (string.IsNullOrWhiteSpace(action))
                return string.Empty;

            return All.FirstOrDefault(x => x.Code == action.Trim())?.DisplayName ?? action.Trim();
        }
    }


}
