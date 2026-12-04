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

            await act.Should().ThrowAsync<ExecutionError>().WithMessage("*number of field paths*");
        }

        [Fact]
        public void GetAllNodesPaths_TooDeepQuery_Throws()
        {
            var query = BuildFragmentChain(depth: 110, fieldNames: ["child"]);

            var act = () => GetPaths(query);

            act.Should().Throw<ExecutionError>().WithMessage("*too deep*");
        }

        [Theory]
        [InlineData(true, new[] { "product.id", "product.name" })]
        [InlineData(false, new[] { "product.id" })]
        public void GetAllNodesPaths_IncludeDirectiveWithVariable_FollowsVariable(bool include, string[] expected)
        {
            const string query = """
                query ($withName: Boolean!) {
                  product { id ...Name }
                }
                fragment Name on Product { name @include(if: $withName) }
                """;

            var variables = new Variables();
            variables.Add(new Variable("withName", null!) { Value = include, IsDefault = false });

            var paths = GetPaths(query, variables: variables);

            paths.Should().Equal(expected);
        }

        [Fact]
        public void GetAllNodesPaths_NoContext_ReturnsRootFieldNames()
        {
            var document = Parser.Parse("query { product { id name } }");
            var rootField = document.Definitions.OfType<GraphQLOperationDefinition>().First().SelectionSet.Selections.OfType<GraphQLField>().First();

            var paths = new[] { (rootField, (FieldType)null) }.GetAllNodesPaths(null).ToArray();

            paths.Should().Equal("product");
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

        private static string[] GetPaths(string query, CancellationToken cancellationToken = default, Variables variables = null)
        {
            var document = Parser.Parse(query);
            var operation = document.Definitions.OfType<GraphQLOperationDefinition>().First();
            var rootField = operation.SelectionSet.Selections.OfType<GraphQLField>().First();

            var context = new ResolveFieldContext
            {
                Document = document,
                Schema = CreateSchema(),
                Variables = variables ?? Variables.None,
                CancellationToken = cancellationToken,
            };

            return new[] { (rootField, (FieldType)null) }.GetAllNodesPaths(context).ToArray();
        }
    }
}
