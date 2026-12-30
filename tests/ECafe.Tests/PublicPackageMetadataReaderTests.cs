using ECafe.Application.Common.Exceptions;
using ECafe.Application.Services.Packages;
using ECafe.Domain.Exceptions;
using Xunit;

namespace ECafe.Tests;

public sealed class PublicPackageMetadataReaderTests
{
    [Theory]
    [InlineData(false, false, false, null, "permission")]
    [InlineData(true, false, false, null, "permission,read,validate")]
    [InlineData(true, true, false, null, "permission,read,permission,validate")]
    [InlineData(true, true, true, "metadata", "permission,read,permission,validate")]
    public async Task ReadPublicMetadataOnlyReturnsDataWhileAllowed(bool initiallyAllowed, bool hasData,
        bool finallyAllowed, string? expected, string sequence)
    {
        using var cancellation = new CancellationTokenSource();
        var events = new List<string>();
        var result = await PublicPackageMetadataReader.ReadAsync(
            token =>
            {
                Assert.Equal(cancellation.Token, token);
                events.Add("permission");
                return Task.FromResult(events.Count == 1 ? initiallyAllowed : finallyAllowed);
            },
            token =>
            {
                Assert.Equal(cancellation.Token, token);
                events.Add("read");
                return Task.FromResult(hasData ? "metadata" : null);
            },
            cancellation.Token,
            token =>
            {
                Assert.Equal(cancellation.Token, token);
                events.Add("validate");
                return Task.CompletedTask;
            });

        Assert.Equal(expected, result);
        Assert.Equal(sequence.Split(','), events);
    }

    [Fact]
    public async Task ReadPublicMetadataPreservesNotFoundEvenWhenNoMetadataRemains()
    {
        var failure = new NotFoundException(ErrorCode.TablePanoramaNotFound);
        var error = await Assert.ThrowsAsync<NotFoundException>(() => PublicPackageMetadataReader.ReadAsync<string>(
            _ => Task.FromResult(true),
            _ => Task.FromResult<string?>(null),
            default,
            _ => Task.FromException(failure)));

        Assert.Same(failure, error);
    }
}
