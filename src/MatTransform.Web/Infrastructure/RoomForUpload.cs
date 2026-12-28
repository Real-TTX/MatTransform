using MatTransform.Infrastructure.Deliveries;
using MatTransform.Infrastructure.Files;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace MatTransform.Web.Infrastructure;

/// <summary>
/// Refuses an upload that does not fit on the disk, before the form is read and written there. It comes behind the check of the access, and in front of the check of the form, which
/// reads it.
/// </summary>
/// <param name="back">The page that says so.</param>
[AttributeUsage(AttributeTargets.Class)]
public sealed class RoomForUploadAttribute(string back) : Attribute, IAsyncAuthorizationFilter, IOrderedFilter
{
    public string Back { get; } = back;

    public int Order => 0;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (request, services) = (context.HttpContext.Request, context.HttpContext.RequestServices);
        if (!HttpMethods.IsPost(request.Method))
        {
            return;
        }

        _ = services.GetRequiredService<FileStore>().TempFolder; // the form is written there in a moment
        if (services.GetRequiredService<DeliveryService>().HasRoomFor(request.ContentLength ?? Limits.UploadRequest))
        {
            return;
        }

        await request.Body.CopyToAsync(Stream.Null, context.HttpContext.RequestAborted); // a browser shows an answer only when it could send everything
        var note = services.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(context.HttpContext);
        note[UiPageModel.FlashErrorKey] = PageTexts.Get("Rule.DiskFull");
        note.Save(); // the filter that usually does it is left out once a request is refused
        context.Result = new LocalRedirectResult(Back);
    }
}
