using MatTransform.Engine.Mapping;
using MatTransform.Engine.Running;
using MatTransform.Engine.Values;
using MatTransform.Infrastructure.Deliveries;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace MatTransform.Web.Pages.Deliveries;

/// <summary>The first articles of the newest calculation, in all fields that go out or have a value. A price that is empty everywhere is one that somebody has to see.</summary>
[SignedIn]
public sealed class ResultModel(ResultService results, DeliveryService deliveries) : PersonPage
{
    public long Id { get; private set; }

    public string FileName { get; private set; } = "";

    public int Good { get; private set; }

    /// <summary>The fields, and where their values stand in a row.</summary>
    public IReadOnlyList<(TargetField Field, int Place)> Fields { get; private set; } = [];

    public IReadOnlyList<ResultRow> Rows { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(long id)
    {
        if ((await results.GetAsync(Person, id, Ct)).Shown is not { Good: > 0 } run)
        {
            return Redirect($"/deliveries/{id}"); // there it says why
        }

        (Id, FileName, Good) = (id, (await deliveries.GetAsync(Person, id, Ct)).FileName, run.Good);
        Rows = run.Sample.For(run.Input.Fields);
        Fields = [.. run.Input.Fields.Index().Where(field => run.Input.Carries(field.Item.Id) || Rows.Any(row => !row.Values[field.Index].IsBlank)).Select(field => (field.Item, field.Index))];
        return Page();
    }

    public static bool IsNumber(TargetField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.Type is FieldType.Number or FieldType.WholeNumber or FieldType.Money;
    }

    public static string TextOf(Value value, TargetField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return value.Kind switch
        {
            ValueKind.Empty => "",
            ValueKind.Text => value.AsText(),
            _ => EngineText.Of(PageTexts.Language, value, field.Type),
        };
    }
}
