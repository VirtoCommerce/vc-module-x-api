using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using GraphQL;
using GraphQL.NewtonsoftJson;
using GraphQL.Server.Transports.AspNetCore;
using GraphQL.Types;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VirtoCommerce.Platform.Core.Security.Captcha;
using VirtoCommerce.Xapi.Core.Infrastructure;
using VirtoCommerce.Xapi.Core.Infrastructure.Captcha;
using Xunit;

namespace VirtoCommerce.Xapi.Tests.Infrastructure;

/// <summary>
/// The status code of a response with captcha refusals: 403 or 503 only when nothing in the request ran.
/// </summary>
public class GraphQLHttpMiddlewareWithLogsCaptchaTests
{
    [Theory]
    [InlineData("mutation { required }", StatusCodes.Status403Forbidden, "required")]
    [InlineData("mutation { a: required b: required }", StatusCodes.Status403Forbidden, "required")]
    [InlineData("mutation { __typename required }", StatusCodes.Status403Forbidden, "required")]
    [InlineData("mutation { required unavailable }", StatusCodes.Status503ServiceUnavailable, "unavailable")]
    [InlineData("mutation { change required }", StatusCodes.Status200OK, "")]
    [InlineData("mutation { a: required change }", StatusCodes.Status200OK, "")]
    [InlineData("mutation { changeWithoutResult required }", StatusCodes.Status200OK, "")]
    [InlineData("mutation { change }", StatusCodes.Status200OK, "")]
    [InlineData("mutation { fail required }", StatusCodes.Status200OK, "")]
    public async Task WriteJsonResponseAsync_ReturnsRefusalStatus_OnlyWhenNothingRan(string query, int expectedStatus, string expectedHeader)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var result = await new DocumentExecuter().ExecuteAsync(x =>
        {
            x.Schema = new TestSchema();
            x.Query = query;
        });

        await new TestMiddleware().WriteAsync(context, result);

        context.Response.StatusCode.Should().Be(expectedStatus);
        context.Response.Headers[CaptchaConstants.ResultHeaderName].ToString().Should().Be(expectedHeader);
    }

    [Theory]
    [InlineData("mutation { required }", "required")]
    [InlineData("mutation { unavailable }", "unavailable")]
    [InlineData("mutation { change }", "")]
    public async Task ABatch_Keeps200_AndNamesTheRefusalInTheHeader(string secondQuery, string expectedHeader)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var results = new List<ExecutionResult>();
        foreach (var query in new[] { "{ item }", secondQuery })
        {
            results.Add(await new DocumentExecuter().ExecuteAsync(x =>
            {
                x.Schema = new TestSchema();
                x.Query = query;
            }));
        }

        await new TestMiddleware().WriteBatchAsync(context, results);

        context.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        context.Response.Headers[CaptchaConstants.ResultHeaderName].ToString().Should().Be(expectedHeader);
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
            mutation.Field<StringGraphType>("changeWithoutResult").Resolve(_ => null);
            mutation.Field<StringGraphType>("fail").Resolve(_ => throw new ExecutionError("Boom"));
            mutation.Field<StringGraphType>("required").Resolve(_ => throw CreateError(CaptchaCheckStatus.Required));
            mutation.Field<StringGraphType>("unavailable").Resolve(_ => throw CreateError(CaptchaCheckStatus.Unavailable));
            Mutation = mutation;
        }

        private static CaptchaExecutionError CreateError(CaptchaCheckStatus status)
        {
            return new CaptchaExecutionError(new CaptchaCheckResult { Status = status });
        }
    }

    private sealed class TestMiddleware()
        : GraphQLHttpMiddlewareWithLogs<ISchema>(
            _ => Task.CompletedTask,
            new GraphQLSerializer(),
            Mock.Of<IDocumentExecuter<ISchema>>(),
            Mock.Of<IServiceScopeFactory>(),
            new GraphQLHttpMiddlewareOptions(),
            Mock.Of<IHostApplicationLifetime>(x => x.ApplicationStopping == CancellationToken.None),
            NullLogger<GraphQLHttpMiddlewareWithLogs<ISchema>>.Instance)
    {
        public Task WriteAsync(HttpContext context, ExecutionResult result)
        {
            return WriteJsonResponseAsync(context, result);
        }

        public Task WriteBatchAsync(HttpContext context, IList<ExecutionResult> results)
        {
            return WriteJsonResponseAsync(context, HttpStatusCode.OK, results);
        }
    }
}
