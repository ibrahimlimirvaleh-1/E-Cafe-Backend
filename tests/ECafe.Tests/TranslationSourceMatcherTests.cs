using ECafe.Application.Services.Localization;
using ECafe.Application.Services.Localization.Concrete;
using Xunit;

namespace ECafe.Tests;

public sealed class TranslationSourceMatcherTests
{
    [Theory]
    [InlineData("Order #42 confirmed.", "42")]
    [InlineData("Order # confirmed.", "")]
    [InlineData("Order #first\nsecond confirmed.", "first\nsecond")]
    [InlineData("Order #<script>{amount}</script> confirmed.", "<script>{amount}</script>")]
    public void LiteralEdgesPreserveCapturedText(string source, string expected)
    {
        var matcher = new TranslationSourceMatcher([new("order", "Order #{id} confirmed.")]);
        var match = matcher.Match(source);
        Assert.Equal("order", match!.Key);
        Assert.Equal(expected, match.Arguments["id"]);
    }

    [Theory]
    [InlineData("User said: Order #42 confirmed.")]
    [InlineData("order #42 confirmed.")]
    [InlineData("Order #42 confirmed. trailing")]
    [InlineData("Order #42 rejected.")]
    [InlineData("Order #")]
    public void UnknownTextAndPartialOrCaseInsensitiveMatchesAreRejected(string source)
    {
        var matcher = new TranslationSourceMatcher([new("order", "Order #{id} confirmed.")]);
        Assert.Null(matcher.Match(source));
    }

    [Theory]
    [InlineData("{value} suffix", "value suffix", "value")]
    [InlineData("prefix {value}", "prefix value", "value")]
    [InlineData("{value}", "anything\nelse", "anything\nelse")]
    [InlineData("[{value}].+", "[literal].+", "literal")]
    [InlineData("prefix {{ value }} suffix", "prefix value suffix", "value")]
    public void EmptyEdgesAndEscapedRegexCharactersKeepExistingSemantics(string template, string source, string expected)
    {
        var matcher = new TranslationSourceMatcher([new("template", template)]);
        Assert.Equal(expected, matcher.Match(source)!.Arguments["value"]);
    }

    [Fact]
    public void ExactTextWinsBeforeTemplatesAndTemplateOrderIsPreserved()
    {
        var matcher = new TranslationSourceMatcher([
            new("first", "Order {id}"), new("second", "Order {value}"), new("exact", "Order 42")]);
        Assert.Equal("exact", matcher.Match("Order 42")!.Key);
        Assert.Equal("first", matcher.Match("Order 43")!.Key);
    }

    [Fact]
    public void RepeatedNamesMustHaveIdenticalValuesAndAdjacentParametersStayLazy()
    {
        var matcher = new TranslationSourceMatcher([new("repeat", "{id}/{id}")]);
        Assert.Equal("42", matcher.Match("42/42")!.Arguments["id"]);
        Assert.Null(matcher.Match("42/43"));

        var adjacent = new TranslationSourceMatcher([new("adjacent", "[{first}{second}]")]);
        var match = adjacent.Match("[value]")!;
        Assert.Equal("", match.Arguments["first"]);
        Assert.Equal("value", match.Arguments["second"]);
    }

    [Fact]
    public void SourceLengthLimitStillAppliesBeforeExactAndTemplateMatching()
    {
        var oversized = new string('x', 16001);
        var matcher = new TranslationSourceMatcher([new("exact", oversized), new("template", "{value}")]);
        Assert.Null(matcher.Match(oversized));
        Assert.Equal(16000, ((string)matcher.Match(new string('x', 16000))!.Arguments["value"]!).Length);
    }

    [Fact]
    public void SinglePlaceholderPreservesTheEntireCapture()
    {
        var matcher = new TranslationSourceMatcher([new("template", "[{value}].+")]);

        const string capture = "first\nsecond [literal].+ <script>{amount}</script>";
        var match = matcher.Match("[" + capture + "].+");
        Assert.NotNull(match);
        Assert.Equal("template", match.Key);
        Assert.Equal(capture, match.Arguments["value"]);
        Assert.Null(matcher.Match("[" + capture + "].+ trailing"));
    }

    [Theory]
    [InlineData("en", "You are eligible for a refund of 20.00 AZN. You can request the refund.")]
    [InlineData("ru", "Вам доступен возврат 20.00 AZN. Вы можете подать запрос на возврат.")]
    public void FirstRefundTranslationPreservesTheAmountAndLanguage(string language, string expected)
    {
        var bootstrap = new TranslationBootstrap();
        const string source = "20.00 AZN geri ödəniş hüququnuz var. Geri ödəniş üçün müraciət edə bilərsiniz.";

        var match = bootstrap.SourceMatcher.Match(source);
        Assert.NotNull(match);
        Assert.Equal("api.refund.requestEligibility", match.Key);
        Assert.Equal("20.00", match.Arguments["amount"]);
        Assert.Equal(expected, TextLocalizer.Render(bootstrap.Snapshot.ForLanguage(language).Messages, match.Key, source, match.Arguments));
    }

    [Fact]
    public void SingleCaptureCannotUseOverlappingLiteralEdges()
    {
        var matcher = new TranslationSourceMatcher([new("template", "ab{value}bc")]);
        Assert.Null(matcher.Match("abc"));
        Assert.Equal("", matcher.Match("abbc")!.Arguments["value"]);
    }

