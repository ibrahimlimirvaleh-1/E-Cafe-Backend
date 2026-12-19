using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Localization.Concrete;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace ECafe.Tests;

public sealed class AnnouncementAudienceLocalizationTests
{
    [Theory]
    [InlineData("ui.announcements.restaurant", "Restoran konteksti", "Restaurant context", "Контекст ресторана")]
    [InlineData("ui.announcements.allRestaurants", "Bütün restoranlar / ümumi", "All restaurants / site-wide", "Все рестораны / весь сайт")]
    [InlineData("ui.announcements.restaurantSearch", "Restoran axtar", "Search restaurants", "Поиск ресторанов")]
    [InlineData("ui.announcements.moreRestaurants", "Daha çox restoran", "More restaurants", "Больше ресторанов")]
    [InlineData("ui.announcements.restaurantsFailed", "Restoran siyahısı yüklənmədi.", "The restaurant list could not be loaded.", "Не удалось загрузить список ресторанов.")]
    [InlineData("ui.announcements.restaurantReference", "Restoran #{{id}}", "Restaurant #{{id}}", "Ресторан №{{id}}")]
    [InlineData("ui.announcements.restaurantUnavailable", "Restoran #{{id}} hazırda əlçatan deyil. Seçim dəyişdirilməyib.", "Restaurant #{{id}} is currently unavailable. Your selection has not changed.", "Ресторан №{{id}} сейчас недоступен. Ваш выбор не изменён.")]
    [InlineData("ui.announcements.allCustomers", "Müştəri rolu: restoranla bağlılığından asılı olmayaraq bütün giriş etmiş müştərilər.", "Customer role: all signed-in customers, regardless of their connection to the restaurant.", "Роль клиента: все вошедшие в систему клиенты независимо от связи с рестораном.")]
    [InlineData("ui.announcements.staffScope", "Əməkdaş rolları: yalnız seçilmiş restoranda aktiv təyinatı olan profillər.", "Staff roles: only profiles with an active assignment at the selected restaurant.", "Роли сотрудников: только профили с действующим назначением в выбранном ресторане.")]
    [InlineData("ui.announcements.internalPath", "Saytdaxili keçid", "Internal link", "Внутренняя ссылка")]
    [InlineData("ui.announcements.invalidPath", "Təhlükəsiz saytdaxili ünvan daxil edin. Ünvan tək / ilə başlamalıdır.", "Enter a safe internal address starting with a single /.", "Введите безопасный внутренний адрес, начинающийся с одного /.")]
    [InlineData("ui.announcements.linkPermissions", "Keçid mövcud giriş hüquqlarını dəyişmir.", "The link does not change existing access permissions.", "Ссылка не меняет существующие права доступа.")]
    [InlineData("ui.announcements.recoveryUnavailable", "Əməliyyatın bərpa məlumatını yoxlamaq mümkün olmadı. Yeni sorğu göndərilmədi.", "The operation recovery data could not be verified. No new request was sent.", "Не удалось проверить данные восстановления операции. Новый запрос не отправлен.")]
    [InlineData("ui.announcements.unknownWrite", "Nəticə hələ təsdiqlənməyib; elan saxlanmış ola bilər. Qaralama qorunub. Yenidən göndərmədən saxlanmış elanları yoxlayın.", "The result is not confirmed; the announcement may have been saved. Your draft is preserved. Check saved announcements before sending again.", "Результат пока не подтверждён; объявление могло сохраниться. Черновик сохранён локально. Проверьте сохранённые объявления перед повторной отправкой.")]
    [InlineData("ui.announcements.checkRecords", "Saxlanmış elanları yoxla", "Check saved announcements", "Проверить сохранённые объявления")]
    [InlineData("ui.announcements.resumeDraft", "Qorunmuş qaralamaya qayıt", "Return to preserved draft", "Вернуться к сохранённому черновику")]
    [InlineData("ui.announcements.useExisting", "Seçilmiş elanda davam et", "Continue with selected announcement", "Продолжить с выбранным объявлением")]
    [InlineData("ui.announcements.reconcileExplanation", "Bu, əvvəlki sorğunun nəticəsini təsdiqləmir. Qorunmuş qaralama bağlanacaq və seçdiyiniz saxlanmış elan açılacaq. Yeni sorğu göndərilməyəcək.", "This does not confirm the previous request's outcome. The preserved draft will close and the saved announcement you selected will open. No new request will be sent.", "Это не подтверждает результат предыдущего запроса. Сохранённый черновик закроется, и откроется выбранное вами объявление с сервера. Новый запрос отправлен не будет.")]
    public void NewAudienceCopyMatchesHandoffAndRuntimeDictionary(string key, string az, string en, string ru)
    {
        var bootstrap = new TranslationBootstrap();
        foreach (var (language, expected) in new[] { ("az", az), ("en", en), ("ru", ru) })
        {
            var dictionary = bootstrap.Snapshot.ForLanguage(language);
            Assert.Equal(expected, dictionary.Messages[key]);
            var context = new DefaultHttpContext();
            context.Items[TextLocalizer.ContextKey] = dictionary;
            var localizer = new TextLocalizer(new HttpContextAccessor { HttpContext = context }, bootstrap);
            Assert.Equal(expected, localizer.Get(key, "MISSING"));
            if (expected.Contains("{{id}}", StringComparison.Ordinal))
                Assert.Equal(expected.Replace("{{id}}", "123", StringComparison.Ordinal), localizer.Get(key, "MISSING", new { id = 123 }));
        }
    }
}
