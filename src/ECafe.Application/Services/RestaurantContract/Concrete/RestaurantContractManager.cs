using AutoMapper;
using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Dates;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.Common.Pagination;
using ECafe.Application.DTOs.Auth;
using ECafe.Application.DTOs.Notification;
using ECafe.Application.DTOs.Packages;
using ECafe.Application.DTOs.RestaurantContract;
using ECafe.Application.DTOs.Workflow;
using ECafe.Application.Repositories.Restaurant;
using ECafe.Application.Repositories.RestaurantContract;
using ECafe.Application.Repositories.Packages;
using ECafe.Application.Repository;
using ECafe.Application.Repositories.User;
using ECafe.Application.Repositories.UserRestaurant;
using ECafe.Application.Services.AuditLog.Abstract;
using ECafe.Application.Services.FileAccess.Abstract;
using ECafe.Application.Services.Notification.Abstract;
using ECafe.Application.Services.Packages;
using ECafe.Application.Services.Realtime.Abstract;
using ECafe.Application.Services.RestaurantContract.Abstract;
using ECafe.Application.Services.Workflow.Abstract;
using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using ECafe.Domain.Policies;
using ECafe.Domain.Workflow;
using ECafe.Shared.DTOs;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Text.Json;

namespace ECafe.Application.Services.RestaurantContract.Concrete
{
    public class RestaurantContractManager : BaseManager, IRestaurantContractService
    {
        private static readonly JsonSerializerOptions NotificationJsonOptions = new(JsonSerializerDefaults.Web);
        private static string ContractFlowCode
            => WorkflowFlowCode.FromStatusType(StatusType.Contract);

        private readonly IRestaurantContractRepository _contractRepository;
        private readonly IRestaurantRepository _restaurantRepository;
        private readonly IContractFileService _contractFileService;
        private readonly IAuditLogService _auditLogService;
        private readonly IUserRestaurantRepository _userRestaurantRepository;
        private readonly IUserRepository _userRepository;
        private readonly INotificationService _notificationService;
        private readonly IWorkflowActionService _workflowActionService;
        private readonly IFileAccessUrlService _fileAccessUrlService;
        private readonly IUserRealtimeNotifier _userRealtimeNotifier;
        private readonly RestaurantPackageCatalog _packageCatalog;
        private readonly IRestaurantPackageRepository _packages;
        private readonly IApplicationDbTransactionFactory _transactions;
        private readonly IBaseRepository<Domain.Entities.RestaurantFloorPlan> _floorPlans;
        private readonly TimeProvider _clock;

        public RestaurantContractManager(
            IHttpContextAccessor httpContextAccessor,
            IMapper mapper,
            IConfiguration configuration,
            IRestaurantContractRepository contractRepository,
            IRestaurantRepository restaurantRepository,
            IContractFileService contractFileService,
            IAuditLogService auditLogService,
            IUserRestaurantRepository userRestaurantRepository,
            IUserRepository userRepository,
            INotificationService notificationService,
            IWorkflowActionService workflowActionService,
            IFileAccessUrlService fileAccessUrlService,
            IUserRealtimeNotifier userRealtimeNotifier,
            RestaurantPackageCatalog packageCatalog,
            IRestaurantPackageRepository packages,
            IApplicationDbTransactionFactory transactions,
            IBaseRepository<Domain.Entities.RestaurantFloorPlan> floorPlans,
            TimeProvider? clock = null)
            : base(httpContextAccessor, mapper, configuration)
        {
            _contractRepository = contractRepository;
            _restaurantRepository = restaurantRepository;
            _contractFileService = contractFileService;
            _auditLogService = auditLogService;
            _userRestaurantRepository = userRestaurantRepository;
            _userRepository = userRepository;
            _notificationService = notificationService;
            _workflowActionService = workflowActionService;
            _fileAccessUrlService = fileAccessUrlService;
            _userRealtimeNotifier = userRealtimeNotifier;
            _packageCatalog = packageCatalog;
            _packages = packages;
            _transactions = transactions;
            _floorPlans = floorPlans;
            _clock = clock ?? TimeProvider.System;
        }

        public async Task<int> CreateAsync(int restaurantId, CreateRestaurantContractRequest request)
        {
            if (restaurantId <= 0)
                throw new BusinessRuleException(ErrorCode.InvalidRestaurantId);

            if (request is null)
                throw new BusinessRuleException(ErrorCode.ContractRequestRequired);

            EnsureCurrentUserCanAccessRestaurant(restaurantId);

            ValidateEditableContractDates(request.StartDate, request.EndDate, packageDates: true);
            ValidateExpiryReminderDaysBefore(request.ExpiryReminderDaysBefore);
            ValidatePercent(request.CommissionPercent, nameof(request.CommissionPercent));
            var version = await _packageCatalog.RequireCurrentVersionAsync(request.PackageVersionId, CancellationToken.None);
            request.PackageSnapshot = ToPackageSnapshot(version, version.Package.Name);
            ApplyPrice(request, Price(version.MonthlyPrice, request.StartDate, request.EndDate,
                request.PanoramaAgreed, request.PanoramaCaptureFee));
            var startUtc = ContractCalendar.MidnightUtc(request.StartDate);
            var endUtc = ContractCalendar.MidnightUtc(request.EndDate);

            var restaurant = await _restaurantRepository.Query(x => x.Id == restaurantId)
                .Include(x => x.RestaurantGroup)
                .FirstOrDefaultAsync();
            if (restaurant is null)
                throw new BusinessRuleException(ErrorCode.RestaurantNotFound);

            var contractNumber = await GenerateContractNumberAsync(restaurantId, request.StartDate);
            var generatedFile = await _contractFileService.GenerateAndUploadAsync(restaurant, contractNumber, request);

            var contract = new Domain.Entities.RestaurantContract
            {
                RestaurantId = restaurantId,
                ContractNumber = contractNumber,
                StartDate = startUtc,
                EndDate = endUtc,
                Amount = request.Amount,
                PackageFee = request.Pricing!.PackageFee,
                PanoramaCaptureFee = request.Pricing.PanoramaCaptureFee,
                PackageVersionId = version.Id,
                PackageNameSnapshot = request.PackageSnapshot.Name,
                FloorPlanIncluded = request.FloorPlanIncluded,
                PanoramaAgreed = request.PanoramaAgreed,
                CommissionPercent = request.CommissionPercent,
                StaffSettlementPeriod = request.StaffSettlementPeriod,
                ExpiryReminderDaysBefore = request.ExpiryReminderDaysBefore,
                ExpiryReminderAt = CalculateExpiryReminderAt(endUtc, request.ExpiryReminderDaysBefore),
                PaymentPolicyId = request.PaymentPolicyId,
                StatusId = ContractStatusId(ContractStatus.Draft),
                File = generatedFile
            };

            try
            {
                await PersistNewPackageContractAsync(contract, version.PackageId);
            }
            catch (BusinessRuleException error) when (error.Code is ErrorCode.PackageVersionUnavailable
                or ErrorCode.PackageChanged or ErrorCode.ContractNumberGenerationFailed)
            {
                await _contractFileService.DiscardUnlinkedAsync(generatedFile);
                throw;
            }

            await _auditLogService.RecordRestaurantActionAsync(
                restaurantId,
                AuditActions.ContractCreated,
                new
                {
                    contractId = contract.Id,
                    contract.ContractNumber,
                    contract.StartDate,
                    contract.EndDate,
                    contract.Amount,
                    contract.PackageFee,
                    contract.PanoramaCaptureFee,
                    contract.PackageVersionId,
                    contract.FloorPlanIncluded,
                    contract.PanoramaAgreed,
                    contract.CommissionPercent,
                    contract.StaffSettlementPeriod,
                    contract.ExpiryReminderDaysBefore,
                    contract.ExpiryReminderAt,
                    contract.PaymentPolicyId,
                    contract.FileId
                },
                AuditEntityTypes.Contract,
                contract.Id,
                contract.ContractNumber);

            return contract.Id;
        }

