namespace ECafe.Application.Services.ImageProcessing.Abstract;

public sealed record FloorPlanRaster(byte[] Bytes, string ContentType, int Width, int Height);
