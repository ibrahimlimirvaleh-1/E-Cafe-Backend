using System.Net;
using System.Net.Http.Json;
using ECafe.Application.DTOs.RestaurantCampaigns;
using ECafe.Infrastructure.Services.Campaigns;
using ECafe.Shared.Http;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ECafe.Tests;

public sealed class CampaignBroadcastHttpTests
{
    private const string Preference = "/api/v1/customers/me/campaign-email-preference";
    private const string Unsubscribe = "/api/v1/public/campaign-email/unsubscribe";

    [Fact]
    public async Task OwnPreferenceIsAuthenticatedNoStoreVersionedAndRejectsMalformedBodies()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        await CampaignBroadcastTests.SeedAudienceAsync(f.Db);
        await using var app = await RestaurantCampaignHttpTests.HostAsync(f);
        using var client = app.GetTestClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Preference)).StatusCode);
        client.DefaultRequestHeaders.Add("X-Test-Campaign-Actor", "manager");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Preference)).StatusCode);
        client.DefaultRequestHeaders.Remove("X-Test-Campaign-Actor");
        client.DefaultRequestHeaders.Add("X-Test-Campaign-Actor", "customer");
        client.DefaultRequestHeaders.Add(RequestHeaderNames.ActiveRoleId, "5");
        using var read = await client.GetAsync(Preference);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.True(read.Headers.CacheControl?.NoStore);
        Assert.Equal(new(true, 0), await read.Content.ReadFromJsonAsync<CampaignEmailPreferenceResponse>());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Preference, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(Preference, new { emailEnabled = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(Preference, new { emailEnabled = false, expectedVersion = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(Preference, new { emailEnabled = true, expectedVersion = 0 })).StatusCode);
        Assert.False((await f.Db.CampaignEmailPreferences.SingleAsync()).EmailEnabled);
        client.DefaultRequestHeaders.Remove(RequestHeaderNames.ActiveRoleId);
        client.DefaultRequestHeaders.Add(RequestHeaderNames.ActiveRoleId, "3");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(Preference, new { emailEnabled = true, expectedVersion = 1 })).StatusCode);
    }

    [Fact]
    public async Task AnonymousUnsubscribeRequiresExplicitPostAndNeverDisclosesRecipient()
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        await CampaignBroadcastTests.SeedAudienceAsync(f.Db);
        await using var app = await RestaurantCampaignHttpTests.HostAsync(f);
        var service = new CampaignEmailPreferences(f.Db, new HttpContextAccessor(), app.Services.GetRequiredService<IDataProtectionProvider>(), TimeProvider.System);
        var value = service.CreateUnsubscribeToken(101);
        using var client = app.GetTestClient();
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.GetAsync(Unsubscribe)).StatusCode);
        Assert.Empty(await f.Db.CampaignEmailPreferences.ToListAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Unsubscribe, new { token = "invalid" })).StatusCode);
        using var result = await client.PostAsJsonAsync(Unsubscribe, new { token = value });
        Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        Assert.True(result.Headers.CacheControl?.NoStore);
        Assert.Empty(await result.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(Unsubscribe, new { token = value })).StatusCode);
        Assert.False((await f.Db.CampaignEmailPreferences.SingleAsync()).EmailEnabled);
    }
}
