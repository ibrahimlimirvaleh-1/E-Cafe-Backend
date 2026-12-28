using System.Linq.Expressions;
using ECafe.Domain.Entities;
using ECafe.Domain.Entities.Base;
using ECafe.Infrastructure.Seeders;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace ECafe.Infrastructure.Context;

public partial class ECafeDbContext : DbContext
{
    public ECafeDbContext(DbContextOptions<ECafeDbContext> options) : base(options)
    {
        TransactionLocks = new(this);
    }

    internal PostgresTransactionLocks TransactionLocks { get; }

    public virtual DbSet<Category> Categories { get; set; } = null!;
    public DbSet<TranslationCatalog> TranslationCatalogs { get; set; } = null!;
    public DbSet<TranslationRelease> TranslationReleases { get; set; } = null!;
    public DbSet<Keyword> Keywords { get; set; } = null!;
    public DbSet<KeywordTranslation> KeywordTranslations { get; set; } = null!;
    public DbSet<TranslationReleaseEntry> TranslationReleaseEntries { get; set; } = null!;
    public DbSet<Item> Items { get; set; } = null!;
    public DbSet<Language> Languages { get; set; } = null!;
    public DbSet<CategoryTranslation> CategoryTranslations { get; set; } = null!;
    public DbSet<ItemTranslation> ItemTranslations { get; set; } = null!;
    public DbSet<TableTranslation> TableTranslations { get; set; } = null!;
    public DbSet<InventoryItemTranslation> InventoryItemTranslations { get; set; } = null!;
    public DbSet<UnitTranslation> UnitTranslations { get; set; } = null!;
    public virtual DbSet<Domain.Entities.File> Files { get; set; } = null!;
    public virtual DbSet<FileType> FileTypes { get; set; } = null!;
    public virtual DbSet<Order> Orders { get; set; } = null!;
    public DbSet<OrderCancellationRequest> OrderCancellationRequests { get; set; } = null!;
    public virtual DbSet<OrderItem> OrderItems { get; set; } = null!;
    public virtual DbSet<Payment> Payments { get; set; } = null!;
    public DbSet<OrderRefund> OrderRefunds { get; set; } = null!;
    public DbSet<OrderRefundLine> OrderRefundLines { get; set; } = null!;
    public virtual DbSet<Permission> Permissions { get; set; } = null!;
    public virtual DbSet<Reservation> Reservations { get; set; } = null!;
    public DbSet<ReservationSelectionRevision> ReservationSelectionRevisions { get; set; } = null!;
    public DbSet<ReservationSelectionLine> ReservationSelectionLines { get; set; } = null!;
    public DbSet<ReservationProductOffer> ReservationProductOffers { get; set; } = null!;
    public DbSet<ReservationProductOfferLine> ReservationProductOfferLines { get; set; } = null!;
    public DbSet<ReservationProductConsent> ReservationProductConsents { get; set; } = null!;
    public DbSet<ReservationOrderConversion> ReservationOrderConversions { get; set; } = null!;
    public DbSet<ReservationArrivalAdjustment> ReservationArrivalAdjustments { get; set; } = null!;
    public virtual DbSet<ReservationPaymentProof> ReservationPaymentProofs { get; set; } = null!;
    public virtual DbSet<ReservationRefund> ReservationRefunds { get; set; } = null!;
    public virtual DbSet<ReservationRefundPayoutDetail> ReservationRefundPayoutDetails { get; set; } = null!;
    public virtual DbSet<ReservationRefundStatusHistory> ReservationRefundStatusHistories { get; set; } = null!;
    public virtual DbSet<ReservationRefundTransfer> ReservationRefundTransfers { get; set; } = null!;
    public virtual DbSet<Restaurant> Restaurants { get; set; } = null!;
    public DbSet<MobileAppPublication> MobileAppPublications { get; set; } = null!;
    public DbSet<MobilePushInstallation> MobilePushInstallations { get; set; } = null!;
    public DbSet<MobilePushDelivery> MobilePushDeliveries { get; set; } = null!;
    public virtual DbSet<RestaurantGroup> RestaurantGroups { get; set; } = null!;
    public virtual DbSet<ReservationPaymentInstruction> ReservationPaymentInstructions { get; set; } = null!;
    public virtual DbSet<ReservationStatusHistory> ReservationStatusHistory { get; set; } = null!;
    public virtual DbSet<RestaurantWorkingHour> RestaurantWorkingHours { get; set; } = null!;
    public DbSet<RestaurantScheduleChange> RestaurantScheduleChanges { get; set; } = null!;
    public DbSet<RestaurantScheduleConsent> RestaurantScheduleConsents { get; set; } = null!;
    public virtual DbSet<RestaurantDepositRule> RestaurantDepositRules { get; set; } = null!;
    public virtual DbSet<Role> Roles { get; set; } = null!;
    public virtual DbSet<Status> Statuses { get; set; } = null!;
    public virtual DbSet<StatusType> StatusTypes { get; set; } = null!;
    public virtual DbSet<Table> Tables { get; set; } = null!;
    public virtual DbSet<TableSession> TableSessions { get; set; } = null!;
    public virtual DbSet<User> Users { get; set; } = null!;
    public DbSet<UserMfa> UserMfa { get; set; } = null!;
    public virtual DbSet<UserPasswordSetupToken> UserPasswordSetupTokens { get; set; } = null!;
    public virtual DbSet<PasswordResetToken> PasswordResetTokens { get; set; } = null!;
    public DbSet<EmailChangeRequest> EmailChangeRequests { get; set; } = null!;
    public DbSet<ProductAnnouncement> ProductAnnouncements { get; set; } = null!;
    public DbSet<SiteHolidaySetting> SiteHolidaySettings { get; set; } = null!;
    public DbSet<RestaurantCampaign> RestaurantCampaigns { get; set; } = null!;
    public DbSet<CampaignPublication> CampaignPublications { get; set; } = null!;
    public DbSet<CampaignBroadcastRecipient> CampaignBroadcastRecipients { get; set; } = null!;
    public DbSet<CampaignEmailPreference> CampaignEmailPreferences { get; set; } = null!;
    public DbSet<RestaurantDiscovery> RestaurantDiscoveries { get; set; } = null!;
    public DbSet<AudienceEmailDelivery> AudienceEmailDeliveries { get; set; } = null!;
    public DbSet<RestaurantCampaignTranslation> RestaurantCampaignTranslations { get; set; } = null!;
    public DbSet<ProductAnnouncementReceipt> ProductAnnouncementReceipts { get; set; } = null!;
    public virtual DbSet<UserRefreshToken> UserRefreshTokens { get; set; } = null!;
    public virtual DbSet<LoginAttempt> LoginAttempts { get; set; } = null!;
    public virtual DbSet<UserRestaurant> UserRestaurants { get; set; } = null!;
    public virtual DbSet<RolePermission> RolePermissions { get; set; } = null!;
    public DbSet<Wallet> Wallets { get; set; } = null!;

