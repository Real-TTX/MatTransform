using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace MatTransform.Tests.Support;

/// <summary>Does something with every request before the app gets to see it.</summary>
internal sealed class Before(Action<HttpContext> change) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, go) =>
        {
            change(context);
            return go(context);
        });
        next(app);
    };
}
