using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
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

namespace VirtoCommerce.Xapi.Tests.Infrastructure;

/// <summary>
/// The request telemetry describes the operations the server received, taken from the parsed document, and every
/// request except an error-free introspection query is enriched (and therefore kept by the telemetry filter).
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
    public async Task ExecuteRequestAsync_NameOnlyInDocument_IsTakenFromDocument()
    {
        using var activity = StartActivity();

        await new TestMiddleware().ExecuteAsync("query Items { item }", operationName: null);

        activity.DisplayName.Should().Be("POST graphql/Items");
        activity.GetTagItem("graphql.operation.name").Should().Be("Items");
        activity.GetTagItem("graphql.request.operation_name").Should().BeNull();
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
    public async Task ExecuteRequestAsync_IntrospectionWithErrors_IsEnrichedWithErrors()
    {
        using var activity = StartActivity();
        var executer = new ParsedResultExecuter(new ExecutionError("Boom") { Code = "BOOM" });

        await new TestMiddleware(executer).ExecuteAsync("query IntrospectionQuery { __schema { queryType { name } } }", "IntrospectionQuery");

        activity.GetTagItem("graphql.type").Should().Be("GraphQL");
        activity.GetTagItem("graphql.error.codes").Should().Be("BOOM");
        activity.Status.Should().Be(ActivityStatusCode.Error);
    }

    [Fact]
    public async Task ExecuteRequestAsync_ValidationFails_KeepsOperationFromDocument()
    {
        using var activity = StartActivity();

        // the executer returns the validation errors without the operation
        await new TestMiddleware().ExecuteAsync("query IntrospectionQuery { missing }", "IntrospectionQuery");

        activity.GetTagItem("graphql.type").Should().Be("GraphQL");
        activity.DisplayName.Should().Be("POST graphql/IntrospectionQuery");
        activity.GetTagItem("graphql.operation.type").Should().Be("query");
        activity.GetTagItem("graphql.operation.root_fields").Should().Be("missing");
        activity.GetTagItem("graphql.request.operation_name").Should().BeNull();
        activity.Status.Should().Be(ActivityStatusCode.Error);
    }

    [Theory]
    [InlineData("query Items { item }", "Other")]
    [InlineData("query {", "Broken")]
    [InlineData("query A { item } query B { item }", null)]
    public async Task ExecuteRequestAsync_OperationUnknown_RecordsNeutralNameAndRequestedName(string query, string operationName)
    {
        using var activity = StartActivity();

        await new TestMiddleware().ExecuteAsync(query, operationName);

        activity.GetTagItem("graphql.type").Should().Be("GraphQL");
        activity.DisplayName.Should().Be("POST graphql");
        activity.GetTagItem("http.route").Should().Be("graphql");
        activity.GetTagItem("graphql.operation.name").Should().BeNull();
        activity.GetTagItem("graphql.request.operation_name").Should().Be(operationName);
        activity.Status.Should().Be(ActivityStatusCode.Error);
    }

    [Fact]
    public async Task ExecuteRequestAsync_ExecuterThrows_IsEnrichedFromRequestDocument()
    {
        using var activity = StartActivity();

        var act = () => new TestMiddleware(new ThrowingExecuter()).ExecuteAsync("mutation Change { change }", "Change");

        await act.Should().ThrowAsync<InvalidOperationException>();
        activity.GetTagItem("graphql.type").Should().Be("GraphQL");
        activity.DisplayName.Should().Be("POST graphql/Change");
        activity.GetTagItem("graphql.operation.type").Should().Be("mutation");
        activity.GetTagItem("graphql.operation.root_fields").Should().Be("change");
    }

    [Fact]
    public async Task ExecuteRequestAsync_DocumentDeeperThanParserLimit_ReturnsErrorsAndIsEnriched()
    {
        using var activity = StartActivity();
        const int depth = 200;
        var query = string.Concat(Enumerable.Repeat("{ item ", depth)) + new string('}', depth);

        var result = await new TestMiddleware().ExecuteAsync(query, operationName: null);

        result.Errors.Should().NotBeNullOrEmpty();
        activity.GetTagItem("graphql.type").Should().Be("GraphQL");
        activity.DisplayName.Should().Be("POST graphql");
        activity.Status.Should().Be(ActivityStatusCode.Error);
    }

    [Fact]
    public async Task ExecuteRequestAsync_EnrichmentFails_ReturnsTheResult()
    {
        using var activity = StartActivity();

        var result = await new FailingEnrichmentMiddleware().ExecuteAsync("query Items { item }", "Items");

        result.Errors.Should().BeNullOrEmpty();
        result.Executed.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteRequestAsync_Batch_DescribesAllOperations(bool queryFirst)
    {
        using var activity = StartActivity();
        var middleware = new TestMiddleware();
        var context = TestMiddleware.CreateContext();
        var operations = new List<(string Query, string Name)>
        {
            ("mutation Change { change }", "Change"),
            ("query Items { item }", "Items"),
        };

        if (queryFirst)
        {
            operations.Reverse();
        }

        foreach (var (query, name) in operations)
        {
            await middleware.ExecuteAsync(query, name, context);
        }

        activity.DisplayName.Should().Be("POST graphql/Change,Items");
        activity.GetTagItem("graphql.operation.name").Should().Be("Change,Items");
        activity.GetTagItem("graphql.operation.type").Should().Be("mutation,query");
        activity.GetTagItem("graphql.operation.root_fields").Should().Be("change,item");
        activity.GetTagItem("graphql.batch.size").Should().Be(2);
    }

    [Fact]
    public async Task ExecuteRequestAsync_BatchInParallel_DescribesAllOperations()
    {
        using var activity = StartActivity();
        var middleware = new TestMiddleware();
        var context = TestMiddleware.CreateContext();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
            i % 2 == 0
                ? middleware.ExecuteAsync($"mutation Change{i} {{ change }}", $"Change{i}", context)
                : middleware.ExecuteAsync($"query Items{i} {{ item }}", $"Items{i}", context)));

        activity.GetTagItem("graphql.operation.type").Should().Be("mutation,query");
        activity.GetTagItem("graphql.operation.root_fields").Should().Be("change,item");
        activity.GetTagItem("graphql.batch.size").Should().Be(8);
        ((string)activity.GetTagItem("graphql.operation.name")).Split(',').Should().HaveCount(8);
    }

    [Fact]
    public async Task ExecuteRequestAsync_BatchWithNamedThenUnnamed_KeepsTheName()
    {
        using var activity = StartActivity();
        var middleware = new TestMiddleware();
        var context = TestMiddleware.CreateContext();

        await middleware.ExecuteAsync("query Items { item }", "Items", context);
        await middleware.ExecuteAsync("{ item }", null, context);

        activity.GetTagItem("graphql.operation.name").Should().Be("Items");
        activity.DisplayName.Should().Be("POST graphql/Items");
    }

    [Fact]
    public async Task ExecuteRequestAsync_GetRequest_UsesTheRequestMethod()
    {
        using var activity = StartActivity();
        var middleware = new TestMiddleware();
        var context = TestMiddleware.CreateContext(HttpMethods.Get);

        await middleware.ExecuteAsync("query Items { item }", "Items", context);

        activity.DisplayName.Should().Be("GET graphql/Items");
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

    private sealed class ThrowingExecuter : IDocumentExecuter<ISchema>
    {
        public Task<ExecutionResult> ExecuteAsync(ExecutionOptions options)
        {
            throw new InvalidOperationException("Executer failed");
        }
    }

    /// <summary>
    /// Returns the parsed document and operation with the given errors, as the executer does for an error during execution.
    /// </summary>
    private sealed class ParsedResultExecuter(params ExecutionError[] errors) : IDocumentExecuter<ISchema>
    {
        public Task<ExecutionResult> ExecuteAsync(ExecutionOptions options)
        {
            var document = GraphQLParser.Parser.Parse(options.Query);
            var result = new ExecutionResult
            {
                Document = document,
                Operation = document.Definitions.OfType<GraphQLParser.AST.GraphQLOperationDefinition>().First(),
                Errors = [],
            };

            foreach (var error in errors)
            {
                result.Errors.Add(error);
            }

            return Task.FromResult(result);
        }
    }

    private sealed class FailingEnrichmentMiddleware()
        : GraphQLHttpMiddlewareWithLogs<ISchema>(
            _ => Task.CompletedTask,
            new GraphQLSerializer(),
            new SchemaDocumentExecuter(),
            Mock.Of<IServiceScopeFactory>(),
            new GraphQLHttpMiddlewareOptions(),
            Mock.Of<IHostApplicationLifetime>(x => x.ApplicationStopping == CancellationToken.None),
            NullLogger<GraphQLHttpMiddlewareWithLogs<ISchema>>.Instance)
    {
        protected override void EnrichActivity(Activity activity, HttpContext context, GraphQLRequest request, ExecutionResult result)
        {
            throw new InvalidOperationException("Telemetry failed");
        }

        public Task<ExecutionResult> ExecuteAsync(string query, string operationName)
        {
            var request = new GraphQLRequest { Query = query, OperationName = operationName };

            return ExecuteRequestAsync(TestMiddleware.CreateContext(), request, new ServiceCollection().BuildServiceProvider(), new Dictionary<string, object>());
        }
    }

    private sealed class TestMiddleware(IDocumentExecuter<ISchema> documentExecuter = null)
        : GraphQLHttpMiddlewareWithLogs<ISchema>(
            _ => Task.CompletedTask,
            new GraphQLSerializer(),
            documentExecuter ?? new SchemaDocumentExecuter(),
            Mock.Of<IServiceScopeFactory>(),
            new GraphQLHttpMiddlewareOptions(),
            Mock.Of<IHostApplicationLifetime>(x => x.ApplicationStopping == CancellationToken.None),
            NullLogger<GraphQLHttpMiddlewareWithLogs<ISchema>>.Instance)
    {
        public static DefaultHttpContext CreateContext(string method = null)
        {
            var context = new DefaultHttpContext();
            context.Request.Method = method ?? HttpMethods.Post;
            context.Request.Path = "/graphql";

            return context;
        }

        public Task<ExecutionResult> ExecuteAsync(string query, string operationName, HttpContext context = null)
        {
            var request = new GraphQLRequest { Query = query, OperationName = operationName };

            return ExecuteRequestAsync(context ?? CreateContext(), request, new ServiceCollection().BuildServiceProvider(), new Dictionary<string, object>());
        }
    }
}