    public DbSet<WalletTransaction> WalletTransactions { get; set; } = null!;

    public DbSet<AuditLog> AuditLogs { get; set; } = null!;

    public DbSet<OutboxEvent> OutboxEvents { get; set; } = null!;

    public DbSet<Notification> Notifications { get; set; } = null!;

    public DbSet<Review> Reviews { get; set; } = null!;
    public DbSet<ReviewVisitState> ReviewVisits { get; set; } = null!;
    public DbSet<ReviewReaction> ReviewReactions { get; set; } = null!;
    public DbSet<ReviewReply> ReviewReplies { get; set; } = null!;
    public DbSet<ReviewReport> ReviewReports { get; set; } = null!;
    public DbSet<ReviewOperation> ReviewOperations { get; set; } = null!;

    public DbSet<RestaurantContract> RestaurantContracts { get; set; } = null!;

    public DbSet<WorkflowActionRule> WorkflowActionRules { get; set; } = null!;

    public DbSet<InventoryItem> InventoryItems { get; set; } = null!;
    public DbSet<OrderStockReservation> OrderStockReservations { get; set; } = null!;

    public DbSet<Unit> Units { get; set; } = null!;

    public DbSet<InventoryMovementType> InventoryMovementTypes { get; set; } = null!;

    public DbSet<Recipe> Recipes { get; set; } = null!;

