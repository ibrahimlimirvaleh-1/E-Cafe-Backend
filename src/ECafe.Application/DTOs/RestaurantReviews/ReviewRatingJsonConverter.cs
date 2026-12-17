using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ECafe.Domain.Exceptions;

namespace ECafe.Application.DTOs.RestaurantReviews;

public sealed class ReviewRatingJsonConverter : JsonConverter<decimal>
{
    /// <summary>Yalnız rəy qiymətinin JSON ədədini oxuyur; decimal çevrilməsinin səssiz dəqiqlik itkisini biznes yoxlamasından əvvəl rədd edir.</summary>
    public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.Number || !reader.TryGetDecimal(out var value))
            throw new JsonException("Review rating must be a representable JSON number.");
        var raw = Encoding.UTF8.GetString(reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan);
        if (CanonicalNumber(raw) != CanonicalNumber(value.ToString(CultureInfo.InvariantCulture)))
            throw new BusinessRuleException(ErrorCode.ReviewInvalid);
        return value;
    }

    /// <summary>Qiyməti əvvəlki numeric JSON müqaviləsi ilə yazır; lokal vergül və ya string payload yaratmır.</summary>
    public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options)
        => writer.WriteNumberValue(value);

    /// <summary>Əmsal və onluq üstünü yuvarlaqlaşdırmadan normallaşdırır; 3.40 və 34e-1 eyni ədəddir, gizli əlavə rəqəm isə itmir.</summary>
    private static (string Digits, long Exponent) CanonicalNumber(string raw)
    {
        var exponentAt = raw.AsSpan().IndexOfAny('e', 'E');
        var exponent = 0;
        if (exponentAt >= 0 && !int.TryParse(raw.AsSpan(exponentAt + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent))
            throw new BusinessRuleException(ErrorCode.ReviewInvalid);
        var mantissa = exponentAt < 0 ? raw : raw[..exponentAt];
        var negative = mantissa.StartsWith('-');
        if (negative) mantissa = mantissa[1..];
        var point = mantissa.IndexOf('.');
        var fractionalDigits = point < 0 ? 0 : mantissa.Length - point - 1;
        var digits = mantissa.Replace(".", string.Empty).TrimStart('0');
        if (digits.Length == 0) return ("0", 0);
        var significant = digits.TrimEnd('0');
        return ((negative ? "-" : string.Empty) + significant, (long)exponent - fractionalDigits + digits.Length - significant.Length);
    }
}
