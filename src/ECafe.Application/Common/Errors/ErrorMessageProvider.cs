using System.Reflection;
using ECafe.Domain.Exceptions;
using ECafe.Application.Services.Localization.Abstract;

namespace ECafe.Application.Common.Errors;

public sealed class ErrorMessageProvider(ITextLocalizer? localizer = null) : IErrorMessageProvider
{
    public static IReadOnlyDictionary<ErrorCode, string> DefaultMessages => Messages;
    private static readonly IReadOnlyDictionary<ErrorCode, string> Messages = new Dictionary<ErrorCode, string>
    {
        [ErrorCode.WalkInRequestInvalid] = "Walk-in table and guest count (1-100) must be valid; a request ID and the displayed departure time are required.",
        [ErrorCode.WalkInRequestConflict] = "This table-opening request was already used with different details.",
        [ErrorCode.WalkInTermsChanged] = "The table departure time changed. Refresh the available tables and confirm the new terms.",
        [ErrorCode.WalkInConsentRequired] = "Confirm that the guests were informed of the table departure time.",
        [ErrorCode.OrderItemCancellationInvalid] = "Select valid order items and positive quantities within the remaining amount.",
        [ErrorCode.OrderItemCancellationConflict] = "The cancellation key or quantities conflict with the saved selection.",
        [ErrorCode.BusinessRuleViolation] = "Business rule violation.",
        [ErrorCode.MfaEnrollmentRequired] = "Admin authenticator setup is required. Contact the platform operator.",
        [ErrorCode.MfaInvalidCode] = "The authenticator or recovery code is invalid or already used.",
        [ErrorCode.MfaChallengeInvalid] = "The verification request is invalid or expired. Sign in again.",
        [ErrorCode.MfaAlreadyEnabled] = "Two-factor authentication is already enabled.",
        [ErrorCode.MfaRecoveryAuthorizationInvalid] = "Sign in again using an unused recovery code to replace your authenticator.",
        [ErrorCode.RealtimeConnectionLimitExceeded] = "Bu hesab üçün canlı bağlantı limiti dolub. Digər tabı və ya cihazı bağlayıb yenidən cəhd edin.",
        [ErrorCode.RealtimeTemporarilyUnavailable] = "Canlı bağlantı müvəqqəti əlçatan deyil. Bir qədər sonra yenidən cəhd edin.",
        [ErrorCode.DashboardFilterInvalid] = "Dashboard filtri düzgün deyil. Tarix aralığı 1–92 gün, ödəniş rejimi real və ya test olmalıdır.",
        [ErrorCode.LocalizationInvalidLanguage] = "Yalnız Azərbaycan, ingilis və rus dilləri dəstəklənir.",
        [ErrorCode.LocalizationInvalidEntry] = "Tərcümə açarı və ya mətnləri düzgün deyil.",
        [ErrorCode.LocalizationPlaceholderMismatch] = "Bütün dillərdə mətn dəyişənləri eyni olmalıdır.",
        [ErrorCode.LocalizationDraftConflict] = "Qaralama dəyişib. Məlumatı yeniləyib yenidən cəhd edin.",
        [ErrorCode.LocalizationReleaseNotFound] = "Tərcümə versiyası tapılmadı.",
        [ErrorCode.LocalizationCatalogUnavailable] = "Tərcümə kataloqu hazırda əlçatan deyil.",
        [ErrorCode.ScheduleChangeAlreadyPending] = "İş saatı dəyişikliyi artıq gözlənilir. Əvvəl onu tətbiq edin və ya geri götürün.",
        [ErrorCode.ScheduleUnchanged] = "İş saatlarında dəyişiklik yoxdur.",
        [ErrorCode.ScheduleOfferNotFound] = "İş saatı təklifi tapılmadı.",
        [ErrorCode.ScheduleOfferNotAvailable] = "Bu iş saatı təklifi artıq əlçatan deyil. Məlumatları yeniləyin.",
        [ErrorCode.ScheduleSessionNoteRequired] = "Müştəri ilə razılaşmanı qeyd edin (maksimum 1000 simvol).",
        [ErrorCode.ScheduleChangeRequiresConsent] = "Yeni saatlar {count} aktiv rezervasiya və ya masa sessiyasına təsir edir. İş saatı dəyişikliyi bölməsindən razılıq təklifi göndərin.",
        [ErrorCode.ScheduleOfferAlreadyAnswered] = "Bu təklifə artıq cavab vermisiniz.",
        [ErrorCode.ScheduleOfferCannotAccept] = "Yeni iş saatı gəlişinizə uyğun deyil. Restoranla əlaqə saxlayın; rezervasiyanız avtomatik ləğv edilmir.",
        [ErrorCode.ScheduleInvalidRequest] = "7 gün üçün düzgün iş saatlarını və dəyişiklik səbəbini daxil edin.",
        [ErrorCode.ScheduleBookingPaused] = "Restoran bu vaxt üçün iş saatını dəyişməyi planlaşdırır. Razılaşma tamamlananadək bu vaxtda yeni rezervasiya qəbul edilmir.",
        [ErrorCode.ValidationFailed] = "Validation failed.",
        [ErrorCode.BadRequest] = "Bad request.",
        [ErrorCode.Forbidden] = "Access denied.",
        [ErrorCode.NotFound] = "Resource not found.",
        [ErrorCode.InternalServerError] = "Internal server error.",
        [ErrorCode.TooManyRequests] = "Too many requests. Please try again later.",

        [ErrorCode.RequestCannotBeNull] = "Request cannot be null.",
        [ErrorCode.InvalidRestaurantId] = "Invalid restaurant ID.",
        [ErrorCode.InvalidInventoryItemId] = "Invalid inventory item ID.",
        [ErrorCode.RestaurantContextRequired] = "Restaurant context is required.",
        [ErrorCode.AccessDenied] = "You do not have access to this resource.",
        [ErrorCode.InvalidCredentials] = "Email or password is incorrect.",
        [ErrorCode.AccountTemporarilyLocked] = "Account is temporarily locked because of too many failed login attempts. Please try again later.",
        [ErrorCode.RefreshTokenInvalid] = "Refresh token is invalid or expired.",
        [ErrorCode.RefreshTokenReuseDetected] = "Refresh token reuse was detected. All sessions were signed out for security.",
        [ErrorCode.DuplicateResource] = "This record already exists.",
        [ErrorCode.UserDeactivated] = "Hesabınız deaktiv edilib. Sistemə girişiniz dayandırıldı.",
        [ErrorCode.InvalidUserId] = "Invalid user ID.",
        [ErrorCode.InvalidRoleId] = "Invalid role ID.",
        [ErrorCode.InvalidStaffId] = "Invalid staff ID.",
        [ErrorCode.InvalidCategoryId] = "Invalid category ID.",
        [ErrorCode.InvalidContractId] = "Invalid contract ID.",
        [ErrorCode.InvalidFileId] = "Invalid file ID.",
        [ErrorCode.InvalidRestaurantGroupId] = "Invalid restaurant group ID.",
        [ErrorCode.UserNotFound] = "User not found.",
        [ErrorCode.RoleNotFound] = "Role not found.",
        [ErrorCode.StaffNotFound] = "Staff not found.",
        [ErrorCode.StaffAssignmentNotFound] = "Staff assignment not found.",
        [ErrorCode.ActiveStaffAssignmentNotFound] = "Active staff assignment not found.",
        [ErrorCode.CustomerCannotBeStaff] = "Customer role cannot be assigned as restaurant staff.",
        [ErrorCode.CannotDeactivateOwnAccount] = "You cannot deactivate your own account.",
        [ErrorCode.EmailOrPhoneAlreadyUsed] = "Email or phone already belongs to another user.",
        [ErrorCode.UserEmailAlreadyExists] = "User with this email already exists.",
        [ErrorCode.UserPhoneAlreadyExists] = "User with this phone already exists.",
        [ErrorCode.FileNotFoundOrAlreadyAttached] = "File not found or already attached.",
        [ErrorCode.RestaurantScopedRoleRequiresAssignment] = "Restaurant-scoped role requires an active restaurant assignment.",
        [ErrorCode.RestaurantAlreadyHasActiveOwner] = "Restaurant already has an active owner.",
        [ErrorCode.PasswordResetTokenInvalidOrExpired] = "Password reset link is invalid or expired.",
        [ErrorCode.PasswordResetNewPasswordMustBeDifferent] = "New password must be different from the current password.",
        [ErrorCode.SessionInvalid] = "Sessiya məlumatları yenilənib. Zəhmət olmasa yenidən daxil olun.",
        [ErrorCode.EmailChangeRequiresVerification] = "E-poçtu dəyişmək üçün ayrıca təsdiq axınından istifadə edin.",
        [ErrorCode.EmailChangeInvalidOrExpired] = "E-poçt dəyişmə linki etibarsızdır və ya vaxtı bitib.",
        [ErrorCode.StaffAccountInactive] = "Hesab səviyyəsində bloklanmış istifadəçinin restoran profilini aktivləşdirmək mümkün deyil.",
        [ErrorCode.StaffProfileInactive] = "Aktiv işçi profiliniz yoxdur. Giriş üçün restoran məsulu ilə əlaqə saxlayın.",
        [ErrorCode.AccountDeletionCustomerOnly] = "Öz hesabını silmə əməliyyatı yalnız müştəri hesabı üçündür.",
        [ErrorCode.AccountDeletionBlocked] = "Hesabı silməzdən əvvəl aktiv profilləri və tamamlanmamış əməliyyatları həll edin.",
        [ErrorCode.AnnouncementNotFound] = "Yenilik tapılmadı və ya bu profil üçün əlçatan deyil.",
        [ErrorCode.AnnouncementInvalid] = "Yeniliyin məlumatlarını, dillərini və yayım tarixini yoxlayın.",
        [ErrorCode.AnnouncementChanged] = "Yenilik dəyişib. Cari versiyanı yenidən yükləyin.",
        [ErrorCode.AnnouncementMustBeDraft] = "Redaktədən əvvəl yeniliyi yayımdan çıxarın.",
        [ErrorCode.OwnerRoleCannotBeChanged] = "Sahibkar hesabının rolu dəyişdirilə bilməz.",

        [ErrorCode.RestaurantNotFound] = "Restaurant not found.",
        [ErrorCode.UnitNotFound] = "Unit not found.",
        [ErrorCode.InventoryItemNotFound] = "Inventory item not found.",
        [ErrorCode.InventoryItemAlreadyExists] = "Inventory item '{name}' already exists in this restaurant.",
        [ErrorCode.InventoryMovementTypeNotFound] = "Inventory movement type not found.",
        [ErrorCode.InvalidInventoryMovementType] = "Invalid inventory movement type.",
        [ErrorCode.InventoryMovementQuantityMustBeGreaterThanZero] = "Quantity must be greater than zero.",
        [ErrorCode.InventoryStockCannotBeNegative] = "Stock cannot be negative.",
        [ErrorCode.InventoryStockReserved] = "Stock reserved for orders cannot be withdrawn, deactivated, deleted or changed to another unit. Release the orders first.",
        [ErrorCode.InventoryUnitConversionNotAllowed] = "Unit conversion is not allowed between different unit groups.",
        [ErrorCode.TableAlreadyExists] = "Bu restoran üçün {tableNo} nömrəli masa artıq mövcuddur.",
        [ErrorCode.TableNotFound] = "Table not found.",
        [ErrorCode.CategoryNotFound] = "Category not found.",
        [ErrorCode.CategoryIsEmpty] = "Category is empty.",
        [ErrorCode.CategoryDoesNotBelongToRestaurant] = "Category does not belong to the selected restaurant.",
        [ErrorCode.ItemAlreadyExistsInCategory] = "Item with the same name already exists in this category.",
        [ErrorCode.InvalidItemId] = "Invalid menu item ID.",
        [ErrorCode.ItemNotFound] = "Menu item not found.",
        [ErrorCode.PublicRestaurantNotFound] = "Public restaurant not found.",
        [ErrorCode.RestaurantEmailAlreadyExists] = "Restaurant with this email already exists.",
        [ErrorCode.RestaurantNameAlreadyExists] = "Restaurant with this name already exists.",
        [ErrorCode.RestaurantPhoneAlreadyExists] = "Restaurant with this phone already exists.",
        [ErrorCode.RestaurantGroupNotFound] = "Restaurant group not found.",
        [ErrorCode.RestaurantGroupInactive] = "Restaurant group is inactive.",
        [ErrorCode.RestaurantGroupNameAlreadyExists] = "Restaurant group with this name already exists.",
        [ErrorCode.BranchAlreadyExistsInRestaurantGroup] = "Branch with this name already exists in the selected restaurant group.",
        [ErrorCode.BranchNameRequired] = "Branch name is required.",
        [ErrorCode.RestaurantGroupRequired] = "Restaurant group is required.",
        [ErrorCode.RestaurantActiveContractRequired] = "Restaurant does not have an active contract.",
        [ErrorCode.RestaurantAlreadyHasActiveContract] = "Restaurant already has an active contract. Terminate or expire the current contract before creating a new one.",
        [ErrorCode.GeocodingAddressRequired] = "Məkan yazın və yenidən yoxlayın.",
        [ErrorCode.GeocodingProviderNotConfigured] = "Məkan axtarışı konfiqurasiya edilməyib.",
        [ErrorCode.GeocodingProviderUnavailable] = "Məkan axtarışı müvəqqəti əlçatan deyil.",
        [ErrorCode.GeocodingAddressNotFound] = "Bu ünvan xəritədə tapılmadı. Ünvanı bir az daha dəqiq yazın.",
        [ErrorCode.GeocodingProviderTimedOut] = "Məkan axtarışı gec cavab verdi. Bir az sonra yenidən yoxlayın.",
        [ErrorCode.GeocodingResponseInvalid] = "Məkan axtarışı cavabı oxunmadı. Bir az sonra yenidən yoxlayın.",

        [ErrorCode.InvalidFileToken] = "Invalid file token.",
        [ErrorCode.FileNotFound] = "File not found.",
        [ErrorCode.FileStorageUnavailable] = "File storage is temporarily unavailable.",
        [ErrorCode.NotificationProviderUnavailable] = "Notification provider is temporarily unavailable.",
        [ErrorCode.FileTypeNotFound] = "File type not found.",
        [ErrorCode.AttachedFileCannotBeDeleted] = "Attached file cannot be deleted.",
        [ErrorCode.FileTooLarge] = "Fayl çox böyükdür. Maksimum icazə verilən ölçü: {maxSizeMb} MB.",
        [ErrorCode.UnsupportedFileType] = "Bu fayl formatı dəstəklənmir.",
        [ErrorCode.FileExtensionMismatch] = "Faylın uzantısı seçilən fayl formatı ilə uyğun deyil.",
        [ErrorCode.FileContentTypeMismatch] = "Faylın məzmunu seçilən fayl formatı ilə uyğun deyil.",
        [ErrorCode.ImageLimitsExceeded] = "Şəklin ölçüsü və ya kadr sayı təhlükəsiz emal limitini aşır. Daha kiçik şəkil seçin.",
        [ErrorCode.ImageProcessingBusy] = "Şəkil emalı hazırda məşğuldur. Bir qədər sonra yenidən cəhd edin.",

        [ErrorCode.OutboxMessageNotFound] = "Outbox message not found.",
        [ErrorCode.OutboxMessageAlreadySent] = "Outbox message has already been sent.",
        [ErrorCode.OutboxMessageRetryNotAllowed] = "Outbox message cannot be retried.",

        [ErrorCode.ContractRequestRequired] = "Contract request is required.",
        [ErrorCode.ContractNotFound] = "Restaurant contract not found.",
        [ErrorCode.ContractTermsMustBeAccepted] = "Contract terms must be accepted.",
        [ErrorCode.ContractAcceptanceTextRequired] = "Contract acceptance text is required.",
        [ErrorCode.RestaurantOwnerNotAssigned] = "Restorana aktiv sahibkar təyin edilməyib. Müqaviləni təsdiqə göndərmək üçün əvvəl restoran sahibkarı əlavə edin.",
        [ErrorCode.ContractNumberGenerationFailed] = "Could not generate a unique contract number.",
        [ErrorCode.ContractStartDateCannotBeInPast] = "Contract start date cannot be in the past.",
        [ErrorCode.ExpiredContractCannotBeActivated] = "Expired contract cannot be activated.",
        [ErrorCode.ContractStartDateRequired] = "Contract start date is required.",
        [ErrorCode.ContractEndDateRequired] = "Contract end date is required.",
        [ErrorCode.ContractEndDateMustBeAfterStartDate] = "Contract end date must be later than start date.",
        [ErrorCode.ExpiredContractCannotContinueApprovalFlow] = "Expired contract cannot continue in the approval flow.",
        [ErrorCode.ContractAmountMustBeGreaterThanZero] = "Contract amount must be greater than zero.",
        [ErrorCode.ContractExpiryReminderDaysInvalid] = "Expiry reminder days before must be between 1 and 365.",
        [ErrorCode.OnlyRestaurantOwnerCanApproveContract] = "Only the restaurant owner can approve this contract.",
        [ErrorCode.PeopleCountMoreThanTableCapacity] = "People count more than table capacity.",
        [ErrorCode.TableNotBelongToRestaurant] = "Seçilən masa bu restorana aid deyil və ya aktiv deyil.",
        [ErrorCode.RestaurantClosedForReservation] = "Restoran seçilən tarix və saatda açıq deyil.",
        [ErrorCode.TableAlreadyReserved] = "Seçilən masa artıq rezerv edilib. Başqa masa seçin.",
        [ErrorCode.ReservationNotFound] = "Rezervasiya tapılmadı.",
        [ErrorCode.ReservationArrivalNotAvailable] = "Bu rezervasiya üçün gecikmə bildirmək hazırda mümkün deyil.",
        [ErrorCode.ReservationArrivalAlreadyAdjusted] = "Bu rezervasiya üzrə bir dəfəlik gecikmə imkanı artıq istifadə edilib.",
        [ErrorCode.ReservationArrivalTimeInvalid] = "Seçilən gəliş vaxtı restoranın gözləmə həddinə və ya masanın təhvil vaxtına uyğun deyil.",
        [ErrorCode.RestaurantReservationArrivalCutoffInvalid] = "Son rezervasiya gəlişi açılış vaxtından tez, bağlanış vaxtında və ya ondan sonra ola bilməz. Gün seçimini də yoxlayın.",
        [ErrorCode.ReservationArrivalCutoffPassed] = "Restoranın həmin gün üçün təyin etdiyi son rezervasiya gəlişi keçilib. Başqa vaxt seçin.",
        [ErrorCode.ReservationArrivalOfferExpired] = "Təklifin təsdiq müddəti bitib. Rezervasiyanın vəziyyətini yeniləyin.",
        [ErrorCode.ReservationArrivalTermsChanged] = "Masanın şərtləri dəyişib. Yeni təklifi yoxlayıb yenidən seçim edin.",
        [ErrorCode.ReservationSeatingRequiresConfirmation] = "Bu rezervasiya müştərini masaya əyləşdirmək üçün təsdiqlənməyib.",
        [ErrorCode.ReservationSeatingBeforeStart] = "Rezervasiya vaxtı hələ çatmayıb.",
        [ErrorCode.ReservationWaitingRequired] = "Bu əməliyyat yalnız gəlmiş, amma əyləşməmiş müştəri üçün mümkündür.",
        [ErrorCode.ReservationDepartureReasonRequired] = "Ayrılma səbəbini seçin və 1-500 simvol arası izah yazın.",
        [ErrorCode.ReservationTableChangeConsentRequired] = "Masa dəyişikliyi üçün müştərinin razılığı tələb olunur.",
        [ErrorCode.ReservationTableChangeTermsConflict] = "Bu masa razılaşdırılmış rezervasiya və çıxış vaxtını qorumağa uyğun deyil.",
        [ErrorCode.ReservationTableChangedRetry] = "Rezervasiyanın masası dəyişib. Məlumatı yeniləyib yenidən cəhd edin.",
        [ErrorCode.ReservationSeatingWindowExpired] = "Müştərini masaya əyləşdirmək üçün ayrılan vaxt bitib.",
        [ErrorCode.ReservationVacateTimeExpired] = "Bu rezervasiya üçün masanı təhvil vermə vaxtı bitib.",
        [ErrorCode.ReservationArrivalCannotBeRecorded] = "Bu rezervasiya üzrə müştərinin gəlişini indi qeyd etmək olmaz.",
        [ErrorCode.RestaurantServiceActionForbidden] = "Bu restoran üçün əməliyyat icazəniz yoxdur.",
        [ErrorCode.InvalidTableSessionId] = "Masa sessiyası seçimi düzgün deyil.",
        [ErrorCode.TableSessionNotFound] = "Sizə aid açıq masa sessiyası tapılmadı.",
        [ErrorCode.TableSessionReviewRequired] = "Bu sessiyanın bağlanmasının yoxlanması hazırda tələb olunmur.",
        [ErrorCode.InvalidTableSessionReview] = "Növbəti yoxlama vaxtını icazə verilən gələcək aralıqda və qərarın səbəbini düzgün qeyd edin.",
        [ErrorCode.InvalidOrderRequest] = "Sifariş məlumatlarını, məhsul sayını və qeydlərin uzunluğunu yoxlayın.",
        [ErrorCode.OrderRequestKeyRequired] = "Sifariş üçün etibarlı Idempotency-Key (UUID) göndərin.",
        [ErrorCode.OrderRequestKeyConflict] = "Bu sorğu açarı artıq başqa məzmun üçün istifadə olunub. Yeni sifariş üçün yeni açar yaradın.",
        [ErrorCode.OrderItemUnavailable] = "Seçilmiş məhsullardan biri sifariş üçün əlçatan deyil. Menyunu yeniləyin.",
        [ErrorCode.OrderItemPriceChanged] = "Məhsulun qiyməti dəyişib. Menyunu yeniləyib yeni qiyməti təsdiqləyin.",
        [ErrorCode.OrderSessionChanged] = "Masa sessiyası dəyişib. Məlumatı yeniləyib yenidən cəhd edin.",
        [ErrorCode.InvalidOrderId] = "Sifariş seçimi düzgün deyil.",
        [ErrorCode.OrderNotFound] = "Bu masa sessiyası üçün sifariş tapılmadı.",
        [ErrorCode.OrderCannotSendToKitchen] = "Bu sifariş hazırkı vəziyyətdə mətbəxə göndərilə bilməz. Sifariş siyahısını yeniləyin.",
        [ErrorCode.KitchenOrderTransitionNotAllowed] = "Sifarişin vəziyyəti dəyişib və ya bu addım hazırda mümkün deyil. Mətbəx növbəsini yeniləyin.",
        [ErrorCode.KitchenOrderNotFound] = "Bu restoran üçün mətbəx sifarişi tapılmadı.",
        [ErrorCode.KitchenOrderRecipeInvalid] = "Sifarişin resepti və ya inqrediyent vahidləri düzgün qurulmayıb. Restoran məsulu resepti yoxlamalıdır.",
        [ErrorCode.KitchenOrderStockInsufficient] = "{Ingredient} üçün sərbəst stok çatmır. Tələb olunur: {Required} {Unit}; mövcuddur: {Available} {Unit}. Əməliyyat tamamlanmadı.",
        [ErrorCode.KitchenOrderStockStateInvalid] = "Sifarişin stok rezervi və ya sərfiyyat izi uyğun deyil. Əməliyyat dayandırıldı; restoran məsulu vəziyyəti yoxlamalıdır.",
        [ErrorCode.InventoryStockQuantityInvalid] = "Stok miqdarı icazə verilən həddi aşır.",
        [ErrorCode.InventoryPurchasePriceInvalid] = "Alış qiyməti yalnız alış hərəkəti üçün və icazə verilən həddə daxil edilə bilər.",
        [ErrorCode.OrderCannotMarkServed] = "Yalnız hazır sifariş təqdim edilmiş kimi qeyd oluna bilər. Sifariş siyahısını yeniləyin.",
        [ErrorCode.OrderCannotCancel] = "Sifariş artıq birbaşa ləğv edilə bilməz. Siyahını yeniləyin və ofisiantla əlaqə saxlayın.",
        [ErrorCode.OrderCancellationReasonInvalid] = "Ləğv səbəbi 3 ilə 500 simvol arasında olmalıdır.",
        [ErrorCode.OrderCancellationStockConflict] = "Sifariş üçün stok sərfiyyatı qeydə alınıb. Birbaşa ləğv dayandırıldı; restoran məsulu vəziyyəti yoxlamalıdır.",
        [ErrorCode.OrderCancellationRequestNotAllowed] = "Bu sifariş üçün artıq ləğv sorğusu göndərmək və ya təsdiqləmək mümkün deyil.",
        [ErrorCode.OrderCancellationRequestConflict] = "Ləğv sorğusu artıq başqa qərarla həll edilib və ya bu əməliyyata hazır deyil. Son vəziyyəti yoxlayın.",
        [ErrorCode.OrderCancellationRequestPending] = "Əvvəl ləğv sorğusunu təsdiqləyin və ya rədd edin, sonra sifarişi hazır qeyd edin.",
        [ErrorCode.OrderCancellationWaiterUnavailable] = "Sorğunu qəbul edəcək aktiv məsul ofisiant tapılmadı. Restoranla əlaqə saxlayın.",
        [ErrorCode.OrderCancellationRequestNotFound] = "Sifariş üçün ləğv sorğusu tapılmadı.",
        [ErrorCode.OrderStockReturnInvalid] = "İlkin stok sərfiyyatı və ya anbar vahidi uyğun deyil, yaxud stok artıq qaytarılıb. Ləğv təsdiqlənmədi; restoran məsulu uçotu yoxlamalıdır.",
        [ErrorCode.OrderStockReturnQuantitiesInvalid] = "Hər ərzaq üçün geri qaytarılacaq miqdarı 0 ilə ilkin sərfiyyat arasında, ən çox 6 onluq rəqəmlə daxil edin. Ərzaq siyahısı tam və təkrarsız olmalıdır.",
        [ErrorCode.PaymentsUnavailable] = "Onlayn ödəniş hazırda aktiv deyil. Restoranla əlaqə saxlayın.",
        [ErrorCode.PaymentSimulationUnavailable] = "Test ödənişi bu mühitdə aktiv deyil.",
        [ErrorCode.ManualPaymentRetired] = "Kart və hesab rekvizitləri, yaxud ödəniş çeki bu sistemə göndərilmir. Onlayn ödəniş axınından istifadə edin.",
        [ErrorCode.PaymentNotFound] = "Ödəniş tapılmadı.",
        [ErrorCode.SessionBillUnpaid] = "Yekun hesab ödənilməyib. Sessiyanı bağlamazdan əvvəl qalan borcu ödəyin.",
        [ErrorCode.SessionBillOrdersUnserved] = "Bütün sifarişlər təqdim edilmədən yekun hesablaşma və sessiyanın bağlanması mümkün deyil.",
        [ErrorCode.SessionBillPaymentPending] = "Yekun hesab üzrə ödəniş gözləmədədir. Əvvəl həmin ödənişin nəticəsini yoxlayın.",
        [ErrorCode.SessionBillInvalid] = "Yekun hesab məlumatları uyğun deyil. Restoran məsulu hesabı yoxlamalıdır.",
        [ErrorCode.PaymentTransitionNotAllowed] = "Bu mərhələdə ödəniş əməliyyatı icra edilə bilməz. Məlumatı yeniləyin.",
        [ErrorCode.PaymentProviderMismatch] = "Provayderin ödəniş nəticəsi gözlənilən əməliyyata uyğun deyil.",
        [ErrorCode.PaymentRequestKeyRequired] = "Ödəniş üçün etibarlı Idempotency-Key göndərin.",
        [ErrorCode.PaymentRequestKeyConflict] = "Bu açar başqa ödəniş sorğusunda istifadə olunub.",
        [ErrorCode.RestaurantClosedForArrival] = "Restoran bu saatda bağlıdır.",
        [ErrorCode.UserNotBelongsToRestaurant] = "Giriş edən restoran işçisi deyil.",
        [ErrorCode.MobilePushStaffAccessRequired] = "Telefon bildirişləri aktiv müştərilər və mobil push icazəsi verilmiş restoranın aktiv işçiləri üçün əlçatandır.",
        [ErrorCode.ReservationNotBelongsToRestaurant] = "Rezervasiya restorana aid deyil.",
        [ErrorCode.ThisOperatioCannotBePerformedForThisReservation] = "Bu rezervasiya üçün bu əməliyyatı yerinə yetirmək olmaz.",
        [ErrorCode.OnlyRestaurantManagersCanSendPaymentInstruction] = "Ödəniş məlumatını yalnız restoran sahibi və ya meneceri göndərə bilər.",
        [ErrorCode.CustomerAlreadyHasReservationToday] = "Bu gün bu restoran üçün artıq aktiv rezervasiyanız var.",
        [ErrorCode.ReservationDepositAmountChanged] = "Seçilən tarix üçün depozit məbləği dəyişib. Yeni məbləği yoxlayıb rezervasiyanı yenidən təsdiqləyin.",
        [ErrorCode.ReservationTimeAlreadyPassed] = "Rezervasiyanın vaxtı keçdiyi üçün ödəniş təsdiqlənə bilməz.",
        [ErrorCode.InvalidReservationId] = "Rezervasiya seçimi düzgün deyil.",
        [ErrorCode.InvalidReservationRefundId] = "Geri ödəniş seçimi düzgün deyil.",
        [ErrorCode.ReservationRefundNotFound] = "Geri ödəniş sorğusu tapılmadı.",
        [ErrorCode.ReservationRefundNotEligible] = "Bu rezervasiya üçün geri ödəniş əlçatan deyil.",
        [ErrorCode.ReservationRefundAlreadyRequested] = "Bu rezervasiya üçün artıq geri ödəniş sorğusu mövcuddur.",
        [ErrorCode.ConfirmedReservationDepositNotFound] = "Təsdiqlənmiş depozit ödənişi tapılmadı.",
        [ErrorCode.RefundPayoutDetailsNotSubmitted] = "Müştəri hələ geri ödəniş məlumatlarını göndərməyib.",
        [ErrorCode.InvalidRefundPayoutDetails] = "Geri ödəniş məlumatı 4 ilə 1000 simvol arasında olmalıdır.",
        [ErrorCode.RefundPayoutSensitiveDataProhibited] = "CVV, CVC və PIN göndərmək olmaz. Yalnız geri ödəniş üçün lazım olan hesab və ya kart məlumatını daxil edin.",
        [ErrorCode.OnlyRestaurantManagersCanManageRefund] = "Geri ödəniş sorğularını yalnız restoran sahibi və ya meneceri idarə edə bilər.",
        [ErrorCode.RefundTransferProofRequired] = "Geri ödəniş çekini seçin.",
        [ErrorCode.InvalidRefundTransferReference] = "Transfer referansı 100 simvoldan uzun ola bilməz.",
        [ErrorCode.InvalidReservationPaymentInstruction] = "Ödəniş məlumatı 4 ilə 1000 simvol arasında olmalıdır.",
        [ErrorCode.ReservationPaymentInstructionSensitiveDataProhibited] = "CVV, CVC və PIN göndərmək olmaz. Yalnız ödəniş üçün lazım olan hesab və ya kart məlumatını daxil edin.",
        [ErrorCode.InvalidRefundTransferId] = "Geri ödəniş köçürməsi düzgün seçilməyib.",
        [ErrorCode.RefundTransferNotCurrent] = "Bu çek artıq son göndərilən geri ödəniş çeki deyil. Səhifəni yeniləyin.",
        [ErrorCode.InvalidRefundTransferDisputeReason] = "Etiraz səbəbi 5 ilə 500 simvol arasında olmalıdır.",

    };

