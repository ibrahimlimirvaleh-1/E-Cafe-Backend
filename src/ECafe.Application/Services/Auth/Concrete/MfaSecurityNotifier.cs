using ECafe.Application.Common.Audit;
using ECafe.Application.Common.Outbox;
using ECafe.Application.Repository;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Localization.Concrete;
using ECafe.Domain.Policies;

namespace ECafe.Application.Services.Auth.Concrete;

/// <summary>MFA deyisikliyinin audit ve lokallasdirilmis email outbox qeydlerini hazirlayir; commit ve sessiya idaresi cagirana mexsusdur.</summary>
public sealed class MfaSecurityNotifier(IBaseRepository<Domain.Entities.AuditLog> audit,
    IEmailOutboxService emails, TranslationBootstrap translations) : IMfaSecurityNotifier
{
    /// <summary>Sirrsiz audit ve istifadecinin dilinde email yazir; SaveChanges ve commit cagirana saxlanir.</summary>
    public async Task RecordChangeAsync(Domain.Entities.User user, string action, DateTime now)
    {
        await audit.Add(new Domain.Entities.AuditLog
        {
            UserId = user.Id, EntityName = AuditEntityTypes.User, EntityId = user.Id,
            Action = action, OccurredAt = now, CreatedAt = now
        });
        var messages = translations.Snapshot.ForLanguage(TranslationPolicy.NormalizeLanguage(user.PreferredLanguage)).Messages;
        await emails.EnqueueEmailAsync(user.Email, $"{user.Name} {user.Surname}",
            TextLocalizer.Render(messages, "email.mfa.changedSubject", "email.mfa.changedSubject", null),
            TextLocalizer.Render(messages, "email.mfa.changedBody", "email.mfa.changedBody", null),
            OutboxAggregateTypes.User, user.Id, AuditEntityTypes.User, user.Id);
    }
}