    [Fact]
    public void MultiplePlaceholdersMatchLongInputOnTheFirstCallAndKeepLaterExactMatches()
    {
        var matcher = new TranslationSourceMatcher([new("template", "{first}{value}"), new("exact", "Known text")]);
        var source = new string('a', 12000) + "!";
        var match = matcher.Match(source)!;
        Assert.Equal("", match.Arguments["first"]);
        Assert.Equal(source, match.Arguments["value"]);
        Assert.Equal("exact", matcher.Match("Known text")!.Key);
        Assert.Equal("value", matcher.Match("value")!.Arguments["value"]);
    }

    [Fact]
    public void UnrelatedLiteralEdgesAreSkippedBeforeParameterMatching()
    {
        var matcher = new TranslationSourceMatcher([new("unrelated", "Other {first}{value} end"), new("wanted", "{value}")]);
        var source = new string('a', 12000) + "!";

        Assert.Equal("wanted", matcher.Match(source)!.Key);
    }

    [Fact]
    public void LiteralScannerPreservesLazyCaptureSemanticsAcrossBoundedCorpus()
    {
        string[] templates = ["{a}", "{a}/{b}", "{a}/{a}", "{a}{b}", "ab{a}ba{b}ab", "{a}/a{b}/",
            "{a}a{b}b{c}", "/{a}/{b}/", "{a}aba{b}bab{c}", "{a}{{b}}/{a}",
            "aba{a}xy{b}\r\n", "{a}/{a}\r\n", "aba{a}İı{b}\r\n"];
        var sources = Corpus().ToArray();
        foreach (var template in templates)
        {
            var matcher = new TranslationSourceMatcher([new("key", template)]);
            var oracle = new TranslationSourceMatcherRegexOracle(template);
            foreach (var source in sources)
            {
                var expected = oracle.Match(source);
                var actual = matcher.Match(source);
                Assert.Equal(expected is null, actual is null);
                if (expected is null) continue;
                Assert.Equal(expected.OrderBy(pair => pair.Key), actual!.Arguments.OrderBy(pair => pair.Key));
            }
        }
    }

    [Fact]
    public void ColdKitchenPreparingMessageResolvesAndRendersBothTargetLanguages()
    {
        var bootstrap = new TranslationBootstrap();
        var localizer = new TextLocalizer(new Microsoft.AspNetCore.Http.HttpContextAccessor(), bootstrap);
        const string source = "Mətbəx Masa-1 üçün #1 nömrəli sifarişi hazırlamağa başladı.";
        var match = localizer.ResolveNotificationSource(source)!;
        Assert.Equal("notification.waiterOrderPreparing.message", match.Key);
        Assert.Equal("Masa-1", match.Arguments["tableName"]); Assert.Equal("1", match.Arguments["orderId"]);
        Assert.Equal("The kitchen started preparing order #1 for Masa-1.",
            TextLocalizer.Render(bootstrap.Snapshot.ForLanguage("en").Messages, match.Key, source, match.Arguments));
        Assert.Equal("Кухня начала готовить заказ № 1 для стола Masa-1.",
            TextLocalizer.Render(bootstrap.Snapshot.ForLanguage("ru").Messages, match.Key, source, match.Arguments));
    }

    [Fact]
    public void SharedMatcherCanResolveMultipleParametersConcurrentlyWithoutMutableMatchState()
    {
        var matcher = new TranslationSourceMatcher([new("key", "Table {table} / Order {id}.")]);
        Parallel.For(0, 200, index =>
        {
            var match = matcher.Match($"Table {index} / Order {index + 1}.")!;
            Assert.Equal(index.ToString(), match.Arguments["table"]);
            Assert.Equal((index + 1).ToString(), match.Arguments["id"]);
        });
    }

    [Theory]
    [InlineData("aba{first}xy{second}\r\n", "aba123xy4\r\n", "123", "4")]
    [InlineData("aba{first}İı{second}\r\n", "aba🧁İıa\r\n", "🧁", "a")]
    [InlineData("{first}/{second}\r\n", "42/43\r\n", "42", "43")]
    public void LineEndingTemplatesPreserveActualCapturedText(string template, string source, string first, string second)
    {
        var matcher = new TranslationSourceMatcher([new("key", template)]);
        var match = matcher.Match(source)!;
        Assert.Equal(first, match.Arguments["first"]);
        Assert.Equal(second, match.Arguments["second"]);
    }

    [Fact]
    public void LineEndingDoesNotEraseTheRepeatedNameEqualityGuard()
    {
        var matcher = new TranslationSourceMatcher([new("key", "{id}/{id}\r\n")]);
        Assert.Equal("42", matcher.Match("42/42\r\n")!.Arguments["id"]);
        Assert.Null(matcher.Match("42/43\r\n"));
    }
    /// <summary>Qısa təkrar/overlap nümunələrini tam yaradır; regex oracle yalnız bu məhdud test məlumatı üzərində işləyir.</summary>
    private static IEnumerable<string> Corpus()
    {
        var level = new[] { string.Empty };
        for (var length = 0; length <= 6; length++)
        {
            foreach (var value in level) yield return value;
            level = level.SelectMany(value => new[] { value + "a", value + "b", value + "/" }).ToArray();
        }
        foreach (var value in new[] { "first\nsecond", "<script>{id}</script>", "ababa/bab", " / ", "[]", "{value}", "aba123xy4\r\n", "42/42\r\n", "42/43\r\n", "aba🧁İıa\r\n" }) yield return value;
    }
}
