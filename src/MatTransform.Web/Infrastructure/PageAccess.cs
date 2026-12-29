using System.Reflection;
using MatTransform.Core.Rights;
using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Pages;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatTransform.Web.Infrastructure;

/// <summary>Who may open a page. Every page carries exactly one of these. A page without one stays closed for everybody.</summary>
[AttributeUsage(AttributeTargets.Class)]
public abstract class AccessAttribute : Attribute;

/// <summary>Everybody, signed in or not.</summary>
public sealed class OpenToAllAttribute : AccessAttribute;

/// <summary>Only whoever has typed the right password and still owes the code.</summary>
public sealed class HalfSignedInAttribute : AccessAttribute;

/// <summary>Everybody who is signed in.</summary>
public sealed class SignedInAttribute : AccessAttribute;

/// <summary>Whoever has this right.</summary>
public sealed class NeedsAttribute(Right right) : AccessAttribute
{
    public Right Right { get; } = right;
}

/// <summary>Checks the attribute before anything of the page runs, and once more before a change. The services check the right again.</summary>
public sealed class AccessFilter(Visitor visitor, SessionService sessions, SessionCookie cookie) : IAsyncAuthorizationFilter, IAsyncPageFilter, IExceptionFilter
{
    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Result = Refuse(context.ActionDescriptor, context.HttpContext.Request);
        return Task.CompletedTask;
    }

    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        var request = context.HttpContext.Request;
        if (context.HandlerInstance is not ErrorModel) // it answers for the page that failed, whatever that was asked for
        {
            if (IsUnknown(context.HandlerMethod?.Name, context.HandlerMethod is not null, request))
            {
                context.Result = new StatusCodeResult(StatusCodes.Status400BadRequest);
                return;
            }

            if (HttpMethods.IsPost(request.Method) && visitor.Session is not null)
            {
                // reading the form may have taken minutes: whoever was signed out or lost a right in the meantime changes nothing
                visitor.Session = await sessions.FindAsync(cookie.Read(request), context.HttpContext.RequestAborted);
                context.Result = Refuse(context.ActionDescriptor, request);
                if (context.Result is not null)
                {
                    return;
                }
            }
        }

        await next();
    }

    public void OnException(ExceptionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Result = context.Exception switch
        {
            NotFoundException => new StatusCodeResult(StatusCodes.Status404NotFound),
            ForbiddenException => new StatusCodeResult(StatusCodes.Status403Forbidden),
            _ => context.Result,
        };
    }

    /// <summary>Without this, a wrong name would quietly run the handler without a name.</summary>
    private static bool IsUnknown(string? name, bool found, HttpRequest request)
    {
        var asked = request.Query["handler"].ToString();
        return asked.Length > 0 ? !string.Equals(asked, name, StringComparison.OrdinalIgnoreCase) : !found && HttpMethods.IsPost(request.Method);
    }

    private IActionResult? Refuse(ActionDescriptor action, HttpRequest request)
    {
        if (action is not CompiledPageActionDescriptor page)
        {
            return null;
        }

        var access = page.ModelTypeInfo?.GetCustomAttribute<AccessAttribute>() ?? throw new InvalidOperationException($"The page {page.ViewEnginePath} does not say who may open it.");
        return access is OpenToAllAttribute ? null
            : access is HalfSignedInAttribute ? (visitor.Half is null ? new LocalRedirectResult(visitor.Session is null ? "/login" : "/") : null)
            : visitor.Person is not { } person ? SignIn(request)
            : access is NeedsAttribute needs && !person.Can(needs.Right) ? new StatusCodeResult(StatusCodes.Status403Forbidden)
            : null;
    }

    private LocalRedirectResult SignIn(HttpRequest request)
    {
        var from = request.Path + request.QueryString.ToString();
        var page = visitor.Half is null ? "/login" : "/login/code";
        return new LocalRedirectResult(HttpMethods.IsGet(request.Method) && from != "/" ? $"{page}?returnUrl={Uri.EscapeDataString(from)}" : page);
    }
}
