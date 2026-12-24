using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.Platform.Core;

namespace VirtoCommerce.Xapi.Core.Infrastructure;

internal static class PlaygroundAuthorization
{
    /// <summary>
    /// Checks the same policy as the platform's Developer Tools API: the default policy, which refuses customers
    /// unless API access is allowed for them, combined with the permission.
    /// </summary>
    public static async Task<bool> IsAllowedAsync(IServiceProvider services, ClaimsPrincipal user)
    {
        if (user?.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var policy = await AuthorizationPolicy.CombineAsync(services.GetRequiredService<IAuthorizationPolicyProvider>(),
        [
            new AuthorizeAttribute(),
            new AuthorizeAttribute(PlatformConstants.Security.Permissions.DeveloperToolsAccess),
        ]);

        var result = await services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(user, policy);

        return result.Succeeded;
    }
}
