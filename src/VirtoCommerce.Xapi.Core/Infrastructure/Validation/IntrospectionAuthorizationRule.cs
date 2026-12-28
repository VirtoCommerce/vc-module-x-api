using System.Threading.Tasks;
using GraphQL.Validation;
using GraphQL.Validation.Errors.Custom;
using GraphQLParser.AST;
using Microsoft.AspNetCore.Http;

namespace VirtoCommerce.Xapi.Core.Infrastructure.Validation;

/// <summary>
/// Rejects __schema and __type unless the user has access to Developer Tools. __typename stays available to everybody.
/// </summary>
public class IntrospectionAuthorizationRule(IHttpContextAccessor httpContextAccessor) : ValidationRuleBase
{
    // A visitor per request: it keeps the result of the check
    public override ValueTask<INodeVisitor> GetPreNodeVisitorAsync(ValidationContext context) => new(new Visitor(httpContextAccessor));

    private sealed class Visitor(IHttpContextAccessor httpContextAccessor) : INodeVisitor
    {
        private bool? _isAllowed;

        public async ValueTask EnterAsync(ASTNode node, ValidationContext context)
        {
            if (node is not GraphQLField field || (field.Name.Value != "__schema" && field.Name.Value != "__type"))
            {
                return;
            }

            _isAllowed ??= await IsAllowedAsync(context);

            if (_isAllowed == false)
            {
                context.ReportError(new NoIntrospectionError(context.Document.Source, field));
            }
        }

        public ValueTask LeaveAsync(ASTNode node, ValidationContext context) => default;

        private async Task<bool> IsAllowedAsync(ValidationContext context)
        {
            if (await PlaygroundAuthorization.IsAllowedAsync(context.RequestServices, context.User))
            {
                return true;
            }

            // The playground page is opened with the back office cookie, which is not accepted for GraphQL operations.
            // It is enough to read the schema, otherwise the page would open without documentation and autocomplete.
            var originalUser = httpContextAccessor.HttpContext?.Features.Get<OriginalUserFeature>()?.User;

            return await PlaygroundAuthorization.IsAllowedAsync(context.RequestServices, originalUser);
        }
    }
}
