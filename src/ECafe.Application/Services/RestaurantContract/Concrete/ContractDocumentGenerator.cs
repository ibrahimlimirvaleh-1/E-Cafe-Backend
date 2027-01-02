using System.Globalization;
using ECafe.Application.DTOs.RestaurantContract;
using ECafe.Application.Services.RestaurantContract.Abstract;
using ECafe.Domain.Enums;
using ECafe.Domain.Constants;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using PdfTable = MigraDoc.DocumentObjectModel.Tables.Table;

namespace ECafe.Application.Services.RestaurantContract.Concrete;

public sealed class ContractDocumentGenerator : IContractDocumentGenerator
{
    public const string ContentType = "application/pdf";

    private static readonly CultureInfo Azerbaijani = CultureInfo.GetCultureInfo("az-AZ");
    private static readonly object FontRegistrationLock = new();
    private static readonly byte[] Logo = LoadResource("ecafe-icon.png");
    private static readonly Color Ink = Color.FromRgb(26, 28, 30);
    private static readonly Color Muted = Color.FromRgb(72, 76, 81);
    private static readonly Color Border = Color.FromRgb(183, 188, 193);
    private static readonly Color Surface = Color.FromRgb(244, 245, 246);

    public GeneratedContractDocument Generate(RestaurantContractDocumentData data)
    {
        EnsureFontsRegistered();
        var document = BuildDocument(data);
        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();

        using var stream = new MemoryStream();
        renderer.PdfDocument.Save(stream, false);
        return new GeneratedContractDocument
        {
            FileName = $"{data.ContractNumber}.pdf",
            ContentType = ContentType,
            Bytes = stream.ToArray()
        };
    }

    /// <summary>Yalnız sistemin A4 müqaviləsindəki boş başlıq sahəsinə təsdiq nişanı çəkir; orijinal baytları saxlayır.</summary>
    public byte[] CreateOwnerApprovedCopy(byte[] original, string contractNumber, DateTime approvedAtUtc)
        => RenderExistingDocument(original, contractNumber, approvedAtUtc, refreshLogo: false);

    /// <summary>Rəsmi baxış və endirmə üçün yalnız tanınmış köhnə loqonu və bağlı sahibkar ştampını yaddaşda tətbiq edir.</summary>
    public byte[] PrepareOfficialRead(byte[] original, string contractNumber, DateTime? approvedAtUtc)
        => RenderExistingDocument(original, contractNumber, approvedAtUtc, refreshLogo: true);

    /// <summary>Qorunan sənədi dəyişmir; uyğun sənədi şərtləri yaratmadan açır və yalnız cavab baytlarını yazır.</summary>
    private static byte[] RenderExistingDocument(byte[] original, string contractNumber, DateTime? approvedAtUtc, bool refreshLogo)
    {
        if (!ContractPdfReadSafety.CanInspect(original))
            return original;
        using var source = new MemoryStream(original, writable: false);
        try
        {
            using var pdf = ContractPdfReadSafety.OpenUnsigned(source, DocumentTitle(contractNumber));
            if (pdf is null)
                return original;
            var modified = refreshLogo && LegacyContractLogo.TryReplace(pdf, Logo);
            if (approvedAtUtc.HasValue && ContractPdfReadSafety.IsA4Portrait(pdf.Pages[0]))
            {
                AddApprovalStamp(pdf.Pages[0], contractNumber, approvedAtUtc.Value);
                modified = true;
            }
            if (!modified)
                return original;

            PreserveStoredDocumentMetadata(pdf, original);
            using var output = new MemoryStream();
            pdf.Save(output, false);
            return output.ToArray();
        }
        catch (Exception error) when (ContractPdfReadSafety.IsUnsupportedPdfError(error))
        {
            return original;
        }
    }

    /// <summary>PDFsharp-ın oxuma zamanı dəyişdirdiyi sənədin tarixi metadata-sını bərpa edir.</summary>
    private static void PreserveStoredDocumentMetadata(PdfDocument pdf, byte[] original)
    {
        using var input = new MemoryStream(original, writable: false);
        using var stored = PdfReader.Open(input, PdfDocumentOpenMode.Import);
        if (stored.Info.Elements["/ModDate"] is { } modificationDate)
            pdf.Info.Elements["/ModDate"] = modificationDate.Clone();
        else
            pdf.Info.Elements.Remove("/ModDate");
    }

