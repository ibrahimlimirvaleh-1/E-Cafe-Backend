using System.Security.Cryptography;
using System.Text;
using ECafe.Application.Services.RestaurantContract.Concrete;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Xunit;

namespace ECafe.Tests;

public sealed class ContractPdfOfficialReadTests
{
    internal const string LegacySingle = "v3-legacy-single.pdf";
    private const string LegacyWide = "v3-legacy-wide-header.pdf";
    private const string LegacyApproved = "v3-legacy-approved-long.pdf";
    private const string NewLogoRgbSha256 = "A8E4E2C654CF22E87AD683054168FB96AE156E07C67C3052AAD5F807401E097C";
    private static readonly DateTime ApprovalAt = new(2026, 10, 6, 8, 40, 23, DateTimeKind.Utc);

    [Theory]
    [InlineData(LegacySingle, false)]
    [InlineData(LegacyWide, false)]
    [InlineData(LegacyApproved, true)]
    public void OfficialReadReplacesOnlyKnownLogoResourceOnEveryPage(string fixture, bool longContract)
    {
        var original = ReadFixture(fixture);
        var originalHash = SHA256.HashData(original);
        var number = ContractDocumentGeneratorTests.V3Contract(longContract).ContractNumber;
        var generator = new ContractDocumentGenerator();
        var branded = generator.PrepareOfficialRead(original, number, null);
        Assert.NotSame(original, branded);
        Assert.Equal(originalHash, SHA256.HashData(original));
        using var before = PdfReader.Open(new MemoryStream(original), PdfDocumentOpenMode.Import);
        using var after = PdfReader.Open(new MemoryStream(branded), PdfDocumentOpenMode.Import);
        Assert.Equal(before.Info.Title, after.Info.Title);
        Assert.Equal(before.Info.ModificationDate, after.Info.ModificationDate);
        Assert.Equal(before.PageCount, after.PageCount);
        for (var index = 0; index < before.PageCount; index++)
        {
            Assert.Equal(ContentStreams(before.Pages[index]), ContentStreams(after.Pages[index]));
            Assert.Equal(before.Pages[index].MediaBox, after.Pages[index].MediaBox);
        }
        AssertCurrentLogo(branded, before.PageCount);
        Assert.Same(branded, generator.PrepareOfficialRead(branded, number, null));
        var proof = Environment.GetEnvironmentVariable("ECAFE_OFFICIAL_LOGO_PROOF_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(proof))
            File.WriteAllBytes(Path.Combine(proof, "official-" + fixture), branded);
    }

    [Theory]
    [InlineData("encrypted")]
    [InlineData("restricted")]
    [InlineData("signature-field")]
    [InlineData("certification-marker")]
    [InlineData("signature-dictionary")]
    public void OfficialReadNeverRewritesProtectedDocumentsEvenWhenApprovalExists(string protection)
    {
        var original = ReadFixture(LegacySingle);
        using var pdf = PdfReader.Open(new MemoryStream(original), PdfDocumentOpenMode.Modify);
        switch (protection)
        {
            case "encrypted":
                pdf.SecuritySettings.UserPassword = "local-synthetic-reader";
                break;
            case "restricted":
                pdf.SecuritySettings.OwnerPassword = "local-synthetic-owner";
                pdf.SecuritySettings.PermitModifyDocument = false;
                break;
            case "signature-field":
                pdf.Internals.Catalog.Elements["/AcroForm"] = new PdfDictionary(pdf);
                break;
            case "certification-marker":
                pdf.Internals.Catalog.Elements["/Perms"] = new PdfDictionary(pdf);
                break;
            case "signature-dictionary":
                var marker = new PdfDictionary(pdf);
                marker.Elements.SetName("/Type", "/Sig");
                marker.Elements["/ByteRange"] = new PdfArray(pdf);
                pdf.Internals.Catalog.Elements["/SyntheticSignatureMarker"] = marker;
                break;
        }
        using var buffer = new MemoryStream();
        pdf.Save(buffer, false);
        var protectedBytes = buffer.ToArray();
        var number = ContractDocumentGeneratorTests.V3Contract(false).ContractNumber;
        var generator = new ContractDocumentGenerator();
        Assert.Same(protectedBytes, generator.PrepareOfficialRead(protectedBytes, number, ApprovalAt));
        Assert.Same(protectedBytes, generator.CreateOwnerApprovedCopy(protectedBytes, number, ApprovalAt));
    }

    [Fact]
    public void OfficialReadLeavesCurrentMalformedAndUnrecognizedDocumentsAlone()
    {
        var number = ContractDocumentGeneratorTests.V3Contract(false).ContractNumber;
        var generator = new ContractDocumentGenerator();
        var current = generator.Generate(ContractDocumentGeneratorTests.V3Contract(false)).Bytes;
        Assert.Same(current, generator.PrepareOfficialRead(current, number, null));
        var malformed = "%PDF-1.7\nnot a complete document"u8.ToArray();
        Assert.Same(malformed, generator.PrepareOfficialRead(malformed, number, ApprovalAt));
        var legacy = ReadFixture(LegacySingle);
        Assert.Same(legacy, generator.PrepareOfficialRead(legacy, "another contract", ApprovalAt));

        using var pdf = PdfReader.Open(new MemoryStream(legacy), PdfDocumentOpenMode.Modify);
        var content = pdf.Pages[0].Contents.Elements.GetDictionary(0)!;
        var commands = Encoding.Latin1.GetString(content.Stream!.UnfilteredValue);
        const string placement = "51.0236 790.8661 cm";
        Assert.Contains(placement, commands);
        content.Elements.Remove("/Filter");
        content.Stream.Value = Encoding.Latin1.GetBytes(commands.Replace(placement, "51.0236 740.8661 cm", StringComparison.Ordinal));
        using var buffer = new MemoryStream();
        pdf.Save(buffer, false);
        var moved = buffer.ToArray();
        Assert.Same(moved, generator.PrepareOfficialRead(moved, number, null));
    }

    [Fact]
    public void OptionalLogoParserFailureDoesNotRemoveTheExistingApprovalBehavior()
    {
        using var pdf = PdfReader.Open(new MemoryStream(ReadFixture(LegacySingle)), PdfDocumentOpenMode.Modify);
        var image = pdf.Pages[0].Resources.Elements.GetDictionary("/XObject")!.Elements.GetDictionary("/I0")!;
        image.Stream!.Value = [0xff, 0xff, 0xff, 0xff];
        using var buffer = new MemoryStream();
        pdf.Save(buffer, false);
        var unreadableIcon = buffer.ToArray();
        var number = ContractDocumentGeneratorTests.V3Contract(false).ContractNumber;
        var generator = new ContractDocumentGenerator();

        Assert.Same(unreadableIcon, generator.PrepareOfficialRead(unreadableIcon, number, null));
        var stamped = generator.PrepareOfficialRead(unreadableIcon, number, ApprovalAt);
        Assert.NotSame(unreadableIcon, stamped);
        using var proof = PdfReader.Open(new MemoryStream(stamped), PdfDocumentOpenMode.Import);
        Assert.True(proof.Pages[0].Contents.Elements.Count > 1);
    }

    [Fact]
    public async Task ConcurrentOfficialReadsUseTheSameStoredBytesWithoutMutatingThem()
    {
        var original = ReadFixture(LegacySingle);
        var originalHash = SHA256.HashData(original);
        var number = ContractDocumentGeneratorTests.V3Contract(false).ContractNumber;
        var generator = new ContractDocumentGenerator();
        var copies = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => Task.Run(() => generator.PrepareOfficialRead(original, number, ApprovalAt))));
        foreach (var copy in copies)
        {
            AssertCurrentLogo(copy, 1);
            AssertSamePageContent(copies[0], copy);
        }
        Assert.Equal(originalHash, SHA256.HashData(original));
    }

    /// <summary>Eyni fayldan hazırlanan cavablardakı ştamp, mətn və rəsm əmrlərini müqayisə edir.</summary>
    internal static void AssertSamePageContent(byte[] expected, byte[] actual)
    {
        using var left = PdfReader.Open(new MemoryStream(expected), PdfDocumentOpenMode.Import);
        using var right = PdfReader.Open(new MemoryStream(actual), PdfDocumentOpenMode.Import);
        Assert.Equal(left.Info.Title, right.Info.Title);
        Assert.Equal(left.Info.ModificationDate, right.Info.ModificationDate);
        Assert.Equal(left.PageCount, right.PageCount);
        for (var index = 0; index < left.PageCount; index++)
            Assert.Equal(ContentStreams(left.Pages[index]), ContentStreams(right.Pages[index]));
    }

    /// <summary>Yalnız test layihəsinin sintetik müqavilə faylını oxuyur.</summary>
    internal static byte[] ReadFixture(string fileName)
        => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ContractDocuments", fileName));

    /// <summary>Hər səhifədə rəsmi ECafe loqosunun dəqiq RGB məzmununu təsdiqləyir.</summary>
    internal static void AssertCurrentLogo(byte[] data, int pages)
    {
        using var pdf = PdfReader.Open(new MemoryStream(data), PdfDocumentOpenMode.Import);
        Assert.Equal(pages, pdf.PageCount);
        foreach (var page in pdf.Pages)
        {
            var xObjects = page.Elements.GetDictionary("/Resources")!.Elements.GetDictionary("/XObject")!;
            var image = xObjects.Elements.GetDictionary(Assert.Single(xObjects.Elements.Keys))!;
            Assert.Equal(NewLogoRgbSha256, Convert.ToHexString(SHA256.HashData(image.Stream!.UnfilteredValue)));
        }
    }

    /// <summary>PDF-in yazı və rəsm əmrlərini açılmış axınlara görə müqayisə etməyə hazırlayır.</summary>
    private static string[] ContentStreams(PdfPage page)
        => Enumerable.Range(0, page.Contents.Elements.Count).Select(index => Convert.ToHexString(SHA256.HashData(
            page.Contents.Elements.GetDictionary(index)!.Stream!.UnfilteredValue))).ToArray();
}
