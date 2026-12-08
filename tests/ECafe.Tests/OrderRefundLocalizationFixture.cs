using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Localization.Concrete;
using Microsoft.AspNetCore.Http;
using Moq;

namespace ECafe.Tests;

public sealed class OrderRefundLocalizationFixture
{
    private readonly TranslationBootstrap _bootstrap = new();

    public TranslationSnapshot Snapshot => _bootstrap.Snapshot;

    /// <summary>Hər lokalizator üçün ayrıca sorğu konteksti qurur; dil kontekstini AsyncLocal və ya qlobal culture vasitəsilə paylaşmır.</summary>
    public TextLocalizer CreateLocalizer(string language)
    {
        var context = new DefaultHttpContext();
        context.Items[TextLocalizer.ContextKey] = Snapshot.ForLanguage(language);
        var accessor = new Mock<IHttpContextAccessor>();
        accessor.SetupGet(value => value.HttpContext).Returns(context);
        return new(accessor.Object, _bootstrap);
    }
}
