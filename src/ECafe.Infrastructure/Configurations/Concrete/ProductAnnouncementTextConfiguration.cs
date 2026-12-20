using ECafe.Domain.Entities;
using ECafe.Domain.Policies;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ECafe.Infrastructure.Configurations.Concrete;

public sealed class ProductAnnouncementTextConfiguration : IEntityTypeConfiguration<ProductAnnouncementText>
{
    public void Configure(EntityTypeBuilder<ProductAnnouncementText> builder)
    {
        builder.ToTable("product_announcement_texts", "platform");
        builder.HasKey(value => new { value.AnnouncementId, value.Language });
        builder.Property(value => value.Language).HasMaxLength(2);
        builder.Property(value => value.Title).HasMaxLength(ProductAnnouncementPolicy.MaximumTitleLength).IsRequired();
        builder.Property(value => value.Body).HasMaxLength(ProductAnnouncementPolicy.MaximumBodyLength).IsRequired();
        builder.Property(value => value.ButtonLabel).HasMaxLength(ProductAnnouncementPolicy.MaximumTitleLength);
        builder.HasData(
            new ProductAnnouncementText { AnnouncementId = 1, Language = "az", Title = "Hesabınızı özünüz silə bilərsiniz",
                Body = "Profilinizin Təhlükəsizlik bölməsindən hesabınızı bağlaya bilərsiniz. Aktiv rezervasiya, açıq masa və ya ödənilməmiş hesab varsa, əvvəl onları tamamlamalısınız. Profil məlumatları anonimləşdirilir, sifariş və maliyyə tarixçəsi saxlanılır." },
            new ProductAnnouncementText { AnnouncementId = 1, Language = "en", Title = "You can now delete your own account",
                Body = "You can close your account in Profile > Security. Complete active reservations, open table sessions and outstanding payments first. Profile details are anonymized; order and financial history is retained." },
            new ProductAnnouncementText { AnnouncementId = 1, Language = "ru", Title = "Теперь вы можете удалить свой аккаунт",
                Body = "Закрыть аккаунт можно в разделе Профиль > Безопасность. Сначала завершите активные бронирования, сеансы за столом и неоплаченные счета. Данные профиля обезличиваются, история заказов и финансовых операций сохраняется." });
    }
}