        public async Task<ContractPricingResponse> QuoteAsync(int restaurantId, ContractPricingRequest request, CancellationToken cancellationToken)
        {
            EnsureCurrentUserCanAccessRestaurant(restaurantId);
            ValidateEditableContractDates(request.StartDate, request.EndDate, packageDates: true);
            if (request.ContractId is { } id)
            {
                var record = await _contractRepository.Query(value => value.RestaurantId == restaurantId && value.Id == id)
                    .Include(value => value.PackageVersion).SingleOrDefaultAsync(cancellationToken)
                    ?? throw new BusinessRuleException(ErrorCode.ContractNotFound);
                EnsureEditableContract(record.StatusId);
                return Price(record.PackageVersion?.MonthlyPrice, request.StartDate, request.EndDate, record.PanoramaAgreed,
                    request.PanoramaCaptureFee ?? record.PanoramaCaptureFee);
            }
            var version = await _packageCatalog.RequireCurrentVersionAsync(request.PackageVersionId, cancellationToken);
            return Price(version.MonthlyPrice, request.StartDate, request.EndDate, request.PanoramaAgreed, request.PanoramaCaptureFee);
        }

        /// <summary>API-də UTC gecə yarısı ilə kodlaşdırılan Bakı təqvim günlərini qiymətləndirir; saatlı sorğunu rədd edir.</summary>
        private static ContractPricingResponse Price(decimal? monthlyPrice, DateTime start, DateTime end, bool panorama, decimal? fee)
        {
            if (start.Kind != DateTimeKind.Utc || end.Kind != DateTimeKind.Utc ||
                start.TimeOfDay != TimeSpan.Zero || end.TimeOfDay != TimeSpan.Zero)
                throw new BadRequestException(ErrorCode.ContractPricingDatesMustBeUtcMidnight);

            return ContractPricingPolicy.Calculate(monthlyPrice ?? throw new BusinessRuleException(ErrorCode.PackageMonthlyPriceRequired),
                DateOnly.FromDateTime(start), DateOnly.FromDateTime(end), panorama, fee);
        }

        /// <summary>Ekranda qəbul edilən yekunu server hesabı ilə tutuşdurur və yalnız server məbləğini sənədə ötürür.</summary>
        private static void ApplyPrice(CreateRestaurantContractRequest request, ContractPricingResponse pricing)
        {
            if ((request.ExpectedTotal ?? request.Amount) != pricing.Total)
                throw new BusinessRuleException(ErrorCode.ContractPricingChanged);
            request.Amount = pricing.Total;
            request.Pricing = pricing;
        }

        public async Task UpdateAsync(int restaurantId, int contractId, UpdateRestaurantContractRequest request)
        {
            if (restaurantId <= 0)
                throw new BusinessRuleException(ErrorCode.InvalidRestaurantId);

            if (contractId <= 0)
                throw new BusinessRuleException(ErrorCode.InvalidContractId);

            if (request is null)
                throw new BusinessRuleException(ErrorCode.ContractRequestRequired);

            EnsureCurrentUserCanAccessRestaurant(restaurantId);
            ValidateExpiryReminderDaysBefore(request.ExpiryReminderDaysBefore);
            ValidatePercent(request.CommissionPercent, nameof(request.CommissionPercent));

            var snapshot = await _contractRepository.Query(value => value.RestaurantId == restaurantId && value.Id == contractId)
                .SingleOrDefaultAsync() ?? throw new BusinessRuleException(ErrorCode.ContractNotFound);
            ValidateEditableContractDates(request.StartDate, request.EndDate, packageDates: snapshot.PackageFee.HasValue);
            var previousStatusId = snapshot.StatusId;
            var pendingSignatureStatusId = ContractStatusId(ContractStatus.PendingSignature);
            EnsureEditableContract(previousStatusId);

            var shouldResetSignatureFlow = previousStatusId == pendingSignatureStatusId;

            var restaurant = await _restaurantRepository.Query(x => x.Id == restaurantId)
                .Include(x => x.RestaurantGroup)
                .FirstOrDefaultAsync();
            if (restaurant is null)
                throw new BusinessRuleException(ErrorCode.RestaurantNotFound);

            request.PackageSnapshot = await ReadPackageSnapshotAsync(snapshot);
            request.FloorPlanIncluded = snapshot.FloorPlanIncluded;
            request.PanoramaAgreed = snapshot.PanoramaAgreed;
            if (snapshot.PackageFee.HasValue)
                ApplyPrice(request, Price(request.PackageSnapshot?.MonthlyPrice, request.StartDate, request.EndDate,
                    request.PanoramaAgreed, request.PanoramaCaptureFee ?? snapshot.PanoramaCaptureFee));
            else
                ValidateContractAmount(request.Amount);
            var file = await _contractFileService.GenerateAndUploadAsync(restaurant, snapshot.ContractNumber, request);
            Domain.Entities.RestaurantContract contract;
            try
            {
                contract = await PersistContractEditAsync(snapshot, request, file, shouldResetSignatureFlow);
            }
            catch (BusinessRuleException error) when (error.Code is ErrorCode.RestaurantContractChanged or ErrorCode.ContractNotFound)
            {
                await _contractFileService.DiscardUnlinkedAsync(file);
                throw;
            }

            await _auditLogService.RecordRestaurantActionAsync(
                restaurantId,
                AuditActions.ContractUpdated,
                new
                {
                    contractId = contract.Id,
                    contract.ContractNumber,
                    changedFields = BuildContractChangeDetails(
                        snapshot.StartDate,
                        contract.StartDate,
                        snapshot.EndDate,
                        contract.EndDate,
                        snapshot.Amount,
                        contract.Amount,
                        snapshot.CommissionPercent,
                        contract.CommissionPercent,
                        snapshot.StaffSettlementPeriod,
                        contract.StaffSettlementPeriod,
                        snapshot.ExpiryReminderDaysBefore,
                        contract.ExpiryReminderDaysBefore,
                        snapshot.ExpiryReminderAt,
                        contract.ExpiryReminderAt,
                        snapshot.PaymentPolicyId,
                        contract.PaymentPolicyId,
                        snapshot.FileId,
                        contract.FileId,
                        previousStatusId,
                        contract.StatusId),
                    previousStatusId,
                    currentStatusId = contract.StatusId,
                    requiresResendForSignature = shouldResetSignatureFlow
                },
                AuditEntityTypes.Contract,
                contract.Id,
                contract.ContractNumber);
        }

