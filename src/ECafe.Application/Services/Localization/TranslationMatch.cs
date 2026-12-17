namespace ECafe.Application.Services.Localization;

public sealed record TranslationMatch(string Key, IReadOnlyDictionary<string, object?> Arguments);
