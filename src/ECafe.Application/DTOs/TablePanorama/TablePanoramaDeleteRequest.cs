using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.TablePanorama;

public sealed record TablePanoramaDeleteRequest([property: JsonRequired] Guid RequestId, [property: JsonRequired] int ExpectedVersion);
