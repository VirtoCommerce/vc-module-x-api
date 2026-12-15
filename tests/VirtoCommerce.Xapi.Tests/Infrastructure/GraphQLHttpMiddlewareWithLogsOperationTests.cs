using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using GraphQL;
using GraphQL.NewtonsoftJson;
using GraphQL.Server.Transports.AspNetCore;
using GraphQL.Transport;
using GraphQL.Types;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VirtoCommerce.Xapi.Core.Infrastructure;
using Xunit;

namespace VirtoCommerce.Xapi.Tests.Infrastructure
{
    /// <summary>
    /// The request telemetry describes the operation the server executed, taken from the parsed document,
    /// and every request except a pure introspection query is enriched (and therefore kept by the telemetry filter).
    /// </summary>
    public class GraphQLHttpMiddlewareWithLogsOperationTests
    {
        [Theory]
        [InlineData("query IntrospectionQuery { item }", "IntrospectionQuery", "query", "item")]
        [InlineData("mutation IntrospectionQuery { change }", "IntrospectionQuery", "mutation", "change")]
        [InlineData("query IntrospectionQuery { __typename item }", "IntrospectionQuery", "query", "__typename,item")]
        [InlineData("query Items { ...ItemFields } fragment ItemFields on Query { item }", "Items", "query", "item")]
        public async Task ExecuteRequestAsync_OperationThatIsNotIntrospection_IsEnriched(string query, string operationName, string expectedType, string expectedRootFields)
        {
            using var activity = StartActivity();

            await new TestMiddleware().ExecuteAsync(query, operationName);

            activity.GetTagItem("graphql.type").Should().Be("GraphQL");
            activity.DisplayName.Should().Be($"POST graphql/{operationName}");
            activity.GetTagItem("graphql.operation.name").Should().Be(operationName);
            activity.GetTagItem("graphql.operation.type").Should().Be(expectedType);
            activity.GetTagItem("graphql.operation.root_fields").Should().Be(expectedRootFields);
        }

        [Fact]
        public async Task ExecuteRequestAsync_UnnamedOperation_IsEnriched()
        {
            using var activity = StartActivity();

            await new TestMiddleware().ExecuteAsync("{ item }", operationName: null);

            activity.GetTagItem("graphql.type").Should().Be("GraphQL");
            activity.DisplayName.Should().Be("POST graphql");
            activity.GetTagItem("graphql.operation.type").Should().Be("query");
            activity.GetTagItem("graphql.operation.root_fields").Should().Be("item");
        }

        [Theory]
        [InlineData("query IntrospectionQuery { __schema { queryType { name } } }", "IntrospectionQuery")]
        [InlineData("query Schema { __type(name: \"Query\") { name } }", "Schema")]
        [InlineData("{ __schema { queryType { name } } }", null)]
        public async Task ExecuteRequestAsync_IntrospectionOnlyQuery_IsNotEnriched(string query, string operationName)
        {
            using var activity = StartActivity();

            await new TestMiddleware().ExecuteAsync(query, operationName);

            activity.GetTagItem("graphql.type").Should().BeNull();
            activity.DisplayName.Should().Be("test");
        }

        [Fact]
        public async Task ExecuteRequestAsync_InvalidDocument_IsEnrichedWithErrors()
        {
            using var activity = StartActivity();

            await new TestMiddleware().ExecuteAsync("query IntrospectionQuery { missing }", "IntrospectionQuery");

            activity.GetTagItem("graphql.type").Should().Be("GraphQL");
            activity.Status.Should().Be(ActivityStatusCode.Error);
        }

        private static Activity StartActivity()
        {
            // Activity.Current is set without any listener when started directly
            return new Activity("test").Start();
        }

        private sealed class TestSchema : Schema
        {
            public TestSchema()
            {
                var query = new ObjectGraphType { Name = "Query" };
                query.Field<StringGraphType>("item").Resolve(_ => "value");
                Query = query;

                var mutation = new ObjectGraphType { Name = "Mutation" };
                mutation.Field<StringGraphType>("change").Resolve(_ => "changed");
                Mutation = mutation;
            }
        }

        private sealed class SchemaDocumentExecuter : IDocumentExecuter<ISchema>
        {
            private readonly DocumentExecuter _executer = new();
            private readonly ISchema _schema = new TestSchema();

            public Task<ExecutionResult> ExecuteAsync(ExecutionOptions options)
            {
                options.Schema = _schema;
                return _executer.ExecuteAsync(options);
            }
        }

        private sealed class TestMiddleware()
            : GraphQLHttpMiddlewareWithLogs<ISchema>(
                _ => Task.CompletedTask,
                new GraphQLSerializer(),
                new SchemaDocumentExecuter(),
                Mock.Of<IServiceScopeFactory>(),
                new GraphQLHttpMiddlewareOptions(),
                Mock.Of<IHostApplicationLifetime>(x => x.ApplicationStopping == CancellationToken.None),
                NullLogger<GraphQLHttpMiddlewareWithLogs<ISchema>>.Instance)
        {
            public Task<ExecutionResult> ExecuteAsync(string query, string operationName)
            {
                var context = new DefaultHttpContext();
                context.Request.Method = HttpMethods.Post;
                context.Request.Path = "/graphql";

                var request = new GraphQLRequest { Query = query, OperationName = operationName };

                return ExecuteRequestAsync(context, request, new ServiceCollection().BuildServiceProvider(), new Dictionary<string, object>());
            }
        }
    }
}
