namespace ECafe.Domain.Entities;

public sealed class TablePanorama
{
    public int TableId { get; set; }
    public Table Table { get; set; } = null!;
    public int? FileId { get; set; }
    public File? File { get; set; }
    public int Version { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
}
