using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using GraphQL;
using GraphQL.Types;
using GraphQL.Validation;
using GraphQLParser;
using GraphQLParser.AST;
using VirtoCommerce.Xapi.Core.Extensions;
using Xunit;

namespace VirtoCommerce.Xapi.Tests.Extensions
{
    public class AstFieldExtensionsTests
    {
        [Fact]
        public void GetAllNodesPaths_FragmentsAndDirectives_ReturnsDistinctPathsInDocumentOrder()
        {
            const string query = """
                query {
                  product {
                    id
                    ...Prices
                    name @skip(if: true)
                    ... on Product { code }
                    images { url ...ImageInfo }
                    alias: images { url }
                  }
                }
                fragment Prices on Product { price { actual list } id }
                fragment ImageInfo on Image { name }
                """;

            var paths = GetPaths(query);

            paths.Should().Equal(
                "product.id",
                "product.price.actual",
                "product.price.list",
                "product.code",
                "product.images.url",
                "product.images.name");
        }

        [Fact(Timeout = 30000)]
        public async Task GetAllNodesPaths_AliasedFragmentChain_DoesNotEnumerateEveryCopy()
        {
            // 8 chained fragments with 10 aliased copies of the same field each:
            // walking every copy separately means 10^8 paths.
            var query = BuildFragmentChain(depth: 8, fieldNames: Enumerable.Range(1, 10).Select(i => $"a{i}: child").ToArray());

            var paths = await Task.Run(() => GetPaths(query));

            paths.Should().ContainSingle().Which.Should().Be("root" + string.Concat(Enumerable.Repeat(".child", 8)) + ".id");
        }

        [Fact(Timeout = 30000)]
        public async Task GetAllNodesPaths_TooManyDistinctPaths_Throws()
        {
            // 2^20 distinct paths
            var query = BuildFragmentChain(depth: 20, fieldNames: ["left", "right"]);

            var act = () => Task.Run(() => GetPaths(query));

            await act.Should().ThrowAsync<ExecutionError>();
        }

        [Fact]
        public void GetAllNodesPaths_CancelledRequest_Throws()
        {
            var query = BuildFragmentChain(depth: 3, fieldNames: ["left", "right"]);
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var act = () => GetPaths(query, cts.Token);

            act.Should().Throw<OperationCanceledException>();
        }

        private static string BuildFragmentChain(int depth, string[] fieldNames)
        {
            var builder = new StringBuilder("query { root { ...F1 } }\n");

            for (var i = 1; i <= depth; i++)
            {
                var selection = string.Join(" ", fieldNames.Select(x => $"{x} {{ ...F{i + 1} }}"));
                builder.AppendLine($"fragment F{i} on T {{ {selection} }}");
            }

            builder.AppendLine($"fragment F{depth + 1} on T {{ id }}");

            return builder.ToString();
        }

        private static Schema CreateSchema()
        {
            var query = new ObjectGraphType { Name = "Query" };
            query.Field<StringGraphType>("dummy");

            var schema = new Schema { Query = query };
            schema.Initialize();

            return schema;
        }

        private static string[] GetPaths(string query, CancellationToken cancellationToken = default)
        {
            var document = Parser.Parse(query);
            var operation = document.Definitions.OfType<GraphQLOperationDefinition>().First();
            var rootField = operation.SelectionSet.Selections.OfType<GraphQLField>().First();

            var context = new ResolveFieldContext
            {
                Document = document,
                Schema = CreateSchema(),
                Variables = Variables.None,
                CancellationToken = cancellationToken,
            };

            return new[] { (rootField, (FieldType)null) }.GetAllNodesPaths(context).ToArray();
        }
    }
}
