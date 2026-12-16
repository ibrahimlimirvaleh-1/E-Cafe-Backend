using ECafe.Domain.Enums;
using ECafe.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static ECafe.Tests.RestaurantCampaignFixture;

namespace ECafe.Tests;

public sealed class RestaurantCampaignFileWriteTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task EverySaveOverloadRejectsCampaignImageTypePromotion(int mode)
    {
        await using var f = new RestaurantCampaignFixture();
        await f.SeedAsync();
        var id = await f.ImageAsync();
        await f.Service.CreateAsync(RestaurantId, RestaurantCampaignTests.Request() with { ImageFileId = id }, default);
        var file = await f.Db.Files.SingleAsync(row => row.Id == id);
        file.FileTypeId = (int)FileTypeCode.MenuItemImage;
        var error = await Assert.ThrowsAsync<BusinessRuleException>(async () =>
        {
            switch (mode)
            {
                case 0: f.Db.SaveChanges(); break;
                case 1: f.Db.SaveChanges(false); break;
                case 2: await f.Db.SaveChangesAsync(); break;
                default: await f.Db.SaveChangesAsync(false); break;
            }
        });
        Assert.Equal(ErrorCode.FileNotFoundOrAlreadyAttached, error.Code);
    }
}