    /// <summary>Saxlanmış sahibkar təsdiqinin vaxtını və nömrəsini mövcud başlıq sahəsində göstərir.</summary>
    private static void AddApprovalStamp(PdfPage page, string contractNumber, DateTime approvedAtUtc)
    {
        EnsureFontsRegistered();
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(approvedAtUtc, DateTimeKind.Utc),
            TimeZoneInfo.FindSystemTimeZoneById(RestaurantDefaults.TimeZone));
        using (var graphics = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append))
        {
            const double width = 219;
            const double top = 22;
            var left = page.Width.Point - Unit.FromCentimeter(1.8).Point - width;
            var ink = new XSolidBrush(ToDrawingColor(Ink));
            var border = new XPen(ToDrawingColor(Border), 0.65);
            graphics.DrawRectangle(border, left, top, width, 43);
            var heading = new XFont(EmbeddedNotoFontResolver.FamilyName, 9, XFontStyleEx.Bold);
            var detail = new XFont(EmbeddedNotoFontResolver.FamilyName, 8.5);
            graphics.DrawString("E-Cafe · Sahibkar tərəfindən təsdiqlənib", heading, ink,
                new XRect(left + 8, top + 5, width - 16, 11), XStringFormats.TopLeft);
            graphics.DrawString($"Müqavilə № {contractNumber}", detail, ink,
                new XRect(left + 8, top + 17, width - 16, 11), XStringFormats.TopLeft);
            graphics.DrawString($"{local.ToString("dd.MM.yyyy HH:mm:ss", Azerbaijani)} (Bakı vaxtı)", detail, ink,
                new XRect(left + 8, top + 28, width - 16, 11), XStringFormats.TopLeft);
        }
    }

    /// <summary>Sənəd və PDF rəsminin rəng palitrasını eyni saxlayır.</summary>
    private static XColor ToDrawingColor(Color color) => XColor.FromArgb((int)color.R, (int)color.G, (int)color.B);

    /// <summary>A4-də müqavilə məlumatlarını yığcam yerləşdirir və cari təsdiq mətnini saxlayır.</summary>
    private static Document BuildDocument(RestaurantContractDocumentData data)
    {
        var document = new Document();
        document.Info.Title = DocumentTitle(data.ContractNumber);
        document.Info.Author = "E-Cafe";

        var normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = EmbeddedNotoFontResolver.FamilyName;
        normal.Font.Size = 10;
        normal.Font.Color = Ink;
        normal.ParagraphFormat.SpaceAfter = Unit.FromPoint(0);

        var section = document.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.LeftMargin = Unit.FromCentimeter(1.8);
        section.PageSetup.RightMargin = Unit.FromCentimeter(1.8);
        section.PageSetup.TopMargin = Unit.FromCentimeter(2.7);
        section.PageSetup.BottomMargin = Unit.FromCentimeter(2.1);
        section.PageSetup.HeaderDistance = Unit.FromCentimeter(0.9);
        section.PageSetup.FooterDistance = Unit.FromCentimeter(0.9);

        AddHeader(section);
        AddFooter(section, data.ContractNumber);
        AddTitle(section, data);

        AddSectionHeading(section, "01", "Tərəflər və restoran məlumatları");
        var parties = CreateDetailsTable(section);
        AddDetail(parties, "Platforma", "E-Cafe");
        AddDetail(parties, "Restoran", data.RestaurantName);
        AddDetail(parties, "Hüquqi ad", data.LegalName);
        AddDetail(parties, "Filial", data.BranchName);
        AddDetail(parties, "Ünvan", data.Location);
        AddDetail(parties, "Telefon", data.Phone);
        AddDetail(parties, "E-poçt", Display(data.Email));

        AddSectionHeading(section, "02", "Müqavilə şərtləri");
        var terms = CreateDetailsTable(section);
        AddDetail(terms, "Başlama tarixi", FormatDate(data.StartDate), emphasize: true);
        AddDetail(terms, "Bitmə tarixi", FormatDate(data.EndDate), emphasize: true);
        if (data.Pricing is { } pricing)
        {
            AddDetail(terms, "Paket haqqı", $"{FormatAmount(pricing.PackageFee)} ({FormatAmount(pricing.MonthlyPrice)}/ay)");
            if (pricing.PanoramaCaptureFee > 0)
                AddDetail(terms, "360° çəkiliş (birdəfəlik)", FormatAmount(pricing.PanoramaCaptureFee));
        }
        AddDetail(terms, "Müqavilə məbləği", FormatAmount(data.Amount), emphasize: true);
        if (data.Package is { } package)
        {
            AddDetail(terms, "Paket", $"{package.Name} (v{package.Version})");
            AddDetail(terms, "Baza imkanları", "Profil, rəqəmsal menyu, iş saatları, rezervasiya paneli");
            AddDetail(terms, "Modullar", package.Modules.Length == 0 ? "-" : string.Join(", ", package.Modules.Select(PackageModuleLabel)));
            if (data.FloorPlanIncluded)
                AddDetail(terms, "Zal planı", "Müqaviləyə daxildir");
            if (data.PanoramaAgreed)
                AddDetail(terms, "360°", "Fərdi təklif razılaşdırılıb; ayrıca aktivləşdirilir");
        }
        AddDetail(terms, "Komissiya", data.CommissionPercent.HasValue
            ? $"{data.CommissionPercent.Value.ToString("0.##", Azerbaijani)}%" : "—");
        AddDetail(terms, "Personal hesablaşması", data.StaffSettlementPeriod.HasValue
            ? $"Hər {data.StaffSettlementPeriod.Value} gündən bir" : "—");
        AddDetail(terms, "Ödəniş siyasəti", data.PaymentPolicyId == (int)ContractPaymentPolicy.OnlineOnly
            ? "Yalnız onlayn ödəniş" : $"Kod: {data.PaymentPolicyId}");

        AddSectionHeading(section, "03", "Təsdiq");
        var note = section.AddParagraph();
        note.Format.KeepTogether = true;
        note.Format.Font.Color = Muted;
        note.AddText("Bu sənəd sistem tərəfindən avtomatik yaradılıb. Restoran sahibi sənədi oxuyub " +
            "təsdiq etdikdən sonra platforma admini müqaviləni aktivləşdirir.");

        return document;
    }

    /// <summary>PDF nüsxəsinin eyni müqaviləyə aid olduğunu yoxlamaq üçün sabit sənəd başlığı qurur.</summary>
    private static string DocumentTitle(string contractNumber)
        => $"E-Cafe restoran müqaviləsi - {contractNumber}";

    /// <summary>Səhifənin yuxarısında kiçik brendi sənəd məzmunundan neytral xəttlə ayırır.</summary>
    private static void AddHeader(Section section)
    {
        var header = section.Headers.Primary;
        var table = header.AddTable();
        table.AddColumn(Unit.FromCentimeter(1.25));
        table.AddColumn(Unit.FromCentimeter(15.55));
        var row = table.AddRow();
        row.VerticalAlignment = VerticalAlignment.Center;
        var image = row.Cells[0].AddImage("base64:" + Convert.ToBase64String(Logo));
        image.Width = Unit.FromCentimeter(0.9);
        image.LockAspectRatio = true;

        var brand = row.Cells[1].AddParagraph("E-Cafe");
        brand.Format.Font.Size = 12;
        brand.Format.Font.Bold = true;
        brand.Format.Font.Color = Ink;

        var rule = header.AddParagraph();
        rule.Format.SpaceBefore = Unit.FromPoint(5);
        rule.Format.Borders.Bottom.Width = Unit.FromPoint(0.6);
        rule.Format.Borders.Bottom.Color = Border;
    }

    /// <summary>Müqavilə nömrəsini və cari səhifənin ümumi səhifə sayına nisbətini hər səhifədə göstərir.</summary>
    private static void AddFooter(Section section, string contractNumber)
    {
        var footer = section.Footers.Primary.AddParagraph();
        footer.Format.Borders.Top.Width = Unit.FromPoint(0.5);
        footer.Format.Borders.Top.Color = Border;
        footer.Format.SpaceBefore = Unit.FromPoint(6);
        footer.Format.Font.Size = 8;
        footer.Format.Font.Color = Muted;
        footer.Format.AddTabStop(Unit.FromCentimeter(16.8), TabAlignment.Right);
        footer.AddText($"E-Cafe  ·  {contractNumber}");
        footer.AddTab();
        footer.AddText("Səhifə ");
        footer.AddPageField();
        footer.AddText(" / ");
        footer.AddNumPagesField();
    }

    /// <summary>Sənədin ilk səhifəsində başlığı və müqavilə nömrəsini yığcam qruplaşdırır.</summary>
    private static void AddTitle(Section section, RestaurantContractDocumentData data)
    {
        var eyebrow = section.AddParagraph("RESTORAN XİDMƏTLƏRİ");
        eyebrow.Format.Font.Size = 8;
        eyebrow.Format.Font.Bold = true;
        eyebrow.Format.Font.Color = Muted;
        eyebrow.Format.SpaceAfter = Unit.FromPoint(5);

        var title = section.AddParagraph("Müqavilə");
        title.Format.Font.Size = 23;
        title.Format.Font.Bold = true;
        title.Format.Font.Color = Ink;
        title.Format.SpaceAfter = Unit.FromPoint(6);

        var number = section.AddParagraph();
        number.Format.SpaceAfter = Unit.FromPoint(11);
        number.AddFormattedText("Müqavilə №  ").Font.Color = Muted;
        number.AddFormattedText(data.ContractNumber).Bold = true;
    }

    /// <summary>Bölmə nömrəsini və başlığını məzmunun ilk hissəsi ilə eyni səhifədə saxlayır.</summary>
    private static void AddSectionHeading(Section section, string number, string title)
    {
        var heading = section.AddParagraph();
        heading.Format.SpaceBefore = Unit.FromPoint(11);
        heading.Format.SpaceAfter = Unit.FromPoint(6);
        heading.Format.KeepWithNext = true;
        heading.AddFormattedText(number + "   ").Font.Color = Muted;
        var text = heading.AddFormattedText(title);
        text.Bold = true;
        text.Font.Size = 11;
    }

    private static PdfTable CreateDetailsTable(Section section)
    {
        var table = section.AddTable();
        table.AddColumn(Unit.FromCentimeter(5.1));
        table.AddColumn(Unit.FromCentimeter(11.7));
        table.Borders.Bottom.Width = Unit.FromPoint(0.4);
        table.Borders.Bottom.Color = Border;
        return table;
    }

    /// <summary>Sahə mətnini tam göstərir və məbləğlə tarixləri digər məlumatlardan fərqləndirir.</summary>
    private static void AddDetail(PdfTable table, string label, string value, bool emphasize = false)
    {
        var row = table.AddRow();
        row.TopPadding = Unit.FromPoint(4);
        row.BottomPadding = Unit.FromPoint(4);
        row.Borders.Bottom.Width = Unit.FromPoint(0.4);
        row.Borders.Bottom.Color = Border;
        row.Cells[0].Shading.Color = Surface;
        var labelParagraph = row.Cells[0].AddParagraph(label);
        labelParagraph.Format.LeftIndent = Unit.FromPoint(8);
        labelParagraph.Format.Font.Size = 9.5;
        labelParagraph.Format.Font.Color = Muted;
        var valueParagraph = row.Cells[1].AddParagraph(Display(value));
        valueParagraph.Format.LeftIndent = Unit.FromPoint(10);
        valueParagraph.Format.Font.Size = emphasize ? 11 : 10;
        valueParagraph.Format.Font.Bold = emphasize;
    }

    private static string Display(string? value)
        => string.IsNullOrWhiteSpace(value) ? "—" : value.Trim();

    private static string FormatDate(DateTime? value)
        => value.HasValue ? value.Value.ToString("dd.MM.yyyy", Azerbaijani) : "—";

    /// <summary>Müqavilə sənədində saxlanmış modul kodunun rəsmi Azərbaycan adını göstərir.</summary>
    private static string PackageModuleLabel(string code) => code switch
    {
        "orders" => "Masa sifarişləri",
        "kitchen" => "Mətbəx ekranı",
        "reports" => "Satış hesabatları",
        _ => code
    };

    private static string FormatAmount(decimal value)
        => value.ToString("N2", Azerbaijani) + " AZN";

    private static void EnsureFontsRegistered()
    {
        if (GlobalFontSettings.FontResolver is not null)
            return;

        lock (FontRegistrationLock)
        {
            GlobalFontSettings.FontResolver ??= new EmbeddedNotoFontResolver();
        }
    }

    private static byte[] LoadResource(string fileName)
    {
        var name = typeof(ContractDocumentGenerator).Namespace!
            .Replace("Services.RestaurantContract.Concrete", "Templates.Contracts") + "." + fileName;
        using var stream = typeof(ContractDocumentGenerator).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing contract document asset: {name}");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private sealed class EmbeddedNotoFontResolver : IFontResolver
    {
        public const string FamilyName = "Noto Sans ECafe";
        private static readonly byte[] Regular = LoadResource("NotoSans-Regular.ttf");
        private static readonly byte[] Bold = LoadResource("NotoSans-Bold.ttf");

        public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic)
            => new(isBold ? "NotoSans-Bold" : "NotoSans-Regular");

        public byte[]? GetFont(string faceName)
            => faceName == "NotoSans-Bold" ? Bold : Regular;
    }
}
