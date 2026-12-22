using System.Globalization;
using System.Text.RegularExpressions;
using ECafe.Domain.Exceptions;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ECafe.Application.Common.Validation;

public sealed class CatalogRatingModelBinder(IErrorMessageProvider messages) : IModelBinder
{
    /// <summary>Tək invariant həddi dəqiq oxuyur; təsdiqlənmiş seçimlər və dəyəri dəyişməyən son sıfırlar qəbul edilir.</summary>
    public Task BindModelAsync(ModelBindingContext context)
    {
        var value = context.ValueProvider.GetValue(context.ModelName);
        if (value == ValueProviderResult.None) return Task.CompletedTask;
        context.ModelState.SetModelValue(context.ModelName, value);
        var raw = value.FirstValue;
        if (value.Values.Count != 1)
            context.ModelState.TryAddModelError(context.ModelName, messages.GetMessage(ErrorCode.CatalogRatingInvalid));
        else if (string.IsNullOrWhiteSpace(raw))
            context.Result = ModelBindingResult.Success(null);
        else if (Regex.IsMatch(raw, @"\A(?:3(?:\.0+)?|4(?:\.0+|\.50*)?)\z",
                     RegexOptions.CultureInvariant | RegexOptions.NonBacktracking) &&
                 decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rating))
            context.Result = ModelBindingResult.Success(rating);
        else
            context.ModelState.TryAddModelError(context.ModelName, messages.GetMessage(ErrorCode.CatalogRatingInvalid));
        return Task.CompletedTask;
    }
}
