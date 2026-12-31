using System.Text;
using ECafe.Application.DTOs.Packages;
using ECafe.Application.DTOs.RestaurantContract;
using ECafe.Application.Services.RestaurantContract.Concrete;
using ECafe.Domain.Policies;
using PdfSharp.Pdf.IO;
using Xunit;

namespace ECafe.Tests;

public sealed class ContractDocumentGeneratorTests
{
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void V3ContractWithAllModulesAndAddOnsFitsA4(bool longFields, int maximumPages)
    {
        var data = V3Contract(longFields);
        var generator = new ContractDocumentGenerator();
        var generated = generator.Generate(data);
        var directory = Environment.GetEnvironmentVariable("ECAFE_CONTRACT_PREVIEW_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(directory))
            System.IO.File.WriteAllBytes(Path.Combine(directory, longFields ? "contract-v3-long.pdf" : "contract-v3.pdf"), generated.Bytes);

        using var pdf = PdfReader.Open(new MemoryStream(generated.Bytes), PdfDocumentOpenMode.Import);
        Assert.InRange(pdf.PageCount, 1, maximumPages);
        var stamped = generator.CreateOwnerApprovedCopy(generated.Bytes, data.ContractNumber, new DateTime(2026, 10, 6, 8, 40, 23, DateTimeKind.Utc));
        Assert.False(stamped.SequenceEqual(generated.Bytes));
        Assert.Same(generated.Bytes, generator.CreateOwnerApprovedCopy(generated.Bytes, "other-contract", DateTime.UtcNow));
        using var stampedPdf = PdfReader.Open(new MemoryStream(stamped), PdfDocumentOpenMode.Import);
        Assert.Equal(pdf.PageCount, stampedPdf.PageCount);
        if (longFields && !string.IsNullOrWhiteSpace(directory))
            System.IO.File.WriteAllBytes(Path.Combine(directory, "contract-v3-long-approved.pdf"), stamped);
        for (var index = 0; index < pdf.PageCount; index++)
        {
            Assert.InRange(pdf.Pages[index].Width.Point, 594, 596);
            Assert.InRange(pdf.Pages[index].Height.Point, 841, 843);
        }
    }

    [Fact]
    public void GeneratesBrandedPdfWithAzerbaijaniTextAndLongFields()
    {
        var data = new RestaurantContractDocumentData
        {
            ContractNumber = "EC-2026-00025-00002",
            RestaurantName = "Dolce Vita Port Bakı",
            LegalName = "Bakı Restoran Xidmətləri və İctimai İaşə Məhdud Məsuliyyətli Cəmiyyəti",
            BranchName = "Dolce Vita Port Bakı - Neftçilər prospekti filialı",
            Location = "Port Baku, Neftçilər prospekti 153, Nəsimi rayonu, Bakı, Azərbaycan",
            Phone = "+994 50 123 45 67",
            Email = "info@example.az",
            StartDate = new DateTime(2026, 10, 5),
            EndDate = new DateTime(2027, 10, 5),
            Amount = 12000.50m,
            CommissionPercent = 12.5m,
            StaffSettlementPeriod = 14,
            PaymentPolicyId = 1
        };

        var generated = new ContractDocumentGenerator().Generate(data);

        Assert.Equal("EC-2026-00025-00002.pdf", generated.FileName);
        Assert.Equal("application/pdf", generated.ContentType);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(generated.Bytes, 0, 5));
        Assert.True(generated.Bytes.Length > 10_000);
        using var pdf = PdfReader.Open(new MemoryStream(generated.Bytes), PdfDocumentOpenMode.Import);
        Assert.InRange(pdf.PageCount, 1, 2);

        var previewPath = Environment.GetEnvironmentVariable("ECAFE_CONTRACT_PREVIEW_PATH");
        if (!string.IsNullOrWhiteSpace(previewPath))
            System.IO.File.WriteAllBytes(previewPath, generated.Bytes);
    }

    [Fact]
    public void OptionalFieldsDoNotPreventPdfGeneration()
    {
        var generated = new ContractDocumentGenerator().Generate(new RestaurantContractDocumentData
        {
            ContractNumber = "EC-2026-1",
            RestaurantName = "Test",
            LegalName = "Test",
            BranchName = "Test",
            Location = "Bakı",
            Phone = "+994 12 000 00 00",
            StartDate = new DateTime(2026, 10, 5),
            Amount = 0,
            PaymentPolicyId = 1
        });

        using var pdf = PdfReader.Open(new MemoryStream(generated.Bytes), PdfDocumentOpenMode.Import);
        Assert.Equal(1, pdf.PageCount);
    }

    /// <summary>Paket, əlavələr və sahə sərhədlərinə yaxın sintetik hüquqi və filial məlumatları ilə V3 sənədini qurur.</summary>
    internal static RestaurantContractDocumentData V3Contract(bool longFields) => new()
    {
        ContractNumber = longFields ? "EC-2026-00999-00002" : "EC-2026-00999-00001",
        RestaurantName = longFields ? NearLimit("Xəzər sahilində sınaq restoranı", 50) : "Sahil Sınaq Restoranı",
        LegalName = longFields ? NearLimit("Sınaq Restoran Xidmətləri və İctimai İaşə Məhdud Məsuliyyətli Cəmiyyəti", 200) : "Sahil Sınaq Xidmətləri MMC",
        BranchName = longFields ? NearLimit("Dənizkənarı ticarət mərkəzinin ailəvi restoran filialı", 100) : "Dənizkənarı filial",
        Location = longFields ? NearLimit("Sınaq küçəsi, bina 120, ikinci mərtəbə\nMərkəzi prospektin şərq girişi\n", 200) : "Sınaq küçəsi 120, Bakı",
        Phone = longFields ? "+994 12 000 00 00, +994 50 000 00 00, daxili 105" : "+994 12 000 00 00",
        Email = longFields ? "rezervasiya.ve.restoran.xidmetleri@denizkenari-filialin-sinaq-muverreqe-unvani.example.test" : "sahil@example.test",
        StartDate = new DateTime(2026, 10, 5),
        EndDate = new DateTime(2027, 10, 5),
        Amount = 12000.50m,
        Package = new(10, 20, 3, longFields
            ? NearLimit("Restoran sifarişləri, mətbəx və satış hesabatları üçün sınaq paketi", PackageModulePolicy.NameMaxLength)
            : "Restoran Sınaq Paketi", ["orders", "kitchen", "reports"]),
        FloorPlanIncluded = true,
        PanoramaAgreed = true,
        CommissionPercent = 12.5m,
        StaffSettlementPeriod = 14,
        PaymentPolicyId = 1
    };

    /// <summary>Uzun sınaq mətni üçün sahə limitini aşmadan sözləri təkrarlayır.</summary>
    private static string NearLimit(string text, int limit)
        => string.Concat(Enumerable.Repeat(text + " ", (limit / text.Length) + 1))[..limit].TrimEnd();
}
