using System.Text.Json;
using Xunit;

namespace ECafe.Tests;

public sealed class BclCryptographySecurityTests
{
    [Theory]
    [InlineData("ECafe.Api.deps.json")]
    [InlineData("ECafe.Tests.deps.json")]
    public void RuntimeGraphResolvesThePatchedCryptographyPackage(string manifestName)
    {
        var packages = Packages(manifestName);
        var package = Assert.Single(packages, name => name.StartsWith("Microsoft.Bcl.Cryptography/", StringComparison.Ordinal));
        Assert.Equal("Microsoft.Bcl.Cryptography/10.0.16", package);
    }

    [Theory]
    [InlineData("ECafe.Api.deps.json")]
    [InlineData("ECafe.Tests.deps.json")]
    public void StandaloneJsonAndCborCannotReintroduceTheAffectedRelease(string manifestName)
    {
        var affected = Packages(manifestName).Where(name =>
            name.StartsWith("System.Text.Json/", StringComparison.Ordinal) ||
            name.StartsWith("System.Formats.Cbor/", StringComparison.Ordinal));
        // Shared framework bu kitabxanaları verdikdə ayrıca package sətri olmur; runtime minimumu ayrıca test edilir.
        foreach (var package in affected)
        {
            var version = Version.Parse(package.Split('/')[1]);
            Assert.Equal(10, version.Major);
            Assert.Equal(0, version.Minor);
            Assert.True(version >= new Version(10, 0, 16),
                $"Standalone package must include CVE-2026-128145 fix on the supported .NET 10 train: {package}");
        }
    }

    /// <summary>Build nəticəsindəki real API/test dependency manifestini oxuyur; repo, istifadəçi konfiqurasiyası və canlı servis açmır.</summary>
    private static string[] Packages(string manifestName)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, manifestName)));
        return document.RootElement.GetProperty("libraries").EnumerateObject().Select(package => package.Name).ToArray();
    }
}
