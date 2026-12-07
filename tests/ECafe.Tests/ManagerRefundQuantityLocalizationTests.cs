using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Localization.Concrete;
using ECafe.Domain.Policies;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace ECafe.Tests;

public sealed class ManagerRefundQuantityLocalizationTests
{
    [Theory]
    [InlineData("az", 1, "Bu məhsuldan maksimum 1 ədəd geri qaytara bilərsiniz.")]
    [InlineData("az", 4, "Bu məhsuldan maksimum 4 ədəd geri qaytara bilərsiniz.")]
    [InlineData("en", 1, "You cannot refund more than 1 of this product.")]
    [InlineData("en", 4, "You cannot refund more than 4 of this product.")]
    [InlineData("ru", 1, "Нельзя вернуть более 1 шт. этого товара.")]
    [InlineData("ru", 4, "Нельзя вернуть более 4 шт. этого товара.")]
    public void ExceededQuantityMessageUsesTheCurrentLimitAndRequestedLanguage(string language, int count, string expected)
    {
        var localizer = CreateLocalizer(language);

        var message = localizer.Get("ui.managerRefund.quantityExceeded", "MISSING", new { count });

        Assert.Equal(expected, message);
        Assert.DoesNotContain("{count}", message);
    }

    [Theory]
    [InlineData("az", "Müsbət tam ədəd daxil edin.")]
    [InlineData("en", "Enter a positive whole number.")]
    [InlineData("ru", "Введите положительное целое число.")]
    public void InvalidQuantityMessageExplainsThePositiveWholeNumberRequirement(string language, string expected)
    {
        var message = CreateLocalizer(language).Get("ui.managerRefund.quantityInvalid", "MISSING");

        Assert.Equal(expected, message);
    }

    [Fact]
    public void LimitPlaceholderIsIdenticalInAllBundledLanguages()
    {
        var entry = new TranslationBootstrap().Snapshot.Entries["ui.managerRefund.quantityExceeded"];

        Assert.All(new[] { entry.Az, entry.En, entry.Ru }, message =>
            Assert.True(TranslationPolicy.Placeholders(message).SetEquals(["count"])));
    }

    /// <summary>Sorgunun secilmis dil lughetini lokal kontekste qoyur; global culture ve canli DB/cache deyismir.</summary>
    private static TextLocalizer CreateLocalizer(string language)
    {
        var bootstrap = new TranslationBootstrap();
        var context = new DefaultHttpContext();
        context.Items[TextLocalizer.ContextKey] = bootstrap.Snapshot.ForLanguage(language);
        return new(new HttpContextAccessor { HttpContext = context }, bootstrap);
    }
}
