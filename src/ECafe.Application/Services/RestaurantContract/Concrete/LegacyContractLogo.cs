using System.IO.Compression;
using System.Security.Cryptography;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;

namespace ECafe.Application.Services.RestaurantContract.Concrete;

internal static class LegacyContractLogo
{
    private const int SourceLogoSize = 512;
    private const int LogoRgbLength = SourceLogoSize * SourceLogoSize * 3;
    private const int MaxPageContentBytes = 128 * 1024;
    private const int MaxRecognizedPages = 16;
    // SHA-256 of RGB pixels from the former ECafe cup asset as embedded by the contract renderer.
    private const string CupRgbSha256 = "2FB88A80010FF6DF6F9273E8099733419F13C920C8EE5DC245D860E4237D9C3E";

    /// <summary>Bütün səhifələrdə köhnə loqonu tanıdıqdan sonra yalnız şəkil resursunu dəyişir; mətnə və rəsm əmrlərinə toxunmur.</summary>
    internal static bool TryReplace(PdfDocument pdf, byte[] logo)
    {
        List<(PdfDictionary Objects, string Key)>? resources;
        try
        {
            resources = FindLegacyResources(pdf);
        }
        catch (Exception error) when (ContractPdfReadSafety.IsUnsupportedPdfError(error))
        {
            return false;
        }
        if (resources is null)
            return false;

        using var stream = new MemoryStream(logo, writable: false);
        using var bitmap = XImage.FromStream(stream);
        var replacement = new PdfImage(pdf, bitmap);
        pdf.Internals.AddObject(replacement);
        foreach (var (objects, key) in resources)
            objects.Elements[key] = replacement.Reference!;
        return true;
    }

    /// <summary>PDF-i dəyişmədən bütün səhifələr üçün köhnə loqo resursunun uyğunluğunu yoxlayır.</summary>
    private static List<(PdfDictionary Objects, string Key)>? FindLegacyResources(PdfDocument pdf)
    {
        if (pdf.PageCount > MaxRecognizedPages)
            return null;

        var resources = new List<(PdfDictionary Objects, string Key)>(pdf.PageCount);
        var checkedImages = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        foreach (var page in pdf.Pages)
        {
            if (!ContractPdfReadSafety.IsA4Portrait(page) || page.MediaBox.X1 != 0 || page.MediaBox.Y1 != 0 ||
                page.Elements.ContainsKey("/CropBox") || page.Elements.ContainsKey("/Annots"))
                return null;

            var objects = page.Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/XObject");
            if (objects is null || objects.Elements.Keys.Count != 1)
                return null;
            var key = objects.Elements.Keys.Single();
            var image = objects.Elements.GetDictionary(key);
            if (image is null || (checkedImages.Add(image) && !IsKnownCup(image)) ||
                !HasKnownHeaderPlacement(page, key))
                return null;
            resources.Add((objects, key));
        }

        return resources;
    }

    /// <summary>Yalnız əvvəlki fincan şəklinin dəqiq RGB məzmununu, ölçüsünü və formatını qəbul edir.</summary>
    private static bool IsKnownCup(PdfDictionary image)
    {
        var values = image.Elements;
        if (values.GetName("/Subtype") != "/Image" || values.GetName("/ColorSpace") != "/DeviceRGB" ||
            values.GetInteger("/Width") != SourceLogoSize || values.GetInteger("/Height") != SourceLogoSize ||
            values.GetInteger("/BitsPerComponent") != 8 || values.ContainsKey("/Decode") ||
            values.ContainsKey("/Mask") || values.ContainsKey("/SMask") || values.ContainsKey("/ImageMask") ||
            values["/Filter"] is not PdfName { Value: "/FlateDecode" })
            return false;
        using var stream = OpenSupportedStream(image);
        if (stream is null)
            return false;
        var rgb = new byte[LogoRgbLength];
        return stream.ReadAtLeast(rgb, rgb.Length, false) == rgb.Length && stream.ReadByte() == -1 &&
            Convert.ToHexString(SHA256.HashData(rgb)) == CupRgbSha256;
    }

