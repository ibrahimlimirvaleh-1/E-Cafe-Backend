using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ECafe.AlertRelay;

public static class SentryWebhook
{
    /// <summary>HMAC xam body uzerinden sabit vaxtli muqayise edilir; JSON tekrar serialize edilmir.</summary>
    public static bool Verify(ReadOnlySpan<byte> body, string signature, string secret)
    {
        if (!Regex.IsMatch(signature, @"\A[0-9a-f]{64}\z")) return false;
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body);
        return CryptographicOperations.FixedTimeEquals(expected, Convert.FromHexString(signature));
    }

    /// <summary>Yalniz dogru layihenin teze Production error/fatal hadiselerini secir; serbest metn saxlanmir.</summary>
    public static AlertEvent? Parse(ReadOnlyMemory<byte> body, RelaySettings settings, DateTimeOffset now)
    {
        using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 32 });
        var root = doc.RootElement;
        if (Text(root, "action") != "triggered") return null;
        var entry = root.GetProperty("data").GetProperty("event");
        var project = entry.GetProperty("project");
        var projectId = project.ValueKind == JsonValueKind.Number ? project.GetRawText() : project.GetString();
        var issue = Text(entry, "issue_id");
        var eventId = Text(entry, "event_id");
        var level = Text(entry, "level");
        if (projectId != settings.ProjectId || level is not ("error" or "fatal")) return null;
        if (!Regex.IsMatch(issue, @"\A[1-9][0-9]{0,19}\z") || !Regex.IsMatch(eventId, @"\A[0-9a-f]{32}\z"))
            throw new JsonException("Invalid alert identifiers.");
        var environment = Text(entry, "environment");
        if (entry.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array)
        {
            foreach (var tag in tags.EnumerateArray())
            {
                if (tag.ValueKind != JsonValueKind.Array || tag.GetArrayLength() != 2
                    || tag[0].ValueKind != JsonValueKind.String || tag[1].ValueKind != JsonValueKind.String
                    || tag[0].GetString() != "environment") continue;
                var tagged = tag[1].GetString();
                if (environment.Length > 0 && environment != tagged) return null;
                environment = tagged ?? "";
            }
        }
        if (environment != settings.Environment) return null;
        // Header timestamp imzaya daxil deyil; replay serhedi imzali event vaxtindan hesablanir.
        DateTimeOffset timestamp;
        if (entry.TryGetProperty("timestamp", out var value) && value.TryGetDouble(out var seconds)
            && double.IsFinite(seconds) && seconds is >= 0 and < 253402300799)
            timestamp = DateTimeOffset.FromUnixTimeMilliseconds((long)(seconds * 1000));
        else if (!DateTimeOffset.TryParse(Text(entry, "datetime"), CultureInfo.InvariantCulture,
                     DateTimeStyles.AssumeUniversal, out timestamp)) throw new JsonException("Missing event time.");
        if (now - timestamp > TimeSpan.FromMinutes(15) || timestamp - now > TimeSpan.FromMinutes(2)) return null;
        return new(settings.ProjectId, issue, eventId, level);
    }

    /// <summary>Yox ve ya qeyri-metn JSON saheleri avtomatik serbest string-e cevrilmir.</summary>
    private static string Text(JsonElement parent, string name)
        => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}
