using System;
using System.Collections.Generic;
using System.Linq;
using GraphQLParser.AST;

namespace VirtoCommerce.Xapi.Core.Infrastructure
{
    /// <summary>
    /// Reads facts about an executed operation from its parsed document.
    /// </summary>
    public static class GraphQLOperationInfo
    {
        private const string MetaFieldPrefix = "__";

        /// <summary>
        /// Returns the distinct names of the root fields an operation selects, in document order.
        /// Fragment spreads and inline fragments on the root type are followed; aliases are ignored.
        /// </summary>
        public static IList<string> GetRootFieldNames(GraphQLDocument document, GraphQLOperationDefinition operation)
        {
            var result = new List<string>();

            if (operation?.SelectionSet != null)
            {
                CollectFieldNames(document, operation.SelectionSet, result, new HashSet<string>(StringComparer.Ordinal));
            }

            return result;
        }

        /// <summary>
        /// True when the operation is a query whose root fields are all introspection meta-fields
        /// (<c>__schema</c>, <c>__type</c>, <c>__typename</c>).
        /// </summary>
        public static bool IsIntrospectionOnly(GraphQLOperationDefinition operation, IList<string> rootFieldNames)
        {
            return operation?.Operation == OperationType.Query &&
                rootFieldNames?.Count > 0 &&
                rootFieldNames.All(x => x.StartsWith(MetaFieldPrefix, StringComparison.Ordinal));
        }

        private static void CollectFieldNames(GraphQLDocument document, GraphQLSelectionSet selectionSet, List<string> result, HashSet<string> visitedFragments)
        {
            foreach (var selection in selectionSet.Selections)
            {
                switch (selection)
                {
                    case GraphQLField field:
                        AddDistinct(result, field.Name.StringValue);
                        break;
                    case GraphQLInlineFragment inlineFragment when inlineFragment.SelectionSet != null:
                        CollectFieldNames(document, inlineFragment.SelectionSet, result, visitedFragments);
                        break;
                    case GraphQLFragmentSpread fragmentSpread:
                        CollectFragmentFieldNames(document, fragmentSpread.FragmentName.Name.StringValue, result, visitedFragments);
                        break;
                }
            }
        }

        private static void CollectFragmentFieldNames(GraphQLDocument document, string fragmentName, List<string> result, HashSet<string> visitedFragments)
        {
            if (document == null || !visitedFragments.Add(fragmentName))
            {
                return;
            }

            var fragment = document.Definitions
                .OfType<GraphQLFragmentDefinition>()
                .FirstOrDefault(x => x.FragmentName.Name.StringValue == fragmentName);

            if (fragment?.SelectionSet != null)
            {
                CollectFieldNames(document, fragment.SelectionSet, result, visitedFragments);
            }
        }

        private static void AddDistinct(List<string> result, string name)
        {
            if (!result.Contains(name))
            {
                result.Add(name);
            }
        }
    }
}
