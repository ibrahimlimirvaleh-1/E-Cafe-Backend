using System.Text.Json.Serialization;

namespace ECafe.Application.DTOs.TablePanorama;

public sealed record TablePanoramaSaveRequest([property: JsonRequired] Guid RequestId, [property: JsonRequired] int ExpectedVersion, [property: JsonRequired] int ImageFileId);
