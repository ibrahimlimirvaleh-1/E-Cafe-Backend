using System.Text.RegularExpressions;

namespace ECafe.Application.Services.Localization;

public sealed partial class TranslationSourceMatcher
{
    private const int MaximumSourceLength = 16000;
    private readonly Dictionary<string, string> _exact = new(StringComparer.Ordinal);
    private readonly List<TranslationSourceTemplate> _templates = [];

    /// <summary>Yalnız build-də açıq qeydə alınmış köhnə sistem mətnlərini sabit açarlara uyğunlaşdırır; admin mətni regex-ə və ya koda çevrilmir.</summary>
    public TranslationSourceMatcher(IEnumerable<KeyValuePair<string, string>> sources)
    {
        foreach (var pair in sources)
        {
            var matches = Placeholder().Matches(pair.Value);
            if (matches.Count == 0) { _exact.TryAdd(pair.Value, pair.Key); continue; }
            var names = new List<string>();
            var literals = new List<string>();
            var cursor = 0;
            foreach (Match match in matches)
            {
                literals.Add(pair.Value[cursor..match.Index]);
                names.Add(match.Groups[1].Value);
                cursor = match.Index + match.Length;
            }
            literals.Add(pair.Value[cursor..]);
            _templates.Add(new(pair.Key, names.ToArray(), literals.ToArray()));
        }
    }

    /// <summary>Uzunluğu və literal sərhədləri yoxlayır; parametrli mətnləri regex-in ilk işləmə vaxtından asılı olmadan kataloq ardıcıllığında tapır.</summary>
    public TranslationMatch? Match(string source)
    {
        if (source.Length > MaximumSourceLength) return null;
        if (_exact.TryGetValue(source, out var key)) return new(key, new Dictionary<string, object?>());
        foreach (var template in _templates)
        {
            var match = MatchTemplate(source, template);
            if (match is not null) return match;
        }
        return null;
    }

    /// <summary>Hər literalı soldan ilk uyğun mövqedə ayırır; son sərhədi paylaşmır, bitişik boş və təkrar adlı parametrlərin əvvəlki lazy semantikasını saxlayır.</summary>
    private static TranslationMatch? MatchTemplate(string source, TranslationSourceTemplate template)
    {
        var prefix = template.Literals[0];
        var suffix = template.Literals[^1];
        if (source.Length < prefix.Length + suffix.Length ||
            !source.StartsWith(prefix, StringComparison.Ordinal) || !source.EndsWith(suffix, StringComparison.Ordinal)) return null;

        var arguments = new Dictionary<string, object?>(StringComparer.Ordinal);
        var cursor = prefix.Length;
        var limit = source.Length - suffix.Length;
        for (var index = 0; index < template.Names.Count; index++)
        {
            var delimiter = template.Literals[index + 1];
            var end = index == template.Names.Count - 1 ? limit : source.IndexOf(delimiter, cursor, limit - cursor, StringComparison.Ordinal);
            if (end < 0) return null;
            var value = source.Substring(cursor, end - cursor);
            var name = template.Names[index];
            if (arguments.TryGetValue(name, out var previous) && !Equals(previous, value)) return null;
            arguments[name] = value;
            cursor = end + delimiter.Length;
        }
        return new(template.Key, arguments);
    }

    /// <summary>Yalnız sadə adlı parametr yuvalarını tanıyır; mətnin digər hissələri bütöv literal sayılır.</summary>
    [GeneratedRegex(@"\{\{?\s*([a-zA-Z_][a-zA-Z0-9_.]*)\s*\}\}?", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();
}
