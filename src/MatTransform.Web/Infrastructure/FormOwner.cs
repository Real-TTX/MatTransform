using System.Globalization;
using MatTransform.Core.Accounts;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Core.Infrastructure;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace MatTransform.Web.Infrastructure;

/// <summary>
/// Writes into the token of every form whose form it is. A page that was left open in one tab must not change the account of whoever has signed in since in another one.
/// </summary>
internal sealed class FormOwner : IAntiforgeryAdditionalDataProvider
{
    public string GetAdditionalData(HttpContext context) => Of(VisitorOf(context).Person);

    public bool ValidateAdditionalData(HttpContext context, string additionalData)
    {
        var visitor = VisitorOf(context);
        visitor.HasFormOfAnother = additionalData != Of(visitor.Person);
        return !visitor.HasFormOfAnother;
    }

    private static string Of(Person? person) => person?.Id.ToString(CultureInfo.InvariantCulture) ?? "";

    private static Visitor VisitorOf(HttpContext context) => context.RequestServices.GetRequiredService<Visitor>();
}

/// <summary>Opens the page again when its form belonged to somebody else, and says who is signed in now.</summary>
internal sealed class FormOwnerFilter(Visitor visitor, ITempDataDictionaryFactory notes, IUrlHelperFactory urls) : IAlwaysRunResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is not IAntiforgeryValidationFailedResult || !visitor.HasFormOfAnother)
        {
            return;
        }

        if (visitor.Person is { } person)
        {
            var note = notes.GetTempData(context.HttpContext);
            note[UiPageModel.FlashErrorKey] = PageTexts.Get("Page.OtherPerson", person.Name);
            note.Save(); // the filter that usually does it is left out once a request is refused
        }

        var path = context.HttpContext.Request.Path.ToString();
        context.Result = new LocalRedirectResult(urls.GetUrlHelper(context).IsLocalUrl(path) ? path : "/");
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}
