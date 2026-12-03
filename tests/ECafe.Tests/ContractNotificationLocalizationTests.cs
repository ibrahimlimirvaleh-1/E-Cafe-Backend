using System.Text.Json;
using ECafe.Application.Common.Audit;
using ECafe.Application.DTOs.Notification;
using ECafe.Application.Repositories.User;
using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Localization.Abstract;
using ECafe.Application.Services.Localization.Concrete;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Repositories.User;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class ContractNotificationLocalizationTests
{
    private static readonly TranslationBootstrap Bootstrap = new();
    private const string Number = "EC-2026-00001-00004";
    private const string Acceptance = "Müqaviləni oxudum. {contractNumber}\nÖz qeydim: <b>olduğu kimi saxla</b>.";

    /// <summary>Alti heqiqi producer sablonunu her uc dilde yoxlamaq ucun sintetik numuneler verir.</summary>
    public static IEnumerable<object[]> Cases()
    {
        foreach (var language in new[] { "az", "en", "ru" })
        foreach (var (type, key, title, message, english, russian) in new[]
        {
            (NotificationType.ContractPendingApproval, "contractPendingApproval", "Müqavilə təsdiqinizi gözləyir",
                $"{Number} nömrəli müqavilə təsdiq üçün sizə göndərildi.", "Contract awaiting your approval", "Договор ожидает вашего подтверждения"),
            (NotificationType.ContractOwnerApproved, "contractOwnerApproved", "Müqavilə sahibkar tərəfindən təsdiqləndi",
                $"{Number} nömrəli müqavilə Test Owner tərəfindən təsdiqləndi. Təsdiq mətni: {Acceptance}", "Contract approved by the owner", "Договор подтверждён владельцем"),
            (NotificationType.ContractActivated, "contractActivated", "Müqavilə aktivləşdirildi",
                $"{Number} nömrəli müqaviləniz aktivləşdirildi.", "Contract activated", "Договор активирован"),
            (NotificationType.ContractTerminated, "contractTerminated", "Müqavilə ləğv edildi",
                $"{Number} nömrəli müqaviləniz ləğv edildi.", "Contract terminated", "Договор расторгнут"),
            (NotificationType.ContractExpired, "contractExpired", "Müqavilənin müddəti bitdi",
                $"{Number} nömrəli müqavilənizin müddəti bitdi.", "Contract expired", "Срок договора истёк"),
            (NotificationType.ContractExpiryReminder, "contractExpiryReminder", "Müqavilənin müddəti bitmək üzrədir",
                $"{Number} nömrəli müqavilənin bitməsinə 7 gün qalıb. Bitmə vaxtı: 2026-12-10 15:30. Məbləğ: 100.00 AZN.", "Contract expiring soon", "Срок договора скоро истекает")
        }) yield return [language, type, "notification." + key, title, message, language == "az" ? title : language == "en" ? english : russian];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task NewContractsUseRecipientLanguageBeforeOutboxAndKeepArguments(string language, NotificationType type,
        string prefix, string title, string message, string expectedTitle)
    {
        await using var db = new ECafeDbContext(new DbContextOptionsBuilder<ECafeDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new User { Id = 42, Name = "Test", Surname = "Recipient", Email = "recipient@example.test",
            Phone = "+994500000000", Password = "synthetic-unused-hash", IsActive = true,
            RoleId = (int)RoleCode.SuperAdmin, PreferredLanguage = language });
        await db.SaveChangesAsync();
        var translations = new Mock<ITranslationService>();
        translations.Setup(x => x.GetPublishedAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Bootstrap.Snapshot);
        var service = new NotificationTextService(translations.Object, Reader(language == "ru" ? "en" : "ru"), new UserRepository(db));
        var notification = Legacy(type, title, message);
        await service.PrepareAsync(notification, default);
        Assert.Equal(expectedTitle, notification.Title);
        Assert.Equal(prefix + ".title", notification.TitleKey);
        Assert.Equal(prefix + ".message", notification.MessageKey);
        Assert.Equal(language, notification.Language);
        Assert.Equal(Bootstrap.Snapshot.Version, notification.TranslationVersion);
        Assert.Contains(Number, notification.Message);
        if (language != "az") Assert.DoesNotContain("nömrəli müqavilə", notification.Message);
        if (type == NotificationType.ContractOwnerApproved)
        {
            Assert.Contains("Test Owner", notification.Message);
            Assert.Contains(Acceptance, notification.Message);
            var arguments = JsonSerializer.Deserialize<NotificationTextService.Arguments>(notification.TranslationArgumentsJson!);
            Assert.Equal(Acceptance, ((JsonElement)arguments!.Message!["acceptanceText"]!).GetString());
        }
        if (type == NotificationType.ContractExpiryReminder)
        {
            Assert.Contains("2026-12-10 15:30", notification.Message);
            Assert.Contains("100.00 AZN", notification.Message);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void FullyUnkeyedContractHistoryUsesReaderLanguageWithoutChangingStoredData(string language, NotificationType type,
        string prefix, string title, string message, string expectedTitle)
    {
        var notification = Legacy(type, title, message);
        var before = JsonSerializer.Serialize(notification);
        var users = new Mock<IUserRepository>();
        var translations = new Mock<ITranslationService>();
        var service = new NotificationTextService(translations.Object, Reader(language), users.Object);
        var response = Copy(notification);
        service.LocalizeForReader(notification, response);
        Assert.Equal(expectedTitle, response.Title);
        Assert.Contains(Number, response.Message);
        if (type == NotificationType.ContractOwnerApproved) Assert.Contains(Acceptance, response.Message);
        if (language != "az") Assert.DoesNotContain("nömrəli müqavilə", response.Message);
        Assert.Equal(prefix + ".message", Reader(language).ResolveNotificationSource(message)!.Key);
        Assert.Equal(before, JsonSerializer.Serialize(notification));
        users.VerifyNoOtherCalls();
        translations.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("type")]
    [InlineData("channel")]
    [InlineData("entity")]
    [InlineData("entity-id")]
    [InlineData("restaurant")]
    [InlineData("number")]
    [InlineData("title")]
    [InlineData("message")]
    [InlineData("missing-payload")]
    [InlineData("broken-json")]
    [InlineData("json-array")]
    [InlineData("id-string")]
    [InlineData("id-overflow")]
    [InlineData("payload-limit")]
    public void LegacyFallbackRequiresMatchingSystemTypeAndContractMetadata(string change)
    {
        var notification = Legacy(NotificationType.ContractActivated, "Müqavilə aktivləşdirildi", $"{Number} nömrəli müqaviləniz aktivləşdirildi.");
        if (change == "type") notification.TypeId = (int)NotificationType.OrderCreated;
        if (change == "channel") notification.ChannelId = -1;
        if (change == "entity") notification.RelatedEntityType = AuditEntityTypes.User;
        if (change == "entity-id") notification.RelatedEntityId = 999;
        if (change == "restaurant") notification.RestaurantId = 999;
        if (change == "number") notification.PayloadJson = Payload("another-contract");
        if (change == "title") notification.Title = "Custom title";
        if (change == "message") notification.Message = "A note entered by the owner";
        if (change == "missing-payload") notification.PayloadJson = null;
        if (change == "broken-json") notification.PayloadJson = "{";
        if (change == "json-array") notification.PayloadJson = "[]";
        if (change == "id-string") notification.PayloadJson = "{\"contractId\":\"7\",\"restaurantId\":19,\"contractNumber\":\"" + Number + "\"}";
        if (change == "id-overflow") notification.PayloadJson = "{\"contractId\":99999999999999999999999999999999}";
        if (change == "payload-limit") notification.PayloadJson = new string(' ', 4097);
        var before = JsonSerializer.Serialize(notification);
        var response = Copy(notification);
        new NotificationTextService(Mock.Of<ITranslationService>(), Reader("en"), Mock.Of<IUserRepository>())
            .LocalizeForReader(notification, response);
        Assert.Equal(notification.Title, response.Title);
        Assert.Equal(notification.Message, response.Message);
        Assert.Equal(before, JsonSerializer.Serialize(notification));
    }

    [Fact]
    public void PublishedTitleOverridesApplyToLegacyContractsWithoutChangingBuildAliases()
    {
        var http = new DefaultHttpContext();
        var dictionary = Bootstrap.Snapshot.ForLanguage("en");
        var messages = dictionary.Messages.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        messages["notification.contractActivated.title"] = "Custom published contract title";
        http.Items[TextLocalizer.ContextKey] = dictionary with { Messages = messages };
        var localizer = new TextLocalizer(new HttpContextAccessor { HttpContext = http }, Bootstrap);
        var notification = Legacy(NotificationType.ContractActivated, "Müqavilə aktivləşdirildi", $"{Number} nömrəli müqaviləniz aktivləşdirildi.");
        var response = Copy(notification);
        new NotificationTextService(Mock.Of<ITranslationService>(), localizer, Mock.Of<IUserRepository>()).LocalizeForReader(notification, response);
        Assert.Equal("Custom published contract title", response.Title);
        Assert.Equal("notification.contractActivated.title", localizer.ResolveNotificationSource(notification.Title)!.Key);
    }

    [Fact]
    public void ContractTranslationsKeepPlaceholdersAndLongAcceptanceTextIsOnlyTruncatedForDisplay()
    {
        foreach (var entry in Bootstrap.Snapshot.Entries.Where(x => x.Key.StartsWith("notification.contract", StringComparison.Ordinal)))
            TranslationPolicy.ValidateText(entry.Value);
        var raw = $"{Number} nömrəli müqavilə Test Owner tərəfindən təsdiqləndi. Təsdiq mətni: " + new string('A', 1000);
        var notification = Legacy(NotificationType.ContractOwnerApproved, "Müqavilə sahibkar tərəfindən təsdiqləndi", raw[..1000]);
        var response = Copy(notification);
        new NotificationTextService(Mock.Of<ITranslationService>(), Reader("en"), Mock.Of<IUserRepository>()).LocalizeForReader(notification, response);
        Assert.Equal("Contract approved by the owner", response.Title);
        Assert.InRange(response.Message.Length, 1, 1000);
        Assert.Equal(raw[..1000], notification.Message);
    }

    /// <summary>Sintetik muqavilenin kanonik payload-u ile heqiqi producer formasinda kohne bildiris qurur.</summary>
    private static Notification Legacy(NotificationType type, string title, string message) => new()
    {
        UserId = 42, RestaurantId = 19, TypeId = (int)type, ChannelId = (int)NotificationChannel.InApp,
        RelatedEntityType = AuditEntityTypes.Contract, RelatedEntityId = 7, PayloadJson = Payload(Number),
        Title = title, Message = message, Language = "az", IsRead = true,
        ReadAt = new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc)
    };

    /// <summary>Payload-u string birlesdirmesi yox, JSON serializer ile hazirlayir.</summary>
    private static string Payload(string number) => JsonSerializer.Serialize(new { restaurantId = 19, contractId = 7, contractNumber = number });

    /// <summary>Oxuyanin dilini eyni build kataloqunun HTTP lugatinde secir; server ve istifadeci melumatini deyismir.</summary>
    private static TextLocalizer Reader(string language)
    {
        var http = new DefaultHttpContext();
        http.Items[TextLocalizer.ContextKey] = Bootstrap.Snapshot.ForLanguage(language);
        var accessor = new Mock<IHttpContextAccessor>();
        accessor.SetupGet(x => x.HttpContext).Returns(http);
        return new(accessor.Object, Bootstrap);
    }

    /// <summary>Oxuma qatinin mapping-i kimi movcud metni DTO-ya kocurur.</summary>
    private static NotificationResponse Copy(Notification notification) => new() { Title = notification.Title, Message = notification.Message };
}