    /// <summary>Şəklin yalnız tanınan başlıq mövqeyində bir dəfə çəkildiyini PDF əmrlərindən yoxlayır.</summary>
    private static bool HasKnownHeaderPlacement(PdfPage page, string key)
    {
        using var content = ReadBoundedContent(page);
        if (content is null)
            return false;
        var operators = ContentReader.ReadContent(content).OfType<COperator>().ToArray();
        var draw = Array.FindIndex(operators, value => value.Name == "Do");
        if (draw < 2 || draw + 1 >= operators.Length || operators[draw - 2].Name != "q" ||
            operators[draw - 1].Name != "cm" || operators[draw + 1].Name != "Q" ||
            operators[draw].Operands.Count != 1 || operators[draw].Operands[0] is not CName resource ||
            resource.Name != key || operators.Take(draw - 1).Any(value => value.Name is not ("q" or "Q" or "rg" or "gs")) ||
            operators.Skip(draw + 1).Any(value => value.Name == "Do"))
            return false;

        var matrix = operators[draw - 1].Operands.Select(OperandValue).ToArray();
        if (matrix.Length != 6)
            return false;
        var size = matrix[0];
        // Both historical headers anchor the square logo to the same top-left A4 position.
        return (Near(size, 25.5118) || Near(size, 32.5984)) && Near(matrix[1], 0) && Near(matrix[2], 0) &&
            Near(matrix[3], size) && Near(matrix[4], 51.0236) && Near(matrix[5] + size, 816.3779);
    }

    /// <summary>Açılmış səhifə axınlarını ölçü həddi ilə birləşdirir; tanınmayan dekodlaşdırmanı qəbul etmir.</summary>
    private static MemoryStream? ReadBoundedContent(PdfPage page)
    {
        using var decoded = new MemoryStream();
        var buffer = new byte[8192];
        var streams = page.Contents.Elements;
        for (var index = 0; index < streams.Count; index++)
        {
            using var stream = OpenSupportedStream(streams.GetDictionary(index));
            if (stream is null)
                return null;
            int read;
            while ((read = stream.Read(buffer)) != 0)
            {
                if (decoded.Length + read >= MaxPageContentBytes)
                    return null;
                decoded.Write(buffer, 0, read);
            }
            decoded.WriteByte((byte)'\n');
        }
        return new MemoryStream(decoded.ToArray(), writable: false);
    }

    /// <summary>Yalnız sənəd generatorunun istifadə etdiyi yerli, açıq və ya Flate axınını oxuyur.</summary>
    private static Stream? OpenSupportedStream(PdfDictionary? dictionary)
    {
        if (dictionary?.Stream is not { } content || dictionary.Elements.ContainsKey("/DecodeParms") ||
            dictionary.Elements.ContainsKey("/F") || dictionary.Elements.ContainsKey("/FFilter"))
            return null;
        return dictionary.Elements["/Filter"] switch
        {
            null => new MemoryStream(content.Value, writable: false),
            PdfName { Value: "/FlateDecode" } => new ZLibStream(new MemoryStream(content.Value, writable: false), CompressionMode.Decompress),
            _ => null
        };
    }

    /// <summary>Rəsm matrisində ədədi operandın qiymətini götürür; başqa tipi uyğun saymır.</summary>
    private static double OperandValue(CObject value) => value switch
    {
        CInteger number => number.Value,
        CReal number => number.Value,
        _ => double.NaN
    };

    /// <summary>Generatorun dörd onluq mərtəbəyədək yazdığı koordinatları kiçik ölçü həddi ilə müqayisə edir.</summary>
    private static bool Near(double left, double right) => Math.Abs(left - right) < 0.01;
}
