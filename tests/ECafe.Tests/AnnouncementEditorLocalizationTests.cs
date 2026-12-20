using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Localization.Concrete;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace ECafe.Tests;

public sealed class AnnouncementEditorLocalizationTests
{
    [Theory]
    [InlineData("ui.announcementEditor.createTitle", "Yenilik yarat", "Create announcement", "Создать новость")]
    [InlineData("ui.announcementEditor.editTitle", "Yeniliyi redaktə et", "Edit announcement", "Редактировать новость")]
    [InlineData("ui.announcementEditor.content", "Məzmun", "Content", "Содержание")]
    [InlineData("ui.announcementEditor.audience", "Auditoriya", "Audience", "Аудитория")]
    [InlineData("ui.announcementEditor.publication", "Yayımlama", "Publication", "Публикация")]
    [InlineData("ui.announcementEditor.filled", "Doldurulub", "Complete", "Заполнено")]
    [InlineData("ui.announcementEditor.empty", "Boşdur", "Empty", "Пусто")]
    [InlineData("ui.announcementEditor.titleRequired", "Başlıq daxil edin.", "Enter a title.", "Введите заголовок.")]
    [InlineData("ui.announcementEditor.bodyRequired", "Mətn daxil edin.", "Enter the message.", "Введите текст.")]
    [InlineData("ui.announcementEditor.rolesRequired", "Ən azı bir rol seçin.", "Select at least one role.", "Выберите хотя бы одну роль.")]
    [InlineData("ui.announcementEditor.invalidFields", "Məlumatları yoxlayın", "Check the details", "Проверьте данные")]
    [InlineData("ui.announcementEditor.previewHeading", "İstifadəçi görünüşü", "Recipient view", "Вид для получателя")]
    [InlineData("ui.announcementEditor.blankTitle", "Başlıq hələ daxil edilməyib", "No title entered yet", "Заголовок ещё не указан")]
    [InlineData("ui.announcementEditor.blankBody", "Bu dildə mətn hələ daxil edilməyib.", "No message entered in this language yet.", "Текст на этом языке ещё не указан.")]
    [InlineData("ui.announcementEditor.relatedRestaurant", "Paylaşımın aid olduğu restoran", "Restaurant this announcement concerns", "Ресторан, к которому относится новость")]
    [InlineData("ui.announcementEditor.visibleAudience", "Görünmə xülasəsi", "Audience summary", "Кто увидит новость")]
    [InlineData("ui.announcementEditor.whoSees", "Kimlər görəcək?", "Who will see it?", "Кому показывать?")]
    [InlineData("ui.announcementEditor.customerAudience", "Bütün giriş etmiş müştərilər — restoranla bağlılıq tələb olunmur.", "All signed-in customers — no restaurant affiliation is required.", "Все вошедшие клиенты — связь с рестораном не требуется.")]
    [InlineData("ui.announcementEditor.staffAudience", "Restoran #{{id}} üzrə uyğun aktiv profillər: {{roles}}.", "Eligible active profiles at restaurant #{{id}}: {{roles}}.", "Подходящие активные профили ресторана #{{id}}: {{roles}}.")]
    [InlineData("ui.announcementEditor.globalStaffAudience", "Bütün restoranlar üzrə uyğun aktiv profillər: {{roles}}.", "Eligible active profiles across all restaurants: {{roles}}.", "Подходящие активные профили всех ресторанов: {{roles}}.")]
    [InlineData("ui.announcementEditor.adminAudience", "Uyğun platforma adminləri — restoranla bağlılıq tələb olunmur.", "Eligible platform administrators — no restaurant affiliation is required.", "Уполномоченные администраторы платформы — связь с рестораном не требуется.")]
    [InlineData("ui.announcementEditor.selectRestaurant", "Restoran seç", "Select a restaurant", "Выберите ресторан")]
    [InlineData("ui.announcementEditor.linkDestination", "Keçid hədəfi", "Link destination", "Куда ведёт ссылка")]
    [InlineData("ui.announcementEditor.linkSection", "Bölmə", "Section", "Раздел")]
    [InlineData("ui.announcementEditor.profile", "Restoran profili", "Restaurant profile", "Профиль ресторана")]
    [InlineData("ui.announcementEditor.reviews", "Rəylər", "Reviews", "Отзывы")]
    [InlineData("ui.announcementEditor.existingLink", "Mövcud keçid saxlanılır", "Existing link is preserved", "Существующая ссылка сохранена")]
    [InlineData("ui.announcementEditor.replaceLink", "Başqa keçid seç", "Choose another link", "Выбрать другую ссылку")]
    [InlineData("ui.announcementEditor.linkRequired", "Keçid seçin.", "Choose a link.", "Выберите ссылку.")]
    [InlineData("ui.announcementEditor.buttonText", "Düymə mətni · istəyə bağlı", "Button text · optional", "Текст кнопки · необязательно")]
    [InlineData("ui.announcementEditor.additionalSettings", "Mövcud əlavə ayar", "Existing additional setting", "Существующая дополнительная настройка")]
    [InlineData("ui.announcementEditor.prepare", "Yayıma hazırla", "Prepare for publication", "Подготовить к публикации")]
    [InlineData("ui.announcementEditor.reviewTitle", "Yayımdan əvvəl yoxlayın", "Review before publishing", "Проверьте перед публикацией")]
    [InlineData("ui.announcementEditor.backToEdit", "Redaktəyə qayıt", "Back to editing", "Вернуться к редактированию")]
    [InlineData("ui.announcementEditor.unsaved", "Saxlanmamış dəyişikliklər var", "Unsaved changes", "Есть несохранённые изменения")]
    [InlineData("ui.announcementEditor.savedDraft", "Qaralama serverdə saxlanılıb", "Draft saved on the server", "Черновик сохранён на сервере")]
    [InlineData("ui.announcementEditor.saving", "Saxlanılır…", "Saving…", "Сохранение…")]
    [InlineData("ui.announcementEditor.leaveTitle", "Saxlanmamış dəyişikliklər var", "Unsaved changes", "Есть несохранённые изменения")]
    [InlineData("ui.announcementEditor.leaveMessage", "Çıxmazdan əvvəl qaralamanı saxlayın və ya redaktəyə qayıdın.", "Save your draft before leaving or return to editing.", "Сохраните черновик перед выходом или вернитесь к редактированию.")]
    [InlineData("ui.announcementEditor.stay", "Redaktəyə qayıt", "Return to editing", "Вернуться к редактированию")]
    [InlineData("ui.announcementEditor.discard", "Dəyişiklikləri at", "Discard changes", "Отменить изменения")]
    [InlineData("ui.announcementEditor.saveAndLeave", "Saxla və çıx", "Save and leave", "Сохранить и выйти")]
    [InlineData("ui.announcementEditor.image", "Şəkil", "Image", "Изображение")]
    [InlineData("ui.announcementEditor.optional", "istəyə bağlı", "optional", "необязательно")]
    [InlineData("ui.announcementEditor.chooseImage", "Şəkil seç", "Choose image", "Выбрать изображение")]
    [InlineData("ui.announcementEditor.removeImage", "Şəkli sil", "Remove image", "Удалить изображение")]
    [InlineData("ui.announcementEditor.uploading", "Şəkil yüklənir…", "Uploading image…", "Загрузка изображения…")]
    [InlineData("ui.announcementEditor.uploadFailed", "Şəkil yüklənməsi təsdiqlənmədi. Qaralamanın məzmunu dəyişdirilməyib.", "The image upload was not confirmed. Draft content was not changed.", "Загрузка изображения не подтверждена. Содержание черновика не изменено.")]
    [InlineData("ui.announcementEditor.imageUnavailable", "Şəkil əlavə etmək hazırda əlçatan deyil.", "Image uploads are currently unavailable.", "Загрузка изображений сейчас недоступна.")]
    [InlineData("ui.announcementEditor.imageFailed", "Şəkil göstərilə bilmir. Mətn qalır.", "The image cannot be displayed. Text is retained.", "Не удалось показать изображение. Текст остаётся доступным.")]
    public void EditorCopyMatchesHandoffAndRuntimeInterpolation(string key, string az, string en, string ru)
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
            Assert.Equal(expected.Replace("{{id}}", "123", StringComparison.Ordinal).Replace("{{roles}}", "Roles", StringComparison.Ordinal),
                localizer.Get(key, "MISSING", new { id = 123, roles = "Roles" }));
        }
    }

    [Fact]
    public void EditorResourceHasExactlyFiftyCompleteNewKeys()
    {
        var bootstrap = new TranslationBootstrap();
        foreach (var language in new[] { "az", "en", "ru" })
        {
            var messages = bootstrap.Snapshot.ForLanguage(language).Messages;
            Assert.Equal(50, messages.Keys.Count(key => key.StartsWith("ui.announcementEditor.", StringComparison.Ordinal)));
            Assert.All(messages.Where(pair => pair.Key.StartsWith("ui.announcementEditor.", StringComparison.Ordinal)),
                pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value)));
        }
    }
}

