using ECafe.Domain.Enums;

namespace ECafe.Domain.Entities;

public sealed class OrderStockReservation
{
    public long Id { get; set; }
    public int RestaurantId { get; set; }
    public int OrderId { get; set; }
    public int OrderItemId { get; set; }
    public int ItemId { get; set; }
    public int OrderItemQuantity { get; set; }
    public int InventoryItemId { get; set; }
    public int UnitId { get; set; }
    public decimal Quantity { get; set; }
    public decimal ReleasedQuantity { get; set; }
    public OrderStockReservationState State { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}