        public async Task<List<RestaurantContractResponse>> GetByRestaurantAsync(int restaurantId)
        {
            if (restaurantId <= 0)
                throw new BusinessRuleException(ErrorCode.InvalidRestaurantId);

            EnsureCurrentUserCanAccessRestaurant(restaurantId);

            var contracts = await _contractRepository.GetByRestaurantAsync(restaurantId);
            var response = new List<RestaurantContractResponse>(contracts.Count);

            foreach (var contract in contracts)
            {
                response.Add(await MapToResponseAsync(contract));
            }

            return response;
        }

        public async Task<PaginatedList<RestaurantContractResponse>> GetPagedByRestaurantAsync(
            int restaurantId,
            RestaurantContractFilterRequest request)
        {
            if (restaurantId <= 0)
                throw new BusinessRuleException(ErrorCode.InvalidRestaurantId);

            EnsureCurrentUserCanAccessRestaurant(restaurantId);

            request ??= new RestaurantContractFilterRequest();
            var pagination = PaginationFilterNormalizer.Normalize(
                new PaginationFilter(request.PageNumber, request.PageSize));

            var query = _contractRepository.Query(x => x.RestaurantId == restaurantId)
                .Include(x => x.Status)
                .Include(x => x.File)
                .Include(x => x.SignedByUser)
                .Include(x => x.PackageVersion)
                .AsQueryable();

            if (request.StatusId.HasValue && request.StatusId.Value > 0)
                query = query.Where(x => x.StatusId == request.StatusId.Value);

            var search = NormalizeSearch(request.Search);
            if (search is not null)
            {
                query = query.Where(x =>
                    x.ContractNumber.ToLower().Contains(search) ||
                    (x.Status != null && x.Status.Name.ToLower().Contains(search)));
            }

            if (request.EndDateFrom.HasValue)
            {
                var endDateFromUtc = DateTimeRangeNormalizer.ToUtcRangeStart(request.EndDateFrom.Value);
                var packageFromUtc = endDateFromUtc.TimeOfDay == TimeSpan.Zero
                    ? ContractCalendar.MidnightUtc(endDateFromUtc) : endDateFromUtc;
                query = query.Where(x => x.EndDate.HasValue && x.EndDate.Value >= (x.PackageFee.HasValue ? packageFromUtc : endDateFromUtc));
            }

            if (request.EndDateTo.HasValue)
            {
                var endDateToUtc = DateTimeRangeNormalizer.ToUtcRangeEnd(request.EndDateTo.Value);
                var requested = DateTimeRangeNormalizer.ToUtcInstant(request.EndDateTo.Value);
                var packageToUtc = requested.TimeOfDay == TimeSpan.Zero
                    ? ContractCalendar.MidnightUtc(requested.AddDays(1)).AddTicks(-1) : endDateToUtc;
                query = query.Where(x => x.EndDate.HasValue && x.EndDate.Value <= (x.PackageFee.HasValue ? packageToUtc : endDateToUtc));
            }

            if (request.ExpiringInDays.HasValue && request.ExpiringInDays.Value > 0)
            {
                var nowUtc = _clock.GetUtcNow().UtcDateTime;
                var limitUtc = nowUtc.AddDays(request.ExpiringInDays.Value);
                query = query.Where(RestaurantContractEndPolicy.NotEndedAt(nowUtc))
                    .Where(x => x.EndDate <= limitUtc);
            }

            var totalCount = await query.CountAsync();
            var contracts = await query
                .OrderByDescending(x => x.StatusId == ContractStatusId(ContractStatus.Active))
                .ThenBy(x => x.EndDate ?? DateTime.MaxValue)
                .ThenByDescending(x => x.Id)
                .Skip((pagination.PageNumber - 1) * pagination.PageSize)
                .Take(pagination.PageSize)
                .ToListAsync();

            var items = new List<RestaurantContractResponse>(contracts.Count);
            foreach (var contract in contracts)
            {
                items.Add(await MapToResponseAsync(contract));
            }

            return new PaginatedList<RestaurantContractResponse>(
                items,
                totalCount,
                pagination.PageNumber,
                pagination.PageSize);
        }

        public async Task<RestaurantContractResponse> GetActiveAsync(int restaurantId)
        {
            EnsureCurrentUserCanAccessRestaurant(restaurantId);

            var contract = await _contractRepository.GetActiveByRestaurantAsync(restaurantId);
            if (contract is null)
                throw new BusinessRuleException(ErrorCode.RestaurantActiveContractRequired);

            return await MapToResponseAsync(contract);
        }

        public async Task<List<WorkflowActionResponse>> GetAvailableActionsAsync(int restaurantId, int contractId)
        {
            EnsureCurrentUserCanAccessRestaurant(restaurantId);

            var contract = await GetTrackedContractAsync(restaurantId, contractId);
            return await ResolveAvailableActionsAsync(contract);
        }

        public async Task ActivateAsync(int restaurantId, int contractId)
        {
            EnsureCurrentUserCanAccessRestaurant(restaurantId);
            var (contract, nowUtc, replacedContractId) = await ActivateContractAsync(restaurantId, contractId, scheduled: false);
            if (contract is null)
                return;
            if (contract.StatusId == ContractStatusId(ContractStatus.Scheduled))
            {
                await _auditLogService.RecordRestaurantActionAsync(
                    restaurantId,
                    AuditActions.ContractScheduled,
                    new
                    {
                        contractId = contract.Id,
                        contract.ContractNumber,
                        contract.StartDate,
                        scheduledAt = nowUtc
                    },
                    AuditEntityTypes.Contract,
                    contract.Id,
                    contract.ContractNumber);

                return;
            }

            var owner = await GetRestaurantOwnerAsync(restaurantId);
            await NotifyOwnerContractActivatedAsync(contract, owner.UserId);
            await NotifyRestaurantUsersContractAccessChangedAsync(restaurantId, "ContractActivated",
                $"{contract.ContractNumber} nömrəli müqavilə aktivləşdirildi. Restoran üzrə icazələr yenilənir.");

            await _auditLogService.RecordRestaurantActionAsync(
                restaurantId,
                AuditActions.ContractActivated,
                new
                {
                    contractId = contract.Id,
                    contract.ContractNumber,
                    contract.SignedAt,
                    contract.SignedByUserId,
                    replacedContractId
                },
                AuditEntityTypes.Contract,
                contract.Id,
                contract.ContractNumber);
        }
        public async Task SendForSignatureAsync(int restaurantId, int contractId)
        {
            EnsureCurrentUserCanAccessRestaurant(restaurantId);
            var (contract, owner) = await ChangeSignatureStateAsync(restaurantId, contractId, approve: false);

            await NotifyOwnerContractPendingApprovalAsync(contract, owner.UserId);

            await _auditLogService.RecordRestaurantActionAsync(
                restaurantId,
                AuditActions.ContractSentForSignature,
                new
                {
                    contractId = contract.Id,
                    contract.ContractNumber,
                    ownerUserId = owner.UserId
                },
                AuditEntityTypes.Contract,
                contract.Id,
                contract.ContractNumber);
        }

