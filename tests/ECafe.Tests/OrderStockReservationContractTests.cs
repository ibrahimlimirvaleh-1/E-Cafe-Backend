using AutoMapper;
using ECafe.Application.DTOs.InventoryItem;
using ECafe.Application.Mappings;
using ECafe.Application.Services.Localization;
using ECafe.Domain.Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ECafe.Tests;

public sealed class OrderStockReservationContractTests
{
    [Theory]
    [InlineData("az", "Fiziki qalıq", "Ayrılmış", "Sərbəst qalıq")]
    [InlineData("en", "Physical stock", "Reserved", "Available stock")]
    [InlineData("ru", "Физический остаток", "Зарезервировано", "Доступный остаток")]
    public void BackendCatalogIncludesTheFrontendStockReservationHandoff(string language, string physical, string reserved, string available)
    {
        var messages = new TranslationBootstrap().Snapshot.ForLanguage(language).Messages;
        Assert.Equal(physical, messages["ui.stockReservation.physical"]);
        Assert.Equal(reserved, messages["ui.stockReservation.reserved"]);
        Assert.Equal(available, messages["ui.stockReservation.available"]);
        Assert.Equal(14, messages.Keys.Count(key => key.StartsWith("ui.stockReservation.", StringComparison.Ordinal)));
        Assert.Contains("{{quantity}}", messages["ui.stockReservation.maxDecrease"]);
        Assert.Contains("{{unit}}", messages["ui.stockReservation.maxDecrease"]);
        Assert.False(string.IsNullOrWhiteSpace(messages["api.error.InventoryStockReserved"]));
    }

    [Theory]
    [InlineData(10, 0, 10)]
    [InlineData(10, 2, 8)]
    [InlineData(10, 10, 0)]
    [InlineData(0, 0, 0)]
    public void InventoryMappingKeepsPhysicalReservedAndAvailableStockDistinct(int physical, int reserved, int available)
    {
        var mapper = new MapperConfiguration(config => config.AddProfile<InventoryItemProfile>(), NullLoggerFactory.Instance).CreateMapper();
        var item = new InventoryItem { Id = 1, Name = "Flour", UnitId = 1, Unit = new Unit { Id = 1, Name = "kg", Code = "kg" },
            QuantityOnHand = physical, QuantityReserved = reserved, LowStockThreshold = 9, IsActive = true };
        mapper.Map(new UpdateInventoryItemRequest { Name = "Flour", UnitId = 1, IsActive = true, LowStockThreshold = 9 }, item);
        var response = mapper.Map<InventoryItemDto>(item);
        Assert.Equal(physical, response.QuantityOnHand);
        Assert.Equal(reserved, response.QuantityReserved);
        Assert.Equal(available, response.QuantityAvailable);
        Assert.Equal(physical <= 9, response.IsLowStock);
    }
}
