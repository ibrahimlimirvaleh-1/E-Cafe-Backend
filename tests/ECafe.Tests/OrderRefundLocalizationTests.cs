using ECafe.Domain.Exceptions;
using Xunit;

namespace ECafe.Tests;

public sealed class OrderRefundLocalizationTests(OrderRefundLocalizationFixture fixture)
    : IClassFixture<OrderRefundLocalizationFixture>
{
    private const string UiMessagePrefix = "ui.managerRefund.";
    private const int ExpectedErrorCount = 7;
    private const int ExpectedUiMessageCount = 88;

    [Fact]
    public void ErrorsAreDistinctAndBundledInAzEnRu()
    {
        var codes = Enum.GetValues<ErrorCode>()
            .Where(code => code.ToString().StartsWith("OrderRefund", StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(ExpectedErrorCount, codes.Length);
        foreach (var code in codes)
        {
            var text = fixture.Snapshot.Entries["api.error." + code];
            Assert.False(string.IsNullOrWhiteSpace(text.Az));
            Assert.False(string.IsNullOrWhiteSpace(text.En));
            Assert.False(string.IsNullOrWhiteSpace(text.Ru));
            Assert.NotEqual(text.Az, text.En);
        }
    }

    [Fact]
    public void UiMessagesAreCompleteInAzEnRu()
    {
        var messages = fixture.Snapshot.Entries
            .Where(pair => pair.Key.StartsWith(UiMessagePrefix, StringComparison.Ordinal))
            .Select(pair => pair.Value)
            .ToArray();

        Assert.Equal(ExpectedUiMessageCount, messages.Length);
        Assert.All(messages, text =>
        {
            Assert.False(string.IsNullOrWhiteSpace(text.Az));
            Assert.False(string.IsNullOrWhiteSpace(text.En));
            Assert.False(string.IsNullOrWhiteSpace(text.Ru));
        });
    }

    [Fact]
    public void LocalizersKeepTheirOwnLanguageContext()
    {
        var az = fixture.CreateLocalizer("az");
        var en = fixture.CreateLocalizer("en");
        var ru = fixture.CreateLocalizer("ru");
        const string key = UiMessagePrefix + "quantityInvalid";

        Assert.Equal("Müsbət tam ədəd daxil edin.", az.Get(key, "MISSING"));
        Assert.Equal("Enter a positive whole number.", en.Get(key, "MISSING"));
        Assert.Equal("Введите положительное целое число.", ru.Get(key, "MISSING"));
    }
}
