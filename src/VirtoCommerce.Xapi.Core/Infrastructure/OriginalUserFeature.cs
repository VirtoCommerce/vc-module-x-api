using System.Security.Claims;

namespace VirtoCommerce.Xapi.Core.Infrastructure;

/// <summary>
/// The user of a GraphQL request before the identities listed in VirtoCommerce:GraphQL:ForbiddenAuthenticationTypes were removed.
/// Only for deciding whether the schema may be shown: operations must run as HttpContext.User.
/// </summary>
public record OriginalUserFeature(ClaimsPrincipal User);
