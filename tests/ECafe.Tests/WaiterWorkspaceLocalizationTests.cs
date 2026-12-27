using System.Text.Json;
using ECafe.Application.Services.Localization;
using Xunit;

namespace ECafe.Tests;

public sealed class WaiterWorkspaceLocalizationTests(TranslationBootstrap bootstrap)
    : IClassFixture<TranslationBootstrap>
{
    [Theory]
    [InlineData("az", "Hazır sifarişlər", "Təqdim et", "Hesab")]
    [InlineData("en", "Ready orders", "Serve", "Bill")]
    [InlineData("ru", "Готовые заказы", "Подать", "Счёт")]
    public void WorkspaceActionsAndRetryFeedbackHavePublishedFallbacks(string language,
        string ready, string serve, string bill)
    {
        var messages = bootstrap.Snapshot.ForLanguage(language).Messages;
        Assert.Equal(ready, messages["ui.waiter.readyOrders"]);
        Assert.Equal(serve, messages["ui.waiter.serve"]);
        Assert.Equal(bill, messages["ui.waiter.bill"]);
        Assert.Contains("{{count}}", messages["ui.waiter.readyCount"]);
        Assert.Contains("{{count}}", messages["ui.waiter.unsentCount"]);
        Assert.Contains("{{id}}", messages["ui.waiter.serveUnknown"]);
        Assert.False(string.IsNullOrWhiteSpace(messages["ui.waiter.draftUnavailable"]));
    }

    [Theory]
    [InlineData("ui.workspace.sent", "Göndərilib", "Sent", "Отправлен")]
    [InlineData("ui.workspace.stages", "Sifariş mərhələləri", "Order stages", "Этапы заказа")]
    [InlineData("ui.workspace.products", "Məhsul", "Product", "Продукт")]
    [InlineData("ui.workspace.quantity", "Say", "Qty", "Кол-во")]
    [InlineData("ui.workspace.onPage", "Bu səhifədəki sifarişlər", "Orders on this page", "Заказы на этой странице")]
    [InlineData("ui.workspace.filter", "Sifariş vəziyyəti", "Order status", "Статус заказа")]
    [InlineData("ui.workspace.all", "Hamısı", "All", "Все")]
    [InlineData("ui.workspace.ready", "Hazır", "Ready", "Готовые")]
    [InlineData("ui.workspace.active", "Aktiv", "Active", "Активные")]
    [InlineData("ui.workspace.served", "Təqdim edilən", "Served", "Поданные")]
    [InlineData("ui.workspace.noMatches", "Bu səhifədə seçilmiş vəziyyətdə sifariş yoxdur.", "No orders with this status on this page.", "На этой странице нет заказов с выбранным статусом.")]
    [InlineData("ui.workspace.summary", "Masa xülasəsi", "Table summary", "Сводка стола")]
    [InlineData("ui.workspace.opened", "Başlanğıc", "Opened", "Открыт")]
    [InlineData("ui.workspace.total", "Hesabın cəmi", "Bill total", "Итого по счёту")]
    [InlineData("ui.workspace.remaining", "Hesabın qalığı", "Remaining balance", "Остаток к оплате")]
    [InlineData("ui.workspace.addOrder", "Əlavə sifariş", "Add order", "Добавить заказ")]
    [InlineData("ui.workspace.viewBill", "Hesaba bax", "View bill", "Посмотреть счёт")]
    public void WorkspaceUiTextsMatchPublishedFallbacksInAllLanguages(string key, string az, string en, string ru)
    {
        using var resource = ReadWorkspaceResource();
        var entry = resource.RootElement.GetProperty(key);

        Assert.Equal(az, entry.GetProperty("az").GetString());
        Assert.Equal(en, entry.GetProperty("en").GetString());
        Assert.Equal(ru, entry.GetProperty("ru").GetString());
        Assert.Equal(az, bootstrap.Snapshot.ForLanguage("az").Messages[key]);
        Assert.Equal(en, bootstrap.Snapshot.ForLanguage("en").Messages[key]);
        Assert.Equal(ru, bootstrap.Snapshot.ForLanguage("ru").Messages[key]);
    }

    [Fact]
    public void WorkspaceResourceHasOnlySeventeenDistinctThreeLanguageEntries()
    {
        using var resource = ReadWorkspaceResource();
        var entries = resource.RootElement.EnumerateObject().ToArray();

        Assert.Equal(17, entries.Length);
        Assert.Equal(entries.Length, entries.Select(entry => entry.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(entries, entry =>
        {
            Assert.StartsWith("ui.workspace.", entry.Name);
            Assert.Equal(new[] { "az", "en", "ru" }, entry.Value.EnumerateObject()
                .Select(language => language.Name).Order(StringComparer.Ordinal).ToArray());
        });
    }

    /// <summary>Build ilə embed edilmiş waiter mətnlərini oxuyur; test xarici fayla, frontend checkout-a və ya DB-yə bağlanmır.</summary>
    private static JsonDocument ReadWorkspaceResource()
    {
        var assembly = typeof(TranslationBootstrap).Assembly;
        var name = Assert.Single(assembly.GetManifestResourceNames(),
            name => name.EndsWith(".waiter-workspace-ui.server.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        return JsonDocument.Parse(stream);
    }
}
