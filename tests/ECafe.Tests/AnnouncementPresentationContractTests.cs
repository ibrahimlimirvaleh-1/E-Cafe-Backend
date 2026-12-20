using System.Text.Json;
using System.Text.Json.Nodes;
using ECafe.Application.DTOs.ProductAnnouncements;
using Xunit;

namespace ECafe.Tests;

public sealed class AnnouncementPresentationContractTests
{
    [Fact]
    public void OmittedNullAndValueAreDistinctAndPresenceFlagsNeverBecomeJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var json = JsonNode.Parse("""
            {"destination":"CustomerOrders","roleIds":[5],"texts":[{"language":"az","title":"Title","body":"Body"}],"expiresAtUtc":null}
            """)!;
        var missing = json.Deserialize<AnnouncementWriteRequest>(options)!;
        Assert.False(missing.HasImageFileId);
        Assert.False(missing.Texts[0].HasButtonLabel);
        json["imageFileId"] = null;
        json["texts"]![0]!["buttonLabel"] = null;
        var clear = json.Deserialize<AnnouncementWriteRequest>(options)!;
        Assert.True(clear.HasImageFileId);
        Assert.Null(clear.ImageFileId);
        Assert.True(clear.Texts[0].HasButtonLabel);
        Assert.Null(clear.Texts[0].ButtonLabel);
        json["imageFileId"] = 42;
        json["texts"]![0]!["buttonLabel"] = "Open reviews";
        var value = json.Deserialize<AnnouncementWriteRequest>(options)!;
        Assert.Equal(42, value.ImageFileId);
        Assert.Equal("Open reviews", value.Texts[0].ButtonLabel);
        var serialized = JsonSerializer.Serialize(value, options);
        Assert.DoesNotContain("hasImageFileId", serialized);
        Assert.DoesNotContain("hasButtonLabel", serialized);
        Assert.Contains("imageFileId", serialized);
        Assert.Contains("buttonLabel", serialized);
    }
}
