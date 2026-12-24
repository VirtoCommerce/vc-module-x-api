using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using GraphQL;
using GraphQL.Server.Ui.GraphiQL;
using GraphQL.Types;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Xapi.Core.Extensions;
using VirtoCommerce.Xapi.Core.Infrastructure.Validation;
using VirtoCommerce.Xapi.Core.Models;
using VirtoCommerce.Xapi.Data.Extensions;
using VirtoCommerce.Xapi.Data.Security;
using Xunit;

namespace VirtoCommerce.Xapi.Tests.Infrastructure;

/// <summary>
/// Sends requests through UseSchemaGraphQL with VirtoCommerce:GraphQLPlayground:RequireAuthorization on.
/// </summary>
public class PlaygroundAuthorizationTests : IAsyncLifetime
{
    private const string PlaygroundPath = "/ui/graphiql";
    private const string PlaygroundContent = "playground-test-page";
    private const string CookieAuthenticationType = "Identity.Application";
    private const string BearerAuthenticationType = "Bearer";
    private const string TypeHeader = "X-Test-Authentication-Type";
    private const string PermissionHeader = "X-Test-Permission";
    private const string CustomerHeader = "X-Test-Customer";

    private IHost _host;

    public async Task InitializeAsync()
    {
        _host = await CreateHostAsync();
    }

    public async Task DisposeAsync()
    {
        await _host.StopAsync();
        _host.Dispose();
    }

