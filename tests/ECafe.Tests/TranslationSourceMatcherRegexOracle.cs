using System.Text;
using System.Text.RegularExpressions;

namespace ECafe.Tests;

internal sealed class TranslationSourceMatcherRegexOracle
{
    private readonly Regex pattern;
    private readonly string[] names;

    /// <summary>Sabit test şablonlarında lazy semantikanı klassik regex ilə yoxlayır; NonBacktracking-in CRLF capture artefaktını etalon qəbul etmir.</summary>
    internal TranslationSourceMatcherRegexOracle(string template)
    {
        var placeholders = Regex.Matches(template, @"\{\{?\s*([a-zA-Z_][a-zA-Z0-9_.]*)\s*\}\}?", RegexOptions.CultureInvariant);
        names = placeholders.Select(match => match.Groups[1].Value).ToArray();
        var builder = new StringBuilder("\\A");
        var cursor = 0;
        for (var index = 0; index < placeholders.Count; index++)
        {
            var match = placeholders[index];
            builder.Append(Regex.Escape(template[cursor..match.Index])).Append("(?<p").Append(index).Append(">.*?)");
            cursor = match.Index + match.Length;
        }
        builder.Append(Regex.Escape(template[cursor..])).Append("\\z");
        pattern = new(builder.ToString(), RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromSeconds(10));
    }

    /// <summary>İlk lazy capture dəstində təkrar adların eyni dəyər tələbini müqayisə üçün saxlayır.</summary>
    internal IReadOnlyDictionary<string, object?>? Match(string source)
    {
        var match = pattern.Match(source);
        if (!match.Success) return null;
        var arguments = new Dictionary<string, object?>(StringComparer.Ordinal);
        for (var index = 0; index < names.Length; index++)
        {
            var value = match.Groups["p" + index].Value;
            if (arguments.TryGetValue(names[index], out var previous) && !Equals(previous, value)) return null;
            arguments[names[index]] = value;
        }
        return arguments;
    }
}
