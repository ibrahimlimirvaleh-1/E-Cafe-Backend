namespace ECafe.Application.Services.Localization;

internal sealed record TranslationSourceTemplate(string Key, IReadOnlyList<string> Names, IReadOnlyList<string> Literals);
