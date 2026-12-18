using System.Text.Json;
using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Localization.Concrete;
using ECafe.Domain.Policies;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace ECafe.Tests;

public sealed class RestaurantReviewStarLocalizationTests
{
    [Theory]
    [InlineData("modalTitle", "Restoranı qiymətləndirin", "Rate the restaurant", "Оцените ресторан")]
    [InlineData("editTitle", "Qiymətləndirmənizi yeniləyin", "Update your rating", "Измените вашу оценку")]
    [InlineData("modalContext", "{{restaurant}} · Restoran rəyi", "{{restaurant}} · Restaurant review", "{{restaurant}} · Отзыв о ресторане")]
    [InlineData("rate", "Qiymətləndir", "Rate", "Оценить")]
    [InlineData("addText", "Rəy əlavə et", "Add a review", "Добавить отзыв")]
    [InlineData("pickHint", "Qiymətinizi seçin", "Choose your rating", "Выберите оценку")]
    [InlineData("ratingHint", "1–5 · addım 0.1", "1–5 · steps of 0.1", "1–5 · шаг 0,1")]
    [InlineData("ratingRequired", "Ulduzlardan 1–5 aralığında qiymət seçin.", "Select a rating from 1 to 5 using the stars.", "Выберите оценку от 1 до 5 с помощью звёзд.")]
    [InlineData("replyEditorTitle", "Restoran adından cavab", "Respond as the restaurant", "Ответ от имени ресторана")]
    [InlineData("publicReplyHint", "Cavabınız bu rəyin altında hamıya görünəcək.", "Your response will be public under this review.", "Ваш ответ будет виден всем под этим отзывом.")]
    [InlineData("deleteReplyHint", "Müştərinin rəyi, balı və ürəkləri qalacaq.", "The guest's review, rating and likes will remain.", "Отзыв гостя, оценка и отметки «Нравится» сохранятся.")]
    [InlineData("reportPrivate", "Şikayətiniz və səbəbi rəyin altında görünməyəcək.", "Your report and reason will not appear under the review.", "Ваша жалоба и её причина не будут отображаться под отзывом.")]
    [InlineData("sendReport", "Şikayəti göndər", "Submit report", "Отправить жалобу")]
    [InlineData("reportSaved", "Şikayət göndərildi", "Report submitted", "Жалоба отправлена")]
    [InlineData("reportNoHide", "Şikayət göndərilməsi rəyi avtomatik gizlətmir. Müraciətə platforma baxacaq.", "Submitting a report does not automatically hide the review. The platform will assess it.", "Отправка жалобы не скрывает отзыв автоматически. Платформа рассмотрит обращение.")]
    [InlineData("resumeReport", "Şikayətə qayıt", "Return to report", "Вернуться к жалобе")]
    [InlineData("managementReadFailed", "Rəylər görünür, idarəetmə məlumatı alınmadı.", "Reviews are visible, but management details could not be loaded.", "Отзывы доступны, но данные для управления не удалось загрузить.")]
    [InlineData("reportAction", "Şikayət et", "Report", "Пожаловаться")]
    public void ReviewCopyMatchesApprovedHandoffAndRequestDictionary(string suffix, string az, string en, string ru)
    {
        var bootstrap = new TranslationBootstrap();
        var key = "ui.restaurantReviews." + suffix;
        foreach (var (language, expected) in new[] { ("az", az), ("en", en), ("ru", ru) })
        {
            var dictionary = bootstrap.Snapshot.ForLanguage(language);
            Assert.Equal(expected, dictionary.Messages[key]);
            var context = new DefaultHttpContext();
            context.Items[TextLocalizer.ContextKey] = dictionary;
            var localizer = new TextLocalizer(new HttpContextAccessor { HttpContext = context }, bootstrap);
            Assert.Equal(expected, localizer.Get(key, "MISSING_REVIEW_COPY"));
        }
    }

    [Theory]
    [InlineData("az")]
    [InlineData("en")]
    [InlineData("ru")]
    public void ReviewCatalogHas123UniqueCompleteEntriesInEveryLanguage(string language)
    {
        var assembly = typeof(TranslationBootstrap).Assembly;
        var name = Assert.Single(assembly.GetManifestResourceNames(),
            row => row.EndsWith(".restaurant-reviews-ui.server.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var document = JsonDocument.Parse(stream);
        var entries = document.RootElement.EnumerateObject().ToArray();
        Assert.Equal(123, entries.Length);
        Assert.Equal(entries.Length, entries.Select(row => row.Name).Distinct(StringComparer.Ordinal).Count());
        var snapshot = new TranslationBootstrap().Snapshot;
        var messages = snapshot.ForLanguage(language).Messages;
        Assert.Equal(123, messages.Keys.Count(key => key.StartsWith("ui.restaurantReviews.", StringComparison.Ordinal)));
        foreach (var entry in entries)
        {
            Assert.StartsWith("ui.restaurantReviews.", entry.Name);
            Assert.Equal(TranslationPolicy.Languages.Order(), entry.Value.EnumerateObject().Select(row => row.Name).Order());
            var text = JsonSerializer.Deserialize<TranslationText>(entry.Value.GetRawText(), TranslationJson.Options)!;
            TranslationPolicy.ValidateText(text);
            var expected = entry.Value.GetProperty(language).GetString();
            Assert.False(string.IsNullOrWhiteSpace(expected));
            Assert.Equal(expected, messages[entry.Name]);
        }
    }

    [Theory]
    [InlineData("az", "Nümunə restoran · Restoran rəyi")]
    [InlineData("en", "Nümunə restoran · Restaurant review")]
    [InlineData("ru", "Nümunə restoran · Отзыв о ресторане")]
    public void ModalContextRendersRestaurantAsTextWithoutReinterpretingIt(string language, string expected)
    {
        var bootstrap = new TranslationBootstrap();
        var context = new DefaultHttpContext();
        context.Items[TextLocalizer.ContextKey] = bootstrap.Snapshot.ForLanguage(language);
        var localizer = new TextLocalizer(new HttpContextAccessor { HttpContext = context }, bootstrap);
        const string key = "ui.restaurantReviews.modalContext";
        Assert.Equal(expected, localizer.Get(key, "MISSING_REVIEW_COPY", new { restaurant = "Nümunə restoran" }));
        var literal = "{{restaurant}} <script>";
        Assert.Equal(expected.Replace("Nümunə restoran", literal, StringComparison.Ordinal),
            localizer.Get(key, "MISSING_REVIEW_COPY", new { restaurant = literal }));
    }
}
