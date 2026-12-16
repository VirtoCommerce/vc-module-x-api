using System.Linq;
using GraphQL.Validation;
using GraphQLParser.AST;

namespace VirtoCommerce.Xapi.Data.Extensions;

public static class GraphQLValidationContextExtensions
{
    /// <summary>
    /// True when every operation in the document is a query that selects only <c>__schema</c> or <c>__type</c>
    /// directly (no fragments). Used to waive the complexity limit, so it is deliberately stricter than the
    /// telemetry check <c>GraphQLOperationInfo.IsIntrospectionOnly</c>, which follows fragments, accepts
    /// <c>__typename</c> and looks only at the executed operation.
    /// </summary>
    public static bool IsIntrospectionRequest(this ValidationContext validationContext)
    {
        return validationContext.Document.Definitions.OfType<GraphQLOperationDefinition>().All(
            op => op.Operation == OperationType.Query && op.SelectionSet.Selections.All(
                node => node is GraphQLField field && (field.Name.Value == "__schema" || field.Name.Value == "__type")));
    }
}
