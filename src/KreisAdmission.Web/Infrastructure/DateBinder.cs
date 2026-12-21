using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace KreisAdmission.Web.Infrastructure;

/// <summary>
/// Reads dates typed as dd-mm-yyyy (also dd/mm/yyyy, dd.mm.yyyy or 8 digits ddmmyyyy), the way dates are
/// written in Karnataka offices, as well as the yyyy-mm-dd that date pickers send.
/// </summary>
public sealed class DateBinder : IModelBinder
{
    public const string Format = "dd-MM-yyyy";
    private static readonly string[] Formats =
        ["dd-MM-yyyy", "d-M-yyyy", "dd/MM/yyyy", "d/M/yyyy", "dd.MM.yyyy", "d.M.yyyy", "ddMMyyyy", "yyyy-MM-dd"];

    public static DateOnly? Parse(string? text) =>
        DateOnly.TryParseExact((text ?? "").Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    public Task BindModelAsync(ModelBindingContext ctx)
    {
        var value = ctx.ValueProvider.GetValue(ctx.ModelName);
        if (value == ValueProviderResult.None) return Task.CompletedTask;
        ctx.ModelState.SetModelValue(ctx.ModelName, value);
        var text = value.FirstValue;
        if (string.IsNullOrWhiteSpace(text)) { ctx.Result = ModelBindingResult.Success(null); return Task.CompletedTask; }
        if (Parse(text) is { } d) ctx.Result = ModelBindingResult.Success(d);
        else
        {
            ctx.ModelState.TryAddModelError(ctx.ModelName, "Enter the date as dd-mm-yyyy.");
            ctx.Result = ModelBindingResult.Success(null);
        }
        return Task.CompletedTask;
    }
}

public sealed class DateBinderProvider : IModelBinderProvider
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context) =>
        context.Metadata.ModelType == typeof(DateOnly?) ? new DateBinder() : null;
}
