using System.Globalization;
using ECafe.Domain.Exceptions;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ECafe.Application.Common.Validation;

public sealed class CatalogDepositAmountModelBinder(IErrorMessageProvider messages) : IModelBinder
{
    private const string ExactDecimalFormat = "0.############################";

    /// <summary>Query məbləğini minlik ayırıcısız invariant onluq kimi oxuyur; boş dəyəri limitsiz, səhv məbləği 400 saxlayır.</summary>
    public Task BindModelAsync(ModelBindingContext context)
    {
        var value = context.ValueProvider.GetValue(context.ModelName);
        if (value == ValueProviderResult.None) return Task.CompletedTask;
        context.ModelState.SetModelValue(context.ModelName, value);
        var raw = value.FirstValue;
        if (value.Values.Count != 1)
            context.ModelState.TryAddModelError(context.ModelName, messages.GetMessage(ErrorCode.CatalogDepositAmountInvalid));
        else if (string.IsNullOrWhiteSpace(raw))
            context.Result = ModelBindingResult.Success(null);
        else if (decimal.TryParse(raw,
                     NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var amount) && amount >= 0 && HasExactValue(raw, amount))
            context.Result = ModelBindingResult.Success(amount);
        else
            context.ModelState.TryAddModelError(context.ModelName, messages.GetMessage(ErrorCode.CatalogDepositAmountInvalid));
        return Task.CompletedTask;
    }

    /// <summary>Decimal-in səssiz yuvarlaqlaşmasını rədd edir; yalnız dəyəri dəyişməyən başlanğıc/son sıfırlarını normallaşdırır.</summary>
    private static bool HasExactValue(string raw, decimal amount)
    {
        var point = raw.IndexOf('.');
        var whole = (point < 0 ? raw : raw[..point]).TrimStart('+', '-', '0');
        var fraction = point < 0 ? string.Empty : raw[(point + 1)..].TrimEnd('0');
        var canonical = (whole.Length == 0 ? "0" : whole) + (fraction.Length == 0 ? string.Empty : "." + fraction);
        return canonical == amount.ToString(ExactDecimalFormat, CultureInfo.InvariantCulture);
    }

}