    public DbSet<InventoryMovement> InventoryMovements { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Automatically discovers all IEntityTypeConfiguration<T> configurations.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ECafeDbContext).Assembly);
        ConfigureVisitFeedback(modelBuilder);

        LanguageSeeder.Seed(modelBuilder);
        TranslationCatalogSeeder.Seed(modelBuilder);
        UnitSeeder.Seed(modelBuilder);
        InventoryMovementTypeSeeder.Seed(modelBuilder);
        FileTypeSeeder.Seed(modelBuilder);
        StatusTypeSeeder.Seed(modelBuilder);
        StatusSeeder.Seed(modelBuilder);
        PermissionSeeder.Seed(modelBuilder);
        RoleSeeder.Seed(modelBuilder);
        RolePermissionSeeder.Seed(modelBuilder);
        WorkflowActionRuleSeeder.Seed(modelBuilder);

        ApplySoftDeleteQueryFilters(modelBuilder);

        // Call scaffold partial mappings from here when present.
        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);

    public override int SaveChanges()
    {
        ApplyAuditInformation();
        return SaveWithCampaignFileProtection(() => base.SaveChanges(true));
    }

    /// <summary>Bool overload-un əvvəlki audit davranışını dəyişmədən B tarixçəsini və C-nin ömürlük conversion əlaqəsini qoruyur.</summary>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureManualSettlementHistory();
        EnsureClosedSaleCorrectionHistory();
        EnsureTablePanoramaHistory();
        EnsureFeedbackHistory();
        EnsureRestaurantReviewHistory();
        EnsureImmutableProductOfferHistory();
        EnsureImmutableOrderConversionHistory();
        return SaveWithCampaignFileProtection(() => base.SaveChanges(acceptAllChangesOnSuccess));
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        ApplyAuditInformation();
        return SaveWithCampaignFileProtectionAsync(() => base.SaveChangesAsync(true, cancellationToken), cancellationToken);
    }

    /// <summary>Async bool overload-u B tarixçəsini və C conversion əlaqəsini qoruyur; mövcud audit semantikası və cancellation saxlanılır.</summary>
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnsureManualSettlementHistory();
        EnsureClosedSaleCorrectionHistory();
        EnsureTablePanoramaHistory();
        EnsureFeedbackHistory();
        EnsureRestaurantReviewHistory();
        EnsureImmutableProductOfferHistory();
        EnsureImmutableOrderConversionHistory();
        return SaveWithCampaignFileProtectionAsync(() => base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken), cancellationToken);
    }

    /// <summary>Yazıdan əvvəl dəyişməz tarixçəni qoruyur, soft-delete və audit tarixlərini eyni saxlamaya tətbiq edir.</summary>
    private void ApplyAuditInformation()
    {
        EnsureManualSettlementHistory();
        EnsureClosedSaleCorrectionHistory();
        EnsureTablePanoramaHistory();
        EnsureFeedbackHistory();
        EnsureRestaurantReviewHistory();
        EnsureImmutableTranslationHistory();
        EnsureImmutableProductOfferHistory();
        EnsureImmutableOrderConversionHistory();
        var now = DateTime.UtcNow;

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is ReservationSelectionRevision or ReservationSelectionLine &&
                entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Reservation selection history is immutable.");
            if (entry.Entity is AuditLog && entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Audit logs are immutable and cannot be updated or deleted.");
            if (entry.Entity is TranslationRelease && entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Published translation releases are immutable.");
            if (entry.State == EntityState.Deleted && entry.Entity is ISoftDelete softDeleteEntity)
            {
                entry.State = EntityState.Modified;
                softDeleteEntity.IsDeleted = true;

                if (entry.Entity is IAuditable auditableDeleted)
                {
                    entry.Property(nameof(IAuditable.CreatedAt)).IsModified = false;
                    auditableDeleted.UpdatedAt = now;
                }
            }

            if (entry.Entity is IAuditable auditable)
            {
                switch (entry.State)
                {
                    case EntityState.Added:
                        auditable.CreatedAt = now;
                        auditable.UpdatedAt = null;
                        break;

                    case EntityState.Modified:
                        entry.Property(nameof(IAuditable.CreatedAt)).IsModified = false;
                        auditable.UpdatedAt = now;
                        break;
                }
            }
        }
    }

    /// <summary>Yayımlanmış lüğət sətirlərini dəyişmək, silmək və ya köhnə yayıma sonradan sətir əlavə etməyi bloklayır.</summary>
    private void EnsureImmutableTranslationHistory()
    {
        var addedReleases = ChangeTracker.Entries<TranslationRelease>()
            .Where(entry => entry.State == EntityState.Added).Select(entry => entry.Entity).ToList();
        foreach (var entry in ChangeTracker.Entries<TranslationReleaseEntry>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted ||
                entry.State == EntityState.Added && !addedReleases.Any(release =>
                    ReferenceEquals(release, entry.Entity.TranslationRelease) || release.Id == entry.Entity.TranslationReleaseId))
                throw new InvalidOperationException("Published translation entries are immutable.");
        }
    }

    private static void ApplySoftDeleteQueryFilters(ModelBuilder modelBuilder)
    {
        foreach (IMutableEntityType entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (!typeof(ISoftDelete).IsAssignableFrom(entityType.ClrType))
                continue;

            // e => !e.IsDeleted
            var parameter = Expression.Parameter(entityType.ClrType, "e");
            var isDeleted = Expression.Property(parameter, nameof(ISoftDelete.IsDeleted));
            var filter = Expression.Lambda(Expression.Equal(isDeleted, Expression.Constant(false)), parameter);

            modelBuilder.Entity(entityType.ClrType).HasQueryFilter(filter);
        }
    }
}
