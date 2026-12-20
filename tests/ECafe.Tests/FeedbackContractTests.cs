using System.Text.Json;
using ECafe.Application.Common.Exceptions;
using ECafe.Application.DTOs.Feedback;
using ECafe.Application.Services.Localization;
using ECafe.Domain.Entities;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;
using ECafe.Infrastructure.Context;
using ECafe.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ECafe.Tests;

public sealed class FeedbackContractTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\n\t")]
    [InlineData("Text\0suffix")]
    public void FeedbackRejectsMissingBlankOrNulText(string? text)
        => Assert.Throws<BadRequestException>(() => CustomerFeedbackPolicy.Text(text));

    [Theory]
    [InlineData("new", true)]
    [InlineData("active", true)]
    [InlineData("resolved", true)]
    [InlineData(null, true)]
    [InlineData("hidden", false)]
    [InlineData("closed", false)]
    [InlineData("New", false)]
    public void FeedbackLifecycleHasOnlyApprovedThreeStates(string? status, bool expected)
        => Assert.Equal(expected, CustomerFeedbackPolicy.ValidStatus(status));

    [Fact]
    public async Task FeedbackRemainsInAppEvenIfGenericPushAndEmailWritersAreCalledWithDeliveryEnabled()
    {
        await using var db = new ECafeDbContext(new DbContextOptionsBuilder<ECafeDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["MobileApp:PushDeliveryReady"] = "true", ["MobileApp:ExpoProjectId"] = Guid.NewGuid().ToString() }).Build();
        var notification = new Notification { TypeId = 40, ChannelId = 1, RestaurantId = 1001, UserId = 1003, Title = "Private", Message = "No private body" };
        new MobilePushOutboxWriter(db, config).Enqueue(notification);
        await new NotificationEmailOutboxWriter(db).EnqueueAsync(notification);
        Assert.Empty(db.ChangeTracker.Entries<OutboxEvent>());
    }

    [Fact]
    public void FeedbackCentralLocalizationHasAllThreeLanguagesForUiApiAndInAppMessages()
    {
        var snapshot = new TranslationBootstrap().Snapshot;
        var keys = snapshot.Entries.Keys.Where(key => key.StartsWith("ui.feedback.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(96, keys.Length);
        foreach (var key in keys.Concat(new[] { "api.error.FeedbackInvalid", "api.error.FeedbackNotFound", "api.error.FeedbackChanged",
            "api.error.FeedbackRequestConflict", "api.error.FeedbackRequestNotFound", "api.error.FeedbackResolved",
            "notification.feedback.title", "notification.feedback.updated" }))
        {
            Assert.False(string.IsNullOrWhiteSpace(snapshot.ForLanguage("az").Messages[key]));
            Assert.False(string.IsNullOrWhiteSpace(snapshot.ForLanguage("en").Messages[key]));
            Assert.False(string.IsNullOrWhiteSpace(snapshot.ForLanguage("ru").Messages[key]));
        }
        Assert.NotEqual(snapshot.ForLanguage("az").Messages["api.error.FeedbackInvalid"], snapshot.ForLanguage("en").Messages["api.error.FeedbackInvalid"]);
    }

    [Fact]
    public void FeedbackClientProjectionDoesNotContainActorIdentityOrRawStorageReferences()
    {
        var entry = new FeedbackEntryResponse(1, 1, "message", "manager", false, "Text", "/api/v1/feedback/1/entries/1/image", DateTimeOffset.UtcNow);
        var names = JsonSerializer.SerializeToElement(entry).EnumerateObject().Select(row => row.Name).ToArray();
        Assert.DoesNotContain("ActorUserId", names);
        Assert.DoesNotContain("ImageFileId", names);
        Assert.DoesNotContain("Email", names);
        Assert.DoesNotContain("Surname", names);
    }
}
