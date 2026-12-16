using ECafe.Application.DTOs.SiteAppearance;
using ECafe.Application.Services.SiteAppearance;
using Xunit;

namespace ECafe.Tests;

public sealed class SiteHolidayCacheTests
{
    [Fact]
    public async Task PublicFailureUsesBoundedStaleCacheThenUnavailableWithoutPretendingAConfirmedOff()
    {
        var clock = new HolidayTestClock(DateTimeOffset.UtcNow);
        var cache = new SiteHolidayPublicCache(clock);
        cache.StoreValidated(new(true, "newyear", 4));
        clock.Now += TimeSpan.FromSeconds(31);
        Assert.Equal(new(true, "newyear", 4, "stale"), await cache.GetAsync(_ => throw new TimeoutException(), default));
        clock.Now += TimeSpan.FromMinutes(5);
        Assert.Equal(new(false, null, null, "unavailable"), await cache.GetAsync(_ => throw new TimeoutException(), default));
        clock.Now += TimeSpan.FromSeconds(11);
        Assert.Equal(new(false, null, 5, "current"), await cache.GetAsync(_ => Task.FromResult(new SiteHolidayValue(false, null, 5)), default));
    }

    [Fact]
    public async Task ConcurrentReadsShareOneBoundedLoadAndReadFailuresDoNotHammerTheDatabase()
    {
        var clock = new HolidayTestClock(DateTimeOffset.UtcNow);
        var cache = new SiteHolidayPublicCache(clock);
        var ready = new TaskCompletionSource<SiteHolidayValue>(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        var reads = Enumerable.Range(0, 12).Select(_ => cache.GetAsync(_ => { Interlocked.Increment(ref count); return ready.Task; }, default)).ToArray();
        ready.SetResult(new(true, "novruz", 1));
        var results = await Task.WhenAll(reads);
        Assert.Equal(1, count);
        Assert.All(results, result => Assert.Equal("novruz", result.PresetKey));
        clock.Now += TimeSpan.FromSeconds(31);
        await cache.GetAsync(_ => { count++; throw new InvalidOperationException("Transient provider wrapper", new HolidayDbException()); }, default);
        await cache.GetAsync(_ => { count++; throw new TimeoutException(); }, default);
        Assert.Equal(2, count);
        clock.Now += TimeSpan.FromSeconds(11);
        await cache.GetAsync(_ => { count++; throw new TimeoutException(); }, default);
        Assert.Equal(3, count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateOldReadOrFailureCannotReplaceOrStaleMarkANewerCommittedSetting(bool fail)
    {
        var clock = new HolidayTestClock(DateTimeOffset.UtcNow);
        var cache = new SiteHolidayPublicCache(clock);
        var ready = new TaskCompletionSource<SiteHolidayValue>(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = cache.GetAsync(_ => ready.Task, default);
        cache.StoreValidated(new(true, "qurban", 2));
        if (fail) ready.SetException(new TimeoutException());
        else ready.SetResult(new(false, null, 1));
        Assert.Equal(new(true, "qurban", 2, "current"), await read);
    }

    [Fact]
    public async Task CallerCancellationIsNotSwallowedAndSlowOptionalReadHasAnIndependentTimeout()
    {
        var cache = new SiteHolidayPublicCache(TimeProvider.System);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.GetAsync(_ => Task.FromResult(SiteHolidayValue.Default), canceled.Token));
        var never = new TaskCompletionSource<SiteHolidayValue>(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.Equal(new(false, null, null, "unavailable"), await cache.GetAsync(_ => never.Task, default).WaitAsync(TimeSpan.FromSeconds(4)));
        never.SetResult(SiteHolidayValue.Default);
    }
}
