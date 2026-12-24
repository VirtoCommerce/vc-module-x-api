using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.Platform.Core;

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

        var policyProvider = context.RequestServices.GetRequiredService<IAuthorizationPolicyProvider>();
        var authorizationService = context.RequestServices.GetRequiredService<IAuthorizationService>();

        // The same policy as the platform's Developer Tools API: the default one refuses customers unless API access is allowed for them
        var policy = await AuthorizationPolicy.CombineAsync(policyProvider,
        [
            new AuthorizeAttribute(),
            new AuthorizeAttribute(PlatformConstants.Security.Permissions.DeveloperToolsAccess),
        ]);

        var result = await authorizationService.AuthorizeAsync(context.User, policy);

        if (result.Succeeded)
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
