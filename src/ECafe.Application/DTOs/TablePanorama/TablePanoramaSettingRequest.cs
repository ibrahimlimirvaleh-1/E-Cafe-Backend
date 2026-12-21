using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.TablePanorama;

public sealed record TablePanoramaSettingRequest([property: JsonRequired] Guid RequestId, [property: JsonRequired] int ExpectedVersion, [property: JsonRequired] bool Enabled);