        public async Task ApproveAsync(
            int restaurantId,
            int contractId,
            bool hasAcceptedContractTerms,
            string? acceptanceText)
        {
            EnsureOwnerAcceptedContractTerms(hasAcceptedContractTerms, acceptanceText);
            EnsureCurrentUserCanAccessRestaurant(restaurantId);
            var (contract, owner) = await ChangeSignatureStateAsync(restaurantId, contractId, approve: true);

            await NotifyAdminsContractOwnerApprovedAsync(contract, owner.User, acceptanceText!);

            await _auditLogService.RecordRestaurantActionAsync(
                restaurantId,
                AuditActions.ContractOwnerApproved,
                new
                {
                    contractId = contract.Id,
                    contract.ContractNumber,
                    contract.SignedAt,
                    contract.SignedByUserId,
                    acceptanceText
                },
                AuditEntityTypes.Contract,
                contract.Id,
                contract.ContractNumber);
        }

        /// <summary>Sənəd hazırlığından sonra statusu və ilkin faylı restoran kilidində yoxlayıb yalnız redaktə sahələrini yazır.</summary>
        private async Task<Domain.Entities.RestaurantContract> PersistContractEditAsync(
            Domain.Entities.RestaurantContract snapshot, UpdateRestaurantContractRequest request, Domain.Entities.File file,
            bool resetSignature)
        {
            await using var transaction = await _transactions.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
            await _restaurantRepository.AcquireScheduleLockAsync(snapshot.RestaurantId);
            var current = await _contractRepository.Query(value => value.RestaurantId == snapshot.RestaurantId && value.Id == snapshot.Id)
                .Select(value => new { value.StatusId, value.FileId }).SingleOrDefaultAsync();
            if (current is null || current.StatusId != snapshot.StatusId || current.FileId != snapshot.FileId)
                throw new BusinessRuleException(ErrorCode.RestaurantContractChanged);

            var contract = await GetTrackedContractAsync(snapshot.RestaurantId, snapshot.Id);
            var (startUtc, endUtc) = ResolveEditedTerm(snapshot, request);
            contract.StartDate = startUtc;
            contract.EndDate = endUtc;
            contract.Amount = request.Amount;
            contract.PackageFee = request.Pricing?.PackageFee;
            contract.PanoramaCaptureFee = request.Pricing?.PanoramaCaptureFee;
            contract.CommissionPercent = request.CommissionPercent;
            contract.StaffSettlementPeriod = request.StaffSettlementPeriod;
            contract.ExpiryReminderDaysBefore = request.ExpiryReminderDaysBefore;
            contract.ExpiryReminderAt = CalculateExpiryReminderAt(endUtc, request.ExpiryReminderDaysBefore);
            contract.ExpiryReminderSentAt = null;
            contract.PaymentPolicyId = request.PaymentPolicyId;
            contract.File = file;
            contract.OwnerApprovedDocumentFileId = null;
            if (resetSignature)
            {
                contract.StatusId = ContractStatusId(ContractStatus.Draft);
                contract.SignedAt = null;
                contract.SignedByUserId = null;
            }
            await _contractRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            return contract;
        }

        /// <summary>İmzaya göndərişi və sahibkar təsdiqini redaktə və aktivləşmə ilə eyni restoran kilidində saxlayır.</summary>
        private async Task<(Domain.Entities.RestaurantContract Contract, Domain.Entities.UserRestaurant Owner)> ChangeSignatureStateAsync(
            int restaurantId, int contractId, bool approve)
        {
            await using var transaction = await _transactions.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
            await _restaurantRepository.AcquireScheduleLockAsync(restaurantId);
            var contract = await GetTrackedContractAsync(restaurantId, contractId);
            ValidatePersistedContractDates(contract.StartDate, contract.EndDate);
            EnsureContractHasNotExpired(contract.EndDate);
            await EnsureWorkflowActionAllowedAsync(contract, approve ? ContractActionCode.Approve : ContractActionCode.SendForSignature);
            var owner = await GetRestaurantOwnerAsync(restaurantId);
            if (approve)
            {
                var actor = GetCurrentUserId();
                if (owner.UserId != actor)
                    throw new BusinessRuleException(ErrorCode.OnlyRestaurantOwnerCanApproveContract);
                contract.StatusId = ContractStatusId(ContractStatus.OwnerApproved);
                contract.SignedAt = DateTime.UtcNow;
                contract.SignedByUserId = actor;
                contract.OwnerApprovedDocumentFileId = contract.FileId;
            }
            else
            {
                contract.StatusId = ContractStatusId(ContractStatus.PendingSignature);
            }
            await _contractRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            return (contract, owner);
        }

        public async Task TerminateAsync(int restaurantId, int contractId)
        {
            EnsureCurrentUserCanAccessRestaurant(restaurantId);

            var owner = await GetRestaurantOwnerAsync(restaurantId);
            var contract = await TerminateContractAsync(restaurantId, contractId);

            await NotifyOwnerContractTerminatedAsync(contract, owner.UserId);
            await NotifyRestaurantUsersContractAccessChangedAsync(
                contract.RestaurantId,
                "ContractTerminated",
                $"{contract.ContractNumber} nömrəli müqavilə ləğv edildi. Restoran üzrə icazələr yenilənir.");

            await _auditLogService.RecordRestaurantActionAsync(
                restaurantId,
                AuditActions.ContractTerminated,
                new
                {
                    contractId = contract.Id,
                    contract.ContractNumber,
                    contract.StatusId
                },
                AuditEntityTypes.Contract,
                contract.Id,
                contract.ContractNumber);
        }

        public async Task EnsureRestaurantHasActiveContractAsync(int restaurantId)
        {
            if (!await _contractRepository.HasActiveContractAsync(restaurantId))
                throw new BusinessRuleException(ErrorCode.RestaurantActiveContractRequired);
        }

        public async Task<int> ExpireActiveContractsAsync(int batchSize)
        {
            if (batchSize <= 0)
                batchSize = 100;

            var nowUtc = _clock.GetUtcNow().UtcDateTime;
            var candidates = await _contractRepository.GetExpiredActiveContractsAsync(nowUtc, batchSize);
            var expiredCount = 0;
            foreach (var candidate in candidates)
            {
                var contract = await ExpireContractAsync(candidate.RestaurantId, candidate.Id, nowUtc);
                if (contract is null)
                    continue;
                expiredCount++;
                await NotifyOwnerContractExpiredAsync(contract);
                await NotifyRestaurantUsersContractAccessChangedAsync(
                    contract.RestaurantId,
                    "ContractExpired",
                    $"{contract.ContractNumber} nömrəli müqavilənin müddəti bitdi. Restoran üzrə icazələr yenilənir.");

                await _auditLogService.RecordRestaurantActionAsync(
                    contract.RestaurantId,
                    AuditActions.ContractExpired,
                    new
                    {
                        contractId = contract.Id,
                        contract.ContractNumber,
                        contract.EndDate,
                        expiredAt = nowUtc
                    },
                    AuditEntityTypes.Contract,
                    contract.Id,
                    contract.ContractNumber);
            }

            return expiredCount;
        }