    [Theory]
    [InlineData(PlaygroundPath)]
    [InlineData("/UI/GraphiQL")]
    public async Task Playground_Anonymous_IsChallenged(string path)
    {
        using var response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, path));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.CacheControl.NoStore.Should().BeTrue();
        (await response.Content.ReadAsStringAsync()).Should().NotContain(PlaygroundContent);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Playground_SignedInUserFailingThePolicy_IsForbidden(bool hasPermission, bool isCustomer)
    {
        using var response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, PlaygroundPath), CookieAuthenticationType, hasPermission, isCustomer);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync()).Should().NotContain(PlaygroundContent);
    }

    [Fact]
    public async Task Playground_AuthorizedUser_IsServed()
    {
        using var response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, PlaygroundPath), CookieAuthenticationType, hasPermission: true);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain(PlaygroundContent);
    }

    [Theory]
    [InlineData("{ __schema { types { name } } }")]
    [InlineData("{ __type(name: \"Query\") { name } }")]
    [InlineData("{ secret renamed: __schema { types { name } } }")]
    [InlineData("query { ...F } fragment F on Query { __schema { types { name } } }")]
    [InlineData("{ ... on Query { ... { __type(name: \"Query\") { name } } } }")]
    [InlineData("query A { secret } query B { __schema { types { name } } }", "B")]
    public async Task Introspection_Anonymous_IsRejected(string query, string operationName = null)
    {
        using var result = await QueryAsync(query, operationName: operationName);

        ShouldRejectIntrospection(result);
    }

    [Theory]
    [InlineData(BearerAuthenticationType, false, false)]
    [InlineData(BearerAuthenticationType, true, true)]
    [InlineData(CookieAuthenticationType, false, false)]
    [InlineData(CookieAuthenticationType, true, true)]
    public async Task Introspection_SignedInUserFailingThePolicy_IsRejected(string authenticationType, bool hasPermission, bool isCustomer)
    {
        using var result = await QueryAsync("{ __schema { types { name } } }", authenticationType, hasPermission, isCustomer);

        ShouldRejectIntrospection(result);
    }

    [Theory]
    [InlineData(BearerAuthenticationType)]
    // The playground page sends the back office cookie
    [InlineData(CookieAuthenticationType)]
    public async Task Introspection_AuthorizedUser_IsAllowed(string authenticationType)
    {
        using var result = await QueryAsync("{ __schema { queryType { name } } }", authenticationType, hasPermission: true);

        result.RootElement.TryGetProperty("errors", out _).Should().BeFalse();
        result.RootElement.GetProperty("data").GetProperty("__schema").GetProperty("queryType").GetProperty("name").GetString().Should().Be("Query");
    }

    [Fact]
    public async Task Operation_ForbiddenAuthenticationType_StillRunsAsAnonymous()
    {
        using var result = await QueryAsync("{ isAuthenticated }", CookieAuthenticationType, hasPermission: true);

        result.RootElement.GetProperty("data").GetProperty("isAuthenticated").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Operation_Anonymous_WorksWithTypeName()
    {
        using var result = await QueryAsync("{ __typename secret }");

        result.RootElement.TryGetProperty("errors", out _).Should().BeFalse();
        result.RootElement.GetProperty("data").GetProperty("__typename").GetString().Should().Be("Query");
    }

    private static void ShouldRejectIntrospection(JsonDocument result)
    {
        result.RootElement.TryGetProperty("data", out _).Should().BeFalse();
        result.RootElement.GetProperty("errors")[0].GetProperty("extensions").GetProperty("code").GetString().Should().Be("NO_INTROSPECTION");
    }

    private async Task<JsonDocument> QueryAsync(string query, string authenticationType = null, bool hasPermission = false, bool isCustomer = false, string operationName = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/graphql")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { query, operationName }), Encoding.UTF8, "application/json"),
        };

        using var response = await SendAsync(request, authenticationType, hasPermission, isCustomer);

        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, string authenticationType = null, bool hasPermission = false, bool isCustomer = false)
    {
        using (request)
        {
            if (authenticationType != null)
            {
                request.Headers.Add(TypeHeader, authenticationType);
            }

            if (hasPermission)
            {
                request.Headers.Add(PermissionHeader, "true");
            }

            if (isCustomer)
            {
                request.Headers.Add(CustomerHeader, "true");
            }

            using var client = _host.GetTestClient();

            return await client.SendAsync(request);
        }
    }

    private static Task<IHost> CreateHostAsync()
    {
        const string scheme = "Test";

        return new HostBuilder()
            .ConfigureWebHost(webBuilder => webBuilder
                // The Newtonsoft.Json serializer reads the request body synchronously; the platform allows it too
                .UseTestServer(options => options.AllowSynchronousIO = true)
                .ConfigureServices(services =>
                {
                    services.AddAuthentication(scheme).AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(scheme, _ => { });
                    services.AddAuthorization(options =>
                    {
                        // Like in the platform: the default policy refuses customers
                        options.DefaultPolicy = new AuthorizationPolicyBuilder()
                            .RequireAuthenticatedUser()
                            .RequireAssertion(x => !x.User.HasClaim(TestAuthenticationHandler.CustomerClaim, "true"))
                            .Build();
                        options.AddPolicy(PlatformConstants.Security.Permissions.DeveloperToolsAccess, x => x.RequireClaim(TestAuthenticationHandler.PermissionClaim));
                    });

                    services.AddHttpContextAccessor();
                    services.Configure<GraphQLPlaygroundOptions>(options => options.RequireAuthorization = true);
                    services.Configure<GraphQLOptions>(options => options.ForbiddenAuthenticationTypes = [CookieAuthenticationType]);
                    services.AddScoped<AuthenticationFilterMiddleware>();
                    services.AddTransient<Func<GraphiQLOptions>>(_ => () => new GraphiQLOptions
                    {
                        IndexStream = _ => new MemoryStream(Encoding.UTF8.GetBytes(PlaygroundContent)),
                    });

                    services.AddGraphQL(builder => builder
                        .AddNewtonsoftJson()
                        .AddSchema(CreateSchema())
                        .AddValidationRule<IntrospectionAuthorizationRule>(true));
                })
                .Configure(app =>
                {
                    app.UseAuthentication();
                    app.UseAuthenticationFilter();
                    app.UseSchemaGraphQL<ISchema>();
                }))
            .StartAsync();
    }

    private static Schema CreateSchema()
    {
        var query = new ObjectGraphType { Name = "Query" };
        query.Field<StringGraphType>("secret").Resolve(_ => "value");
        query.Field<BooleanGraphType>("isAuthenticated").Resolve(context => context.User?.Identity?.IsAuthenticated == true);

        return new Schema { Query = query };
    }

    private sealed class TestAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string PermissionClaim = "test-permission";
        public const string CustomerClaim = "test-customer";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(TypeHeader, out var authenticationType))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var claims = new List<Claim>();

            if (Request.Headers.ContainsKey(PermissionHeader))
            {
                claims.Add(new Claim(PermissionClaim, "true"));
            }

            if (Request.Headers.ContainsKey(CustomerHeader))
            {
                claims.Add(new Claim(CustomerClaim, "true"));
            }

            var identity = new ClaimsIdentity(claims, authenticationType.ToString());

            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
