using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace ECafe.Application.Services.RestaurantContract.Concrete;

internal static class ContractPdfReadSafety
{
    /// <summary>PDF başlığını və müqavilə fayl tipinin 10 MiB yaddaş həddini yoxlayır.</summary>
    internal static bool CanInspect(byte[] source)
        => source.Length <= 10 * 1024 * 1024 && source.AsSpan().StartsWith("%PDF-"u8);

    /// <summary>Yalnız öz müqavilə şablonumuza aid, şifrəsiz və imza strukturu olmayan sənədi açır.</summary>
    internal static PdfDocument? OpenUnsigned(Stream source, string expectedTitle)
    {
        var pdf = PdfReader.Open(source, PdfDocumentOpenMode.Modify);
        if (!pdf.SecuritySettings.IsEncrypted && pdf.PageCount > 0 &&
            pdf.Info.Author == "E-Cafe" && pdf.Info.Title == expectedTitle && !HasProtectedContent(pdf))
            return pdf;

        pdf.Dispose();
        return null;
    }

    /// <summary>İmza və sənədin qorunması ilə bağlı strukturlar varsa PDF-i render üçün dəyişməyə qoymur.</summary>
    private static bool HasProtectedContent(PdfDocument pdf)
    {
        var remaining = new Stack<PdfItem>(pdf.Internals.GetAllObjects());
        remaining.Push(pdf.Internals.Catalog);
        var visited = new HashSet<PdfItem>(ReferenceEqualityComparer.Instance);
        while (remaining.TryPop(out var item))
        {
            if (!visited.Add(item))
                continue;
            if (item is PdfDictionary dictionary)
            {
                var values = dictionary.Elements;
                if (values.ContainsKey("/AcroForm") || values.ContainsKey("/Perms") || values.ContainsKey("/DSS") ||
                    values.ContainsKey("/ByteRange") || values.ContainsKey("/SigFlags") ||
                    values["/Type"] is PdfName { Value: "/Sig" or "/DocTimeStamp" } ||
                    values["/FT"] is PdfName { Value: "/Sig" })
                    return true;
                foreach (var key in values.Keys)
                    if (values[key] is PdfDictionary or PdfArray)
                        remaining.Push(values[key]!);
            }
            else if (item is PdfArray sequence)
            {
                foreach (var value in sequence.Elements)
                    if (value is PdfDictionary or PdfArray)
                        remaining.Push(value);
            }
        }
        return false;
    }

    /// <summary>Başlıq əməliyyatı yalnız eyni portret A4 ölçüsündə aparılır.</summary>
    internal static bool IsA4Portrait(PdfPage page)
        => page.Rotate == 0 && Math.Abs(page.Width.Point - 595.28) < 1 && Math.Abs(page.Height.Point - 841.89) < 1;

    /// <summary>Dəstəklənməyən PDF oxunuşunda dəyişdirilmiş cavab yerinə saxlanmış baytları qaytarmağa imkan verir.</summary>
    internal static bool IsUnsupportedPdfError(Exception error)
        => error is InvalidDataException || error is PdfReaderException or IOException or ArgumentException or InvalidOperationException
            or NotSupportedException or FormatException or InvalidCastException ||
            // PDFsharp reports some malformed cross-reference tables as a plain Exception.
            error.GetType() == typeof(Exception) && error.TargetSite?.DeclaringType?.Assembly == typeof(PdfReader).Assembly;
}
