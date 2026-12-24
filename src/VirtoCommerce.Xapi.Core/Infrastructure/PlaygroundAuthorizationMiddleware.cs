using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;

namespace VirtoCommerce.Xapi.Core.Infrastructure;

/// <summary>
/// Lets only users with access to Developer Tools open the playground page.
/// </summary>
public class PlaygroundAuthorizationMiddleware(RequestDelegate next, PathString path)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments(path))
        {
            await next(context);
            return;
        }

        // Set before the check: a shared cache could keep the page or the sign-in redirect and serve it to another user
        context.Response.Headers.CacheControl = "no-store";

        if (await PlaygroundAuthorization.IsAllowedAsync(context.RequestServices, context.User))
        {
            await next(context);
        }
        else if (context.User.Identity?.IsAuthenticated == true)
        {
            await context.ForbidAsync();
        }
        else
        {
            await context.ChallengeAsync();
        }
    }
}
