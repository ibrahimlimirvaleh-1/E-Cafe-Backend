using ECafe.Domain.Policies;
using Xunit;

namespace ECafe.Tests;

public sealed class AnnouncementInternalPathTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/account")]
    [InlineData("/restaurants/12#reviews")]
    [InlineData("/admin?view=reports&restaurantId=12")]
    [InlineData("/new-feature-that-did-not-exist-before")]
    [InlineData("/reservations?next=/account&day=2026-12-18")]
    [InlineData("/restaurants/%C3%A7inar")]
    [InlineData("/restaurants/%C3%A7inar?name=%D0%BA%D0%B0%D1%84%D0%B5#r%C9%99y")]
    [InlineData("/notifications?q=%E2%98%95#details")]
    [InlineData("/orders?rating=3.7#details")]
    public void SafeInternalPathsDoNotRequireARegisteredFeature(string path) => Assert.True(AnnouncementInternalPath.IsValid(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://ecafe.invalid/account")]
    [InlineData("https://evil.test")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,test")]
    [InlineData("//evil.test")]
    [InlineData("/\\evil.test")]
    [InlineData("/%2fevil.test")]
    [InlineData("/%5cevil.test")]
    [InlineData("/%252fevil.test")]
    [InlineData("/%00")]
    [InlineData("/%0d%0aLocation:evil")]
    [InlineData("/x/../account")]
    [InlineData("/x/%2e%2e/account")]
    [InlineData("/x/%252e%252e/account")]
    [InlineData("/x%")]
    [InlineData("/x%GG")]
    [InlineData(" /account")]
    [InlineData("/account ")]
    [InlineData("/account\n")]
    [InlineData("/account?next=https%3a%2f%2fevil.test")]
    [InlineData("/account?next=//evil.test")]
    [InlineData("/account#javascript:alert(1)")]
    [InlineData("/account?next=JaVaScRiPt:alert(1)")]
    [InlineData("/account?next=%252f%252fevil.test")]
    [InlineData("/account?x=a%20b")]
    [InlineData("/account\uFEFF")]
    [InlineData("/\uFEFFaccount")]
    [InlineData("/account%EF%BB%BF")]
    [InlineData("/account%ef%bb%bf")]
    [InlineData("/account?tab=x\uFEFF")]
    [InlineData("/account?tab=%EF%BB%BF")]
    [InlineData("/account#%EF%BB%BF")]
    public void UnsafePathsAreRejectedWithoutNormalization(string? path) => Assert.False(AnnouncementInternalPath.IsValid(path));

    [Fact]
    public void LengthBoundaryIsTechnicalNotABusinessRouteAllowlist()
    {
        Assert.True(AnnouncementInternalPath.IsValid("/" + new string('a', 2047)));
        Assert.False(AnnouncementInternalPath.IsValid("/" + new string('a', 2048)));
    }
}