    public string GetMessage(BaseException exception)
    {
        if (!exception.UsesDynamicMessage)
            return localizer?.TranslateLiteral(exception.Message) ?? exception.Message;

        return GetMessage(exception.Code, exception.Parameters, exception.Message);
    }

    public string GetMessage(ErrorCode code, object? parameters = null, string? fallbackMessage = null)
    {
        var template = Messages.GetValueOrDefault(code, fallbackMessage ?? code.ToString());
        if (localizer != null) return localizer.Get($"api.error.{code}", template, parameters);
        return ApplyParameters(template, parameters);
    }

    private static string ApplyParameters(string template, object? parameters)
    {
        if (parameters is null)
            return template;

        foreach (var parameter in ToParameters(parameters))
            template = template.Replace($"{{{parameter.Key}}}", parameter.Value, StringComparison.OrdinalIgnoreCase);

        return template;
    }

    private static IEnumerable<KeyValuePair<string, string>> ToParameters(object parameters)
    {
        if (parameters is IReadOnlyDictionary<string, object?> readOnlyDictionary)
            return readOnlyDictionary.Select(x => new KeyValuePair<string, string>(x.Key, x.Value?.ToString() ?? string.Empty));

        if (parameters is IDictionary<string, object?> dictionary)
            return dictionary.Select(x => new KeyValuePair<string, string>(x.Key, x.Value?.ToString() ?? string.Empty));

        return parameters
            .GetType()
            .GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Select(x => new KeyValuePair<string, string>(x.Name, x.GetValue(parameters)?.ToString() ?? string.Empty));
    }
}
