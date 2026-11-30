using System.Security.Claims;
using AutoMapper;
using ECafe.Application.Common.Http;
using ECafe.Application.Repositories.UserRefreshToken;
using ECafe.Application.Repository;
using ECafe.Application.Services.Auth.Abstract;
using ECafe.Application.Services.Auth.Concrete;
using ECafe.Domain.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;

namespace ECafe.Tests;

public sealed class SessionDeviceMetadataTests
{
    private const string ChromeWindows = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/143.0.0.0 Safari/537.36";

    [Theory]
    [InlineData("\"Brave\";v=\"143\", \"Chromium\";v=\"143\", \"Not.A/Brand\";v=\"99\"")]
    [InlineData("\"Chromium\";v=\"143\", \"Brave\";v=\"143\"")]
    [InlineData("\"Brave\" ; v = \"143.1\"")]
    public void CapturePreservesBraveWhenItsUserAgentSaysChrome(string hints)
    {
        var metadata = SessionDeviceMetadata.Capture(Request(ChromeWindows, hints));
        Assert.StartsWith(ChromeWindows, metadata);
        Assert.EndsWith(" Brave/1", metadata);
        Assert.True(SessionDeviceMetadata.IsBrave(metadata));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"Google Chrome\";v=\"143\", \"Chromium\";v=\"143\"")]
    [InlineData("\"NotBrave\";v=\"143\"")]
    [InlineData("\"Brave-like\";v=\"143\"")]
    [InlineData("\"Chromium\";v=\"Brave\"")]
    [InlineData("\"Brave\";v=\"bad\"")]
    [InlineData("\"Brave\";v=\"143\"garbage")]
    public void CaptureDoesNotGuessBraveFromMissingOrUnrelatedHints(string hints)
        => Assert.Equal(ChromeWindows, SessionDeviceMetadata.Capture(Request(ChromeWindows, hints)));

    [Theory]
    [InlineData("Mozilla/5.0 (iPhone) Version/18.0 Mobile/15E148 Safari/604.1 Brave/1")]
    [InlineData("Brave/1")]
    public void ExistingBraveProductIsNotDuplicated(string userAgent)
    {
        Assert.True(SessionDeviceMetadata.IsBrave(userAgent));
        Assert.Equal(userAgent, SessionDeviceMetadata.Capture(Request(userAgent, "\"Brave\";v=\"143\"")));
    }

    [Fact]
    public void UntrustedMetadataIsBoundedToTheExistingDatabaseColumn()
    {
        var metadata = SessionDeviceMetadata.Capture(Request(new string('x', 700), "\"Brave\";v=\"143\""));
        Assert.Equal(500, metadata!.Length);
        Assert.True(SessionDeviceMetadata.IsBrave(metadata));
        Assert.Equal(500, SessionDeviceMetadata.Capture(Request(new string('x', 700), ""))!.Length);
        Assert.Equal(ChromeWindows, SessionDeviceMetadata.Capture(Request(ChromeWindows, new string(' ', 2048) + "\"Brave\";v=\"143\"")));
        Assert.Null(SessionDeviceMetadata.Capture(null));
    }

    [Fact]
    public async Task SessionListUsesEachStoredBrowserAndPreservesCurrentSessionIdentity()
    {
        var context = new DefaultHttpContext
        {
            User = new(new ClaimsIdentity([new("userId", "17"), new("sessionId", "brave-session")], "test"))
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:SessionDeviceLabel:Browsers:0:Pattern"] = "Edg/",
            ["Auth:SessionDeviceLabel:Browsers:0:Label"] = "Edge",
            ["Auth:SessionDeviceLabel:Browsers:1:Pattern"] = "Chrome/",
            ["Auth:SessionDeviceLabel:Browsers:1:Label"] = "Chrome",
            ["Auth:SessionDeviceLabel:Browsers:2:Pattern"] = "Safari/",
            ["Auth:SessionDeviceLabel:Browsers:2:Label"] = "Safari",
            ["Auth:SessionDeviceLabel:Platforms:0:Pattern"] = "Windows",
            ["Auth:SessionDeviceLabel:Platforms:0:Label"] = "Windows"
        }).Build();
        var tokens = new Mock<IUserRefreshTokenRepository>(MockBehavior.Strict);
        tokens.Setup(repository => repository.GetActiveByUserIdAsync(17, It.IsAny<DateTime>())).ReturnsAsync([
            new UserRefreshToken { SessionId = "brave-session", UserAgent = SessionDeviceMetadata.Capture(Request(ChromeWindows, "\"Brave\";v=\"143\"")) },
            new UserRefreshToken { SessionId = "chrome-session", UserAgent = ChromeWindows },
            new UserRefreshToken { SessionId = "edge-session", UserAgent = ChromeWindows + " Edg/143.0" }
        ]);
        var service = new UserSessionManager(new HttpContextAccessor { HttpContext = context }, Mock.Of<IMapper>(),
            configuration, tokens.Object, Mock.Of<IUserSessionStateCache>(), Mock.Of<IApplicationDbTransactionFactory>());

        var sessions = await service.GetMySessionsAsync();

        Assert.Collection(sessions,
            session => { Assert.Equal("Brave / Windows", session.Device); Assert.True(session.IsCurrent); },
            session => { Assert.Equal("Chrome / Windows", session.Device); Assert.False(session.IsCurrent); },
            session => { Assert.Equal("Edge / Windows", session.Device); Assert.False(session.IsCurrent); });
        tokens.VerifyAll();
    }

    /// <summary>Yalniz test brauzerinin metadatasini yaradir; xarici servise ve real hesaba toxunmur.</summary>
    private static HttpRequest Request(string userAgent, string hints)
    {
        var request = new DefaultHttpContext().Request;
        request.Headers.UserAgent = userAgent;
        request.Headers["Sec-CH-UA"] = hints;
        return request;
    }
}
