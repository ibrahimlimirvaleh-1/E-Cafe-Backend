namespace ECafe.Application.Services.TablePanoramas;

public sealed record TablePanoramaValidatedImage(int FileId, string Token, long Size, string Extension, int Width, int Height);
