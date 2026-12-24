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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Xapi.Core;
using VirtoCommerce.Xapi.Core.Extensions;
using VirtoCommerce.Xapi.Core.Models;
using Xunit;

namespace VirtoCommerce.Xapi.Tests.Infrastructure;

/// <summary>
/// Sends requests through UseSchemaGraphQL with VirtoCommerce:GraphQLPlayground:RequireAuthorization on.
/// </summary>
public sealed class PlaygroundAuthorizationTests : IAsyncLifetime
{
    private const string PlaygroundPath = "/ui/graphiql";
    private const string PlaygroundContent = "playground-test-page";
    private const string CookieAuthenticationType = "Identity.Application";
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
        if (_host != null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }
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
    [InlineData("{ isAuthenticated }")]
    [InlineData("{ __schema { queryType { name } } }")]
    public async Task GraphQL_Anonymous_IsNotAffected(string query)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/graphql")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { query }), Encoding.UTF8, "application/json"),
        };

        using var response = await SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("\"data\"").And.NotContain("\"errors\"");
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, string authenticationType = null, bool hasPermission = false, bool isCustomer = false)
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

    private static Task<IHost> CreateHostAsync()
    {
        const string scheme = "Test";

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string> { ["VirtoCommerce:GraphQLPlayground:RequireAuthorization"] = "true" })
            .Build();

        return new HostBuilder()
            .ConfigureWebHost(webBuilder => webBuilder
                // The Newtonsoft.Json serializer reads the request body synchronously; the platform allows it too
                .UseTestServer(options => options.AllowSynchronousIO = true)
                .ConfigureServices(services =>
                {
                    services.AddAuthentication(scheme).AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(scheme, _ => { });
                    services.AddAuthorizationBuilder()
                        // Like in the platform: the default policy refuses customers
                        .SetDefaultPolicy(new AuthorizationPolicyBuilder()
                            .RequireAuthenticatedUser()
                            .RequireAssertion(x => !x.User.HasClaim(TestAuthenticationHandler.CustomerClaim, "true"))
                            .Build())
                        .AddPolicy(PlatformConstants.Security.Permissions.DeveloperToolsAccess, x => x.RequireClaim(TestAuthenticationHandler.PermissionClaim));

                    services.Configure<GraphQLPlaygroundOptions>(configuration.GetSection(ModuleConstants.ConfigKeys.GraphQlPlayground));
                    services.AddTransient<Func<GraphiQLOptions>>(_ => () => new GraphiQLOptions
                    {
                        IndexStream = _ => new MemoryStream(Encoding.UTF8.GetBytes(PlaygroundContent)),
                    });

                    services.AddGraphQL(builder => builder
                        .AddNewtonsoftJson()
                        .AddSchema(CreateSchema()));
                })
                .Configure(app =>
                {
                    app.UseAuthentication();
                    app.UseSchemaGraphQL<ISchema>();
                }))
            .StartAsync();
    }

    private static Schema CreateSchema()
    {
        var query = new ObjectGraphType { Name = "Query" };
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