        public async Task<int> ActivateDueScheduledContractsAsync(int batchSize)
        {
            if (batchSize <= 0)
                batchSize = 100;

            var nowUtc = _clock.GetUtcNow().UtcDateTime;
            var scheduledContracts = await _contractRepository.GetScheduledContractsDueForActivationAsync(nowUtc, batchSize);
            var activatedCount = 0;
            foreach (var candidate in scheduledContracts)
            {
                var (contract, activatedAt, _) = await ActivateContractAsync(candidate.RestaurantId, candidate.Id, scheduled: true);
                if (contract is null)
                    continue;
                activatedCount++;
                var owner = await GetRestaurantOwnerAsync(contract.RestaurantId);
                await NotifyOwnerContractActivatedAsync(contract, owner.UserId);
                await NotifyRestaurantUsersContractAccessChangedAsync(
                    contract.RestaurantId,
                    "ContractActivated",
                    $"{contract.ContractNumber} nömrəli müqavilə aktivləşdirildi. Restoran üzrə icazələr yenilənir.");

                await _auditLogService.RecordRestaurantActionAsync(
                    contract.RestaurantId,
                    AuditActions.ContractActivated,
                    new
                    {
                        contractId = contract.Id,
                        contract.ContractNumber,
                        activatedAt,
                        activatedBy = "system"
                    },
                    AuditEntityTypes.Contract,
                    contract.Id,
                    contract.ContractNumber);
            }

            return activatedCount;
        }

        public async Task<int> SendExpiryRemindersAsync(int batchSize)
        {
            if (batchSize <= 0)
                batchSize = 100;

            var nowUtc = DateTime.UtcNow;
            var contracts = await _contractRepository.GetContractsNeedingExpiryReminderAsync(nowUtc, batchSize);
            var sentCount = 0;

            foreach (var contract in contracts)
            {
                var owner = await _userRestaurantRepository.GetActiveOwnerByRestaurantAsync(contract.RestaurantId);
                if (owner is null)
                    continue;

                var remainingDays = CalculateRemainingDays(nowUtc, contract.EndDate);
                await NotifyOwnerContractExpiryReminderAsync(contract, owner.UserId, remainingDays);

                contract.ExpiryReminderSentAt = nowUtc;
                await _contractRepository.Update(contract);
                sentCount++;

                await _auditLogService.RecordRestaurantActionAsync(
                    contract.RestaurantId,
                    AuditActions.ContractExpiryReminderSent,
                    new
                    {
                        contractId = contract.Id,
                        contract.ContractNumber,
                        contract.EndDate,
                        contract.Amount,
                        remainingDays,
                        reminderSentAt = nowUtc
                    },
                    AuditEntityTypes.Contract,
                    contract.Id,
                    contract.ContractNumber);
            }

            if (sentCount == 0)
                return 0;

            await _contractRepository.SaveChangesAsync();
            return sentCount;
        }

        private async Task<Domain.Entities.RestaurantContract> GetTrackedContractAsync(int restaurantId, int contractId)
        {
            if (restaurantId <= 0)
                throw new BusinessRuleException(ErrorCode.InvalidRestaurantId);

            if (contractId <= 0)
                throw new BusinessRuleException(ErrorCode.InvalidContractId);

            var contract = await _contractRepository.GetTrackedByRestaurantAsync(restaurantId, contractId);
            if (contract is null)
                throw new BusinessRuleException(ErrorCode.ContractNotFound);

            return contract;
        }

        /// <summary>Formun təqvim tarixlərini saxlayır, real başlanğıc və bitmə anlarını ayrıca qaytarır.</summary>
        private async Task<RestaurantContractResponse> MapToResponseAsync(Domain.Entities.RestaurantContract contract)
        {
            return new RestaurantContractResponse
            {
                Id = contract.Id,
                RestaurantId = contract.RestaurantId,
                Package = contract.PackageVersion is { } version && contract.PackageNameSnapshot is { } packageName
                    ? ToPackageSnapshot(version, packageName)
                    : null,
                FloorPlanIncluded = contract.FloorPlanIncluded,
                PanoramaAgreed = contract.PanoramaAgreed,
                PackageActivatedAt = contract.PackageActivatedAt,
                SupersededAt = contract.SupersededAt,
                ContractNumber = contract.ContractNumber,
                StartDate = contract.PackageFee.HasValue ? ContractCalendar.DateToken(contract.StartDate) : contract.StartDate,
                EndDate = contract.PackageFee.HasValue && contract.EndDate.HasValue
                    ? ContractCalendar.DateToken(contract.EndDate.Value) : contract.EndDate,
                EffectiveStartAt = contract.StartDate,
                EffectiveEndAt = contract.EndDate,
                Amount = contract.Amount,
                Pricing = contract is { PackageFee: { } packageFee, PackageVersion.MonthlyPrice: { } monthlyPrice }
                    ? new(monthlyPrice, packageFee, contract.PanoramaCaptureFee ?? 0m, contract.Amount)
                    : null,
                CommissionPercent = contract.CommissionPercent,
                StaffSettlementPeriod = contract.StaffSettlementPeriod,
                ExpiryReminderDaysBefore = contract.ExpiryReminderDaysBefore,
                ExpiryReminderAt = contract.ExpiryReminderAt,
                ExpiryReminderSentAt = contract.ExpiryReminderSentAt,
                PaymentPolicyId = contract.PaymentPolicyId,
                StatusId = contract.StatusId,
                StatusName = contract.Status?.Name,
                FileId = contract.FileId,
                FileUrl = contract.FileId.HasValue
                    ? _fileAccessUrlService.BuildViewUrl(contract.FileId.Value)
                    : null,
                FileDownloadUrl = contract.FileId.HasValue
                    ? _fileAccessUrlService.BuildDownloadUrl(contract.FileId.Value)
                    : null,
                SignedAt = contract.SignedAt,
                SignedByUserId = contract.SignedByUserId,
                SignedByUserName = contract.SignedByUser is null
                    ? null
                    : $"{contract.SignedByUser.Name} {contract.SignedByUser.Surname}".Trim(),
                AvailableActions = await ResolveAvailableActionsAsync(contract)
            };
        }

        private static string? NormalizeSearch(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            return value.Trim().ToLower();
        }

        private Task<List<WorkflowActionResponse>> ResolveAvailableActionsAsync(Domain.Entities.RestaurantContract contract)
            => _workflowActionService.GetAvailableActionsAsync(
                ContractFlowCode,
                contract.StatusId,
                contract.RestaurantId,
                contract.Id);

        private Task EnsureWorkflowActionAllowedAsync(Domain.Entities.RestaurantContract contract, string actionCode)
            => _workflowActionService.EnsureCanExecuteAsync(
                ContractFlowCode,
                contract.StatusId,
                actionCode,
                contract.RestaurantId,
                contract.Id);

