namespace ECafe.Domain.Entities;

public sealed class FloorPlanImage
{
    public int RestaurantId { get; set; }
    public byte[] Raster { get; set; } = [];
    public string ContentType { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
}
