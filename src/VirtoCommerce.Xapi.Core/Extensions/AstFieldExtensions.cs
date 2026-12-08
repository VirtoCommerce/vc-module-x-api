using System.Collections.Generic;
using System.Linq;
using GraphQL;
using GraphQL.Execution;
using GraphQL.Types;
using GraphQLParser;
using GraphQLParser.AST;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.Xapi.Core.Extensions
{
    public static class AstFieldExtensions
    {
        // Upper bounds for the walk over the client's query document
        private const int MaxPathCount = 10_000;
        private const int MaxNodeDepth = 100;

        public static IEnumerable<string> GetAllNodesPaths(this IEnumerable<(GraphQLField Field, FieldType FieldType)> fields, IResolveFieldContext context)
        {
            var walker = new NodePathsWalker(context);
            var result = new DistinctPaths();

            foreach (var (field, _) in fields)
            {
                result.AddRange(walker.GetPaths(field, depth: 0));
            }

            return result.Items;
        }

        /// <summary>
        /// Collects the paths of a selection tree. Each node is expanded only once (its paths are cached by node),
        /// so a fragment spread many times is not walked again at every spread.
        /// </summary>
        private sealed class NodePathsWalker(IResolveFieldContext context)
        {
            private readonly Dictionary<ASTNode, IReadOnlyList<string>> _pathsByNode = new(ReferenceEqualityComparer.Instance);
            private Dictionary<string, GraphQLFragmentDefinition> _fragments;

            /// <summary>
            /// Returns the node's paths relative to its parent. A null item stands for the parent path itself.
            /// </summary>
            public IReadOnlyList<string> GetPaths(ASTNode node, int depth)
            {
                if (_pathsByNode.TryGetValue(node, out var cachedPaths))
                {
                    return cachedPaths;
                }

                if (depth > MaxNodeDepth)
                {
                    throw new ExecutionError($"The query is too deep to process. Maximum depth is {MaxNodeDepth}.");
                }

                context?.CancellationToken.ThrowIfCancellationRequested();

                var childrenPaths = new DistinctPaths();

                if (context != null)
                {
                    foreach (var child in GetCombinedChildrenNodes(node).Where(x => ShouldIncludeNode(x, context)))
                    {
                        childrenPaths.AddRange(GetPaths(child, depth + 1));
                    }
                }

                if (childrenPaths.Items.Count == 0)
                {
                    childrenPaths.Add(null);
                }

                var paths = childrenPaths.Items;

                if (node is GraphQLField field)
                {
                    var name = field.Name.ToString();
                    paths = paths.Select(x => x == null ? name : string.Join(".", name, x)).ToList();
                }

                _pathsByNode[node] = paths;

                return paths;
            }

            // combine fragment nodes and other children nodes
            private List<ASTNode> GetCombinedChildrenNodes(ASTNode node)
            {
                var combinedNodes = new List<ASTNode>();

                if (node is not IHasSelectionSetNode selectionNode ||
                    selectionNode.SelectionSet == null ||
                    selectionNode.SelectionSet.Selections.IsNullOrEmpty())
                {
                    return combinedNodes;
                }

                var fragments = GetFragments();
                if (fragments.Count == 0)
                {
                    return selectionNode.SelectionSet.Selections;
                }

                foreach (var child in selectionNode.SelectionSet.Selections)
                {
                    if (child is GraphQLFragmentSpread fragment)
                    {
                        if (fragments.TryGetValue(fragment.FragmentName.Name.ToString(), out var fragmentDefinition) &&
                            fragmentDefinition.SelectionSet?.Selections != null)
                        {
                            combinedNodes.AddRange(fragmentDefinition.SelectionSet.Selections);
                        }
                    }
                    else
                    {
                        combinedNodes.Add(child);
                    }
                }

                return combinedNodes;
            }

            private Dictionary<string, GraphQLFragmentDefinition> GetFragments()
            {
                return _fragments ??= (context?.Document?.Definitions?.OfType<GraphQLFragmentDefinition>() ?? [])
                    .GroupBy(x => x.FragmentName.Name.ToString())
                    .ToDictionary(x => x.Key, x => x.First());
            }
        }

        /// <summary>
        /// Keeps the first occurrence order of the paths and limits their number.
        /// </summary>
        private sealed class DistinctPaths
        {
            private readonly HashSet<string> _set = [];

            public List<string> Items { get; } = [];

            public void AddRange(IEnumerable<string> paths)
            {
                foreach (var path in paths)
                {
                    Add(path);
                }
            }

            public void Add(string path)
            {
                if (_set.Add(path))
                {
                    if (Items.Count >= MaxPathCount)
                    {
                        throw new ExecutionError($"The query is too complex to process. Maximum number of field paths is {MaxPathCount}.");
                    }

                    Items.Add(path);
                }
            }
        }

        private static bool ShouldIncludeNode(ASTNode node, IResolveFieldContext context)
        {
            var directives = node is IHasDirectivesNode haveDirectives ? haveDirectives.Directives : null;

            if (directives != null)
            {
                var directive = directives.Find(context.Schema.Directives.Skip.Name);
                if (directive != null)
                {
                    var arg = context.Schema.Directives.Skip.Arguments!.Find("if")!;
                    var value = ExecutionHelper.CoerceValue(arg.ResolvedType!, directive.Arguments?.ValueFor(arg.Name), context.Variables, arg.DefaultValue).Value;
                    if (value is true)
                    {
                        return false;
                    }
                }

                directive = directives.Find(context.Schema.Directives.Include.Name);
                if (directive != null)
                {
                    var arg = context.Schema.Directives.Include.Arguments!.Find("if")!;
                    var value = ExecutionHelper.CoerceValue(arg.ResolvedType!, directive.Arguments?.ValueFor(arg.Name), context.Variables, arg.DefaultValue).Value;

                    return value is true;
                }
            }

            return true;
        }
    }
}