        /// <summary>Müqavilə və cari paket seçimini eyni DB tranzaksiyasında saxlayır.</summary>
        private async Task PersistNewPackageContractAsync(Domain.Entities.RestaurantContract contract, int packageId)
        {
            await using var transaction = await _transactions.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
            await _restaurantRepository.AcquireScheduleLockAsync(contract.RestaurantId);
            await _packages.AcquireWriteLockAsync(packageId, CancellationToken.None);
            var fresh = await _packageCatalog.RequireCurrentVersionAsync(contract.PackageVersionId!.Value, CancellationToken.None);
            if (fresh.Package.Name != contract.PackageNameSnapshot)
                throw new BusinessRuleException(ErrorCode.PackageChanged);
            if (await _contractRepository.CheckExistAsync(value => value.ContractNumber == contract.ContractNumber))
                throw new BusinessRuleException(ErrorCode.ContractNumberGenerationFailed);
            var nowUtc = _clock.GetUtcNow().UtcDateTime;
            contract.ReplacesContractId = await _contractRepository.Query(value => value.RestaurantId == contract.RestaurantId &&
                    value.StatusId == ContractStatusId(ContractStatus.Active))
                .Where(RestaurantContractEndPolicy.NotEndedAt(nowUtc))
                .Select(value => (int?)value.Id).SingleOrDefaultAsync();
            await _contractRepository.Add(contract);
            await _contractRepository.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        /// <summary>Müqavilə üçün dəyişməz versiya tərkibini və müqaviləyə yazılmış adı göstərir.</summary>
        private static ContractPackageResponse ToPackageSnapshot(Domain.Entities.RestaurantPackageVersion version, string name)
            => new(version.PackageId, version.Id, version.Version, name, PackageModulePolicy.Codes(version.Modules), version.MonthlyPrice);

        /// <summary>Qiymət təklifi və redaktə üçün eyni qaralama və təsdiq gözləmə sərhədini tətbiq edir.</summary>
        private static void EnsureEditableContract(int statusId)
        {
            if (statusId != ContractStatusId(ContractStatus.Draft) && statusId != ContractStatusId(ContractStatus.PendingSignature))
                throw new BusinessRuleException(GetContractEditBlockedMessage(statusId));
        }

        /// <summary>Mövcud müqavilənin sənədini yeniləyəndə ilkin paket şərtlərini saxlayır.</summary>
        private async Task<ContractPackageResponse?> ReadPackageSnapshotAsync(Domain.Entities.RestaurantContract contract)
        {
            if (contract.PackageVersionId is null || contract.PackageNameSnapshot is null)
                return null;
            var original = await _contractRepository.Query(value => value.Id == contract.Id)
                .Select(value => value.PackageVersion).SingleAsync();
            return ToPackageSnapshot(original!, contract.PackageNameSnapshot);
        }

        /// <summary>Aktivləşmə və əvvəlki müqavilənin tarixçəyə keçidini restoran kilidində atomik saxlayır.</summary>
        private async Task<(Domain.Entities.RestaurantContract? Contract, DateTime Now, int? ReplacedId)> ActivateContractAsync(
            int restaurantId, int contractId, bool scheduled)
        {
            await using var transaction = await _transactions.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
            await _restaurantRepository.AcquireScheduleLockAsync(restaurantId);
            var now = _clock.GetUtcNow().UtcDateTime;
            var contract = await GetTrackedContractAsync(restaurantId, contractId);
            if (!scheduled)
            {
                ValidateContractCanEnterActivationFlow(contract.StartDate, contract.EndDate, now);
                await EnsureWorkflowActionAllowedAsync(contract, ContractActionCode.Activate);
                if (contract.StartDate > now)
                {
                    contract.StatusId = ContractStatusId(ContractStatus.Scheduled);
                    await _contractRepository.SaveChangesAsync();
                    await transaction.CommitAsync();
                    return (contract, now, null);
                }
            }
            else if (contract.StatusId != ContractStatusId(ContractStatus.Scheduled) || contract.StartDate > now || contract.EndDate <= now)
            {
                return (null, now, null);
            }

            var previous = await _contractRepository.QueryTracked(value => value.RestaurantId == restaurantId &&
                    value.Id != contractId && value.StatusId == ContractStatusId(ContractStatus.Active)).SingleOrDefaultAsync();
            int? replaced = null;
            if (previous is not null)
            {
                var expired = previous.EndDate <= now;
                if (!expired)
                {
                    if (scheduled)
                        return (null, now, null);
                    if (contract.PackageVersionId is null || contract.ReplacesContractId != previous.Id)
                        throw new BusinessRuleException(ErrorCode.RestaurantAlreadyHasActiveContract);
                    previous.SupersededAt = now;
                    replaced = previous.Id;
                }
                previous.StatusId = ContractStatusId(expired ? ContractStatus.Expired : ContractStatus.Terminated);
                // Unikal aktiv müqavilə indeksinə görə əvvəlcə köhnə sətri tranzaksiya daxilində bağlayırıq.
                await _contractRepository.SaveChangesAsync();
            }

            contract.StatusId = ContractStatusId(ContractStatus.Active);
            if (!scheduled)
            {
                contract.SignedAt ??= now;
                contract.SignedByUserId ??= GetCurrentUserId();
            }
            if (contract.PackageVersionId.HasValue)
            {
                contract.PackageActivatedAt = now;
                if (contract.FloorPlanIncluded && previous?.FloorPlanIncluded != true)
                    await EnableContractFloorPlanAsync(restaurantId);
            }
            await _contractRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            return (contract, now, replaced);
        }

        /// <summary>Müqavilə hüququ açıldıqda saxlanmış planı və mövcud media versiya qaydasını qoruyur.</summary>
        private async Task EnableContractFloorPlanAsync(int restaurantId)
        {
            var plan = await _floorPlans.QueryTracked(value => value.RestaurantId == restaurantId).SingleOrDefaultAsync();
            if (plan is null)
            {
                await _floorPlans.Add(new Domain.Entities.RestaurantFloorPlan { RestaurantId = restaurantId, Enabled = true, Version = 1 });
                return;
            }
            if (plan.Enabled)
                return;
            if (plan.Version == int.MaxValue)
                throw new BusinessRuleException(ErrorCode.FloorPlanChanged);
            plan.Enabled = true;
            plan.Version++;
        }

        /// <summary>Ləğv və aktivləşmə yarışını önləyir, paket hüququnun faktiki son anını yazır.</summary>
        private async Task<Domain.Entities.RestaurantContract> TerminateContractAsync(int restaurantId, int contractId)
        {
            await using var transaction = await _transactions.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
            await _restaurantRepository.AcquireScheduleLockAsync(restaurantId);
            var contract = await GetTrackedContractAsync(restaurantId, contractId);
            await EnsureWorkflowActionAllowedAsync(contract, ContractActionCode.Terminate);
            contract.StatusId = ContractStatusId(ContractStatus.Terminated);
            if (contract.PackageActivatedAt.HasValue)
                contract.PackageTerminatedAt = DateTime.UtcNow;
            await _contractRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            return contract;
        }

        /// <summary>Bitmə sərhədini restoran kilidi altında yoxlayır və paralel aktivləşmədən sonra statusu təkrar yazmır.</summary>
        private async Task<Domain.Entities.RestaurantContract?> ExpireContractAsync(int restaurantId, int contractId, DateTime now)
        {
            await using var transaction = await _transactions.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
            await _restaurantRepository.AcquireScheduleLockAsync(restaurantId);
            var contract = await _contractRepository.GetTrackedByRestaurantAsync(restaurantId, contractId);
            if (contract is null || contract.StatusId != ContractStatusId(ContractStatus.Active) ||
                !RestaurantContractEndPolicy.HasEnded(contract, now))
                return null;
            contract.StatusId = ContractStatusId(ContractStatus.Expired);
            await _contractRepository.SaveChangesAsync();
            await transaction.CommitAsync();
            return contract;
        }

        private static int ContractStatusId(ContractStatus status)
            => StatusIds.Contract(status);
        private static string GetContractEditBlockedMessage(int statusId)
        {
            if (statusId == ContractStatusId(ContractStatus.OwnerApproved))
                return "Owner-approved contracts cannot be edited. Create a new draft contract if terms changed.";

            if (statusId == ContractStatusId(ContractStatus.Scheduled))
                return "Scheduled contracts cannot be edited. Use a dedicated reschedule flow before the start date.";

            if (statusId == ContractStatusId(ContractStatus.Active))
                return "Active contracts cannot be edited.";

            if (statusId == ContractStatusId(ContractStatus.Expired))
                return "Expired contracts cannot be edited.";

            if (statusId == ContractStatusId(ContractStatus.Terminated))
                return "Terminated contracts cannot be edited.";

            return "Only draft contracts can be edited. Contracts waiting for signature are returned to draft before resend.";
        }


        private static void EnsureOwnerAcceptedContractTerms(bool hasAcceptedContractTerms, string? acceptanceText)
        {
            if (!hasAcceptedContractTerms)
                throw new BusinessRuleException(ErrorCode.ContractTermsMustBeAccepted);

            if (string.IsNullOrWhiteSpace(acceptanceText))
                throw new BusinessRuleException(ErrorCode.ContractAcceptanceTextRequired);
        }

        private async Task<Domain.Entities.UserRestaurant> GetRestaurantOwnerAsync(int restaurantId)
        {
            var owner = await _userRestaurantRepository.GetActiveOwnerByRestaurantAsync(restaurantId);
            if (owner is null)
                throw new BusinessRuleException(ErrorCode.RestaurantOwnerNotAssigned);

            return owner;
        }

        private Task NotifyOwnerContractPendingApprovalAsync(
            Domain.Entities.RestaurantContract contract,
            int ownerUserId)
            => CreateContractNotificationAsync(
                ownerUserId,
                contract,
                NotificationType.ContractPendingApproval,
                "Müqavilə təsdiqinizi gözləyir",
                $"{contract.ContractNumber} nömrəli müqavilə təsdiq üçün sizə göndərildi.");

        private Task NotifyOwnerContractActivatedAsync(
            Domain.Entities.RestaurantContract contract,
            int ownerUserId)
            => CreateContractNotificationAsync(
                ownerUserId,
                contract,
                NotificationType.ContractActivated,
                "Müqavilə aktivləşdirildi",
                $"{contract.ContractNumber} nömrəli müqaviləniz aktivləşdirildi.");

        private Task NotifyOwnerContractTerminatedAsync(
            Domain.Entities.RestaurantContract contract,
            int ownerUserId)
            => CreateContractNotificationAsync(
                ownerUserId,
                contract,
                NotificationType.ContractTerminated,
                "Müqavilə ləğv edildi",
                $"{contract.ContractNumber} nömrəli müqaviləniz ləğv edildi.");

        private Task NotifyOwnerContractExpiryReminderAsync(
            Domain.Entities.RestaurantContract contract,
            int ownerUserId,
            int remainingDays)
            => CreateContractNotificationAsync(
                ownerUserId,
                contract,
                NotificationType.ContractExpiryReminder,
                "Müqavilənin müddəti bitmək üzrədir",
                BuildExpiryReminderMessage(contract, remainingDays));

        private async Task NotifyOwnerContractExpiredAsync(Domain.Entities.RestaurantContract contract)
        {
            var owner = await _userRestaurantRepository.GetActiveOwnerByRestaurantAsync(contract.RestaurantId);
            if (owner is null)
                return;

            await CreateContractNotificationAsync(
                owner.UserId,
                contract,
                NotificationType.ContractExpired,
                "Müqavilənin müddəti bitdi",
                $"{contract.ContractNumber} nömrəli müqavilənizin müddəti bitdi.");
        }

        private async Task NotifyRestaurantUsersContractAccessChangedAsync(
            int restaurantId,
            string reason,
            string message)
        {
            var assignments = await _userRestaurantRepository.GetActiveByRestaurantAndRolesAsync(
                restaurantId,
                new[]
                {
                    (int)RoleCode.Owner,
                    (int)RoleCode.Manager,
                    (int)RoleCode.Waiter,
                    (int)RoleCode.Kitchen
                });

            foreach (var assignment in assignments)
            {
                await _userRealtimeNotifier.NotifyRestaurantAccessChangedAsync(
                    assignment.UserId,
                    restaurantId,
                    reason,
                    message);
            }
        }

        private async Task NotifyAdminsContractOwnerApprovedAsync(
            Domain.Entities.RestaurantContract contract,
            Domain.Entities.User owner,
            string acceptanceText)
        {
            var admins = await _userRepository.GetActiveUsersByRoleAsync((int)RoleCode.SuperAdmin);
            if (admins.Count == 0)
                return;

            var title = "Müqavilə sahibkar tərəfindən təsdiqləndi";
            var message = LimitNotificationMessage(
                $"{contract.ContractNumber} nömrəli müqavilə {owner.Name} {owner.Surname} tərəfindən təsdiqləndi. Təsdiq mətni: {acceptanceText}");

            foreach (var admin in admins)
            {
                await CreateContractNotificationAsync(
                    admin.Id,
                    contract,
                    NotificationType.ContractOwnerApproved,
                    title,
                    message);

            }
        }

        private Task CreateContractNotificationAsync(
            int userId,
            Domain.Entities.RestaurantContract contract,
            NotificationType type,
            string title,
            string message)
            => _notificationService.CreateAsync(new CreateNotificationRequest
            {
                UserId = userId,
                RestaurantId = contract.RestaurantId,
                Title = title,
                Message = LimitNotificationMessage(message),
                TypeId = (int)type,
                ChannelId = (int)NotificationChannel.InApp,
                PayloadJson = BuildContractNotificationPayload(contract),
                RelatedEntityType = AuditEntityTypes.Contract,
                RelatedEntityId = contract.Id
            });

        private static string BuildContractNotificationPayload(Domain.Entities.RestaurantContract contract)
            => JsonSerializer.Serialize(new
            {
                restaurantId = contract.RestaurantId,
                contractId = contract.Id,
                contractNumber = contract.ContractNumber
            }, NotificationJsonOptions);

        private static string BuildExpiryReminderMessage(
            Domain.Entities.RestaurantContract contract,
            int remainingDays)
        {
            var end = contract.PackageFee.HasValue && contract.EndDate.HasValue
                ? ContractCalendar.LocalTime(contract.EndDate.Value) : contract.EndDate;
            var endDate = end?.ToString("yyyy-MM-dd HH:mm") ?? "-";
            var amount = FormatMoney(contract.Amount);

            return $"{contract.ContractNumber} nömrəli müqavilənin bitməsinə {remainingDays} gün qalıb. Bitmə vaxtı: {endDate}. Məbləğ: {amount}.";
        }

        private static string LimitNotificationMessage(string message)
            => message.Length <= 1000 ? message : message[..1000];

        private async Task<string> GenerateContractNumberAsync(int restaurantId, DateTime startDate)
        {
            var year = startDate.Year;
            var prefix = $"EC-{year}-{restaurantId:D5}-";
            var sequence = await _contractRepository.Query(x => x.ContractNumber.StartsWith(prefix))
                .CountAsync() + 1;

            for (var attempt = 0; attempt < 100; attempt++)
            {
                var contractNumber = $"{prefix}{sequence + attempt:D5}";
                var exists = await _contractRepository.CheckExistAsync(x => x.ContractNumber == contractNumber);

                if (!exists)
                    return contractNumber;
            }

            throw new BusinessRuleException(ErrorCode.ContractNumberGenerationFailed);
        }

        /// <summary>Qiymətli müqavilədə keçmiş günü Bakı təqviminə, köhnə axında əvvəlki UTC qaydasına görə yoxlayır.</summary>
        private void ValidateEditableContractDates(DateTime startDate, DateTime? endDate, bool packageDates)
        {
            ValidateContractDateRange(startDate, endDate);

            var now = _clock.GetUtcNow().UtcDateTime;
            var today = packageDates ? ContractCalendar.LocalTime(now).Date : now.Date;
            if (startDate.Date < today)
                throw new BusinessRuleException(ErrorCode.ContractStartDateCannotBeInPast);
        }

        /// <summary>Tarixlər dəyişməyibsə mövcud şərtin dəqiq anlarını saxlayır; yeni müddəti Bakı gecə yarısıyla saxlayır.</summary>
        private static (DateTime Start, DateTime End) ResolveEditedTerm(Domain.Entities.RestaurantContract snapshot,
            UpdateRestaurantContractRequest request)
        {
            if (request.Pricing is null)
                return (request.StartDate, request.EndDate);
            if (snapshot.EndDate is { } end && ContractCalendar.DateToken(snapshot.StartDate) == request.StartDate &&
                ContractCalendar.DateToken(end) == request.EndDate)
                return (snapshot.StartDate, end);
            return (ContractCalendar.MidnightUtc(request.StartDate), ContractCalendar.MidnightUtc(request.EndDate));
        }

        private static void ValidatePersistedContractDates(DateTime startDate, DateTime? endDate)
            => ValidateContractDateRange(startDate, endDate);

        /// <summary>Aktivləşdirmədə saxlanmış UTC intervalının bitmədiyini eyni server saatına görə yoxlayır.</summary>
        private static void ValidateContractCanEnterActivationFlow(DateTime startDate, DateTime? endDate, DateTime now)
        {
            ValidateContractDateRange(startDate, endDate);

            if (endDate!.Value <= now)
                throw new BusinessRuleException(ErrorCode.ExpiredContractCannotBeActivated);
        }

        private static void ValidateContractDateRange(DateTime startDate, DateTime? endDate)
        {
            if (startDate == default)
                throw new BusinessRuleException(ErrorCode.ContractStartDateRequired);

            if (!endDate.HasValue)
                throw new BusinessRuleException(ErrorCode.ContractEndDateRequired);

            if (endDate.Value <= startDate)
                throw new BusinessRuleException(ErrorCode.ContractEndDateMustBeAfterStartDate);
        }

        private static void EnsureContractHasNotExpired(DateTime? endDate)
        {
            if (!endDate.HasValue)
                throw new BusinessRuleException(ErrorCode.ContractEndDateRequired);

            if (endDate.Value <= DateTime.UtcNow)
                throw new BusinessRuleException(ErrorCode.ExpiredContractCannotContinueApprovalFlow);
        }

        private static void ValidatePercent(decimal? value, string fieldName)
        {
            if (value is < 0 or > 100)
                throw new BusinessRuleException($"{fieldName} must be between 0 and 100!");
        }

        private static void ValidateContractAmount(decimal amount)
        {
            if (amount <= 0)
                throw new BusinessRuleException(ErrorCode.ContractAmountMustBeGreaterThanZero);
        }

        private static void ValidateExpiryReminderDaysBefore(int daysBefore)
        {
            if (daysBefore is < 1 or > 365)
                throw new BusinessRuleException(ErrorCode.ContractExpiryReminderDaysInvalid);
        }

        private static DateTime CalculateExpiryReminderAt(DateTime endDate, int daysBefore)
            => endDate.AddDays(-daysBefore);

        private static int CalculateRemainingDays(DateTime nowUtc, DateTime? endDate)
        {
            if (!endDate.HasValue || endDate.Value <= nowUtc)
                return 0;

            return Math.Max(1, (int)Math.Ceiling((endDate.Value - nowUtc).TotalDays));
        }

        private static string FormatMoney(decimal amount)
            => $"{amount:0.##} AZN";

        private static List<AuditChangedField> BuildContractChangeDetails(
            DateTime previousStartDate,
            DateTime currentStartDate,
            DateTime? previousEndDate,
            DateTime? currentEndDate,
            decimal previousAmount,
            decimal currentAmount,
            decimal? previousCommissionPercent,
            decimal? currentCommissionPercent,
            int? previousStaffSettlementPeriod,
            int? currentStaffSettlementPeriod,
            int previousExpiryReminderDaysBefore,
            int currentExpiryReminderDaysBefore,
            DateTime? previousExpiryReminderAt,
            DateTime? currentExpiryReminderAt,
            int previousPaymentPolicyId,
            int currentPaymentPolicyId,
            int? previousFileId,
            int? currentFileId,
            int previousStatusId,
            int currentStatusId)
        {
            var changes = new List<AuditChangedField>();

            AddChange(changes, "Başlama tarixi", previousStartDate, currentStartDate);
            AddChange(changes, "Bitmə tarixi", previousEndDate, currentEndDate);
            AddChange(changes, "Müqavilə məbləği", previousAmount, currentAmount);
            AddChange(changes, "Komissiya faizi", previousCommissionPercent, currentCommissionPercent);
            AddChange(changes, "Hesablaşma dövrü", previousStaffSettlementPeriod, currentStaffSettlementPeriod);
            AddChange(changes, "Xatırlatma günü", previousExpiryReminderDaysBefore, currentExpiryReminderDaysBefore);
            AddChange(changes, "Xatırlatma vaxtı", previousExpiryReminderAt, currentExpiryReminderAt);
            AddChange(changes, "Ödəniş siyasəti", previousPaymentPolicyId, currentPaymentPolicyId);
            AddChange(changes, "Müqavilə faylı", previousFileId, currentFileId);
            AddChange(changes, "Status", previousStatusId, currentStatusId);

            return changes;
        }

        private static void AddChange<T>(List<AuditChangedField> changes, string field, T oldValue, T newValue)
        {
            if (EqualityComparer<T>.Default.Equals(oldValue, newValue))
                return;

            changes.Add(new AuditChangedField(
                field,
                FormatAuditValue(oldValue),
                FormatAuditValue(newValue)));
        }

        private static string? FormatAuditValue<T>(T value)
        {
            if (value is null)
                return null;

            return value switch
            {
                DateTime dateTime => dateTime.ToString("yyyy-MM-dd HH:mm:ss"),
                decimal decimalValue => decimalValue.ToString("0.##"),
                _ => value.ToString()
            };
        }

        private sealed record AuditChangedField(string Field, string? OldValue, string? NewValue);

    }
}
