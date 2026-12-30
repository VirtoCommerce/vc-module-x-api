using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using GraphQL;
using GraphQL.Resolvers;
using GraphQL.Execution;
using GraphQL.Types;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VirtoCommerce.Platform.Core.Security.Captcha;
using VirtoCommerce.Xapi.Core.Infrastructure.Captcha;
using Xunit;

namespace VirtoCommerce.Xapi.Tests.Infrastructure
{
    public class CaptchaFieldExtensionsTests
    {
        [Fact]
        public async Task RequireCaptcha_RefusesBeforeTheResolver_WhenTheGuardAsksForCaptcha()
        {
            var resolverCalled = false;
            var field = CreateField(() => resolverCalled = true)
                .RequireCaptcha(storeId: ctx => "B2B-store", subject: ctx => "buyer@example.com");
            var guard = new Mock<ICaptchaGuard>();
            guard.Setup(x => x.CheckAsync(It.IsAny<CaptchaRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new CaptchaCheckResult { Status = CaptchaCheckStatus.Required, Provider = "Turnstile", SiteKey = "site" });

            var act = () => field.Resolver.ResolveAsync(CreateContext(guard.Object)).AsTask();

            var error = (await act.Should().ThrowAsync<CaptchaExecutionError>()).Which;
            error.Code.Should().Be(CaptchaConstants.ErrorCodes.Required);
            var info = new XapiErrorInfoProvider(new ErrorInfoProviderOptions { ExposeExtensions = true }).GetInfo(error);
            info.Extensions["captcha"].Should().BeAssignableTo<IDictionary<string, object>>().Which["siteKey"].Should().Be("site");
            info.Extensions["code"].Should().Be(CaptchaConstants.ErrorCodes.Required);
            resolverCalled.Should().BeFalse();
            guard.Verify(x => x.CheckAsync(It.Is<CaptchaRequest>(r =>
                r.Operation == "requestRegistration" && r.ScopeType == "Store" && r.ScopeId == "B2B-store" && r.Subject == "buyer@example.com"), It.IsAny<CancellationToken>()));
        }

        [Fact]
        public async Task RequireCaptcha_RunsTheResolver_WhenCaptchaIsNotRequired()
        {
            var resolverCalled = false;
            var field = CreateField(() => resolverCalled = true).RequireCaptcha();
            var guard = new Mock<ICaptchaGuard>();
            guard.Setup(x => x.CheckAsync(It.IsAny<CaptchaRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(CaptchaCheckResult.NotRequired);

            var result = await field.Resolver.ResolveAsync(CreateContext(guard.Object));

            result.Should().Be("ok");
            resolverCalled.Should().BeTrue();
            guard.Verify(x => x.CheckAsync(It.Is<CaptchaRequest>(r => r.ScopeType == null), It.IsAny<CancellationToken>()));
        }

        [Fact]
        public async Task RequireCaptcha_KeepsTheStoreScope_WhenTheRequestLeavesTheStoreOut()
        {
            var field = CreateField(() => { }).RequireCaptcha(storeIdPath: "command.storeId", subjectPath: null);
            var guard = new Mock<ICaptchaGuard>();
            guard.Setup(x => x.CheckAsync(It.IsAny<CaptchaRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(CaptchaCheckResult.NotRequired);

            await field.Resolver.ResolveAsync(CreateContext(guard.Object));

            guard.Verify(x => x.CheckAsync(It.Is<CaptchaRequest>(r => r.ScopeType == "Store" && r.ScopeId == null), It.IsAny<CancellationToken>()));
        }

        [Fact]
        public void ErrorInfoProvider_UsesTheOptionsConfiguredByOtherModules()
        {
            var services = new ServiceCollection();
            services.AddGraphQL(builder => builder
                .AddErrorInfoProvider((options, _) => options.ExposeExtensions = true)
                .AddErrorInfoProvider<XapiErrorInfoProvider>());
            services.Configure<ErrorInfoProviderOptions>(options => options.ExposeCode = false);

            var provider = services.BuildServiceProvider().GetRequiredService<IErrorInfoProvider>();
            var info = provider.GetInfo(new CaptchaExecutionError(new CaptchaCheckResult { Status = CaptchaCheckStatus.Required }));

            provider.Should().BeOfType<XapiErrorInfoProvider>();
            info.Extensions.Should().ContainKey("captcha").And.NotContainKey("code");
        }

        [Fact]
        public async Task RequireCaptcha_WorksWithoutAGuard()
        {
            var field = CreateField(() => { }).RequireCaptcha();

            var result = await field.Resolver.ResolveAsync(CreateContext(guard: null));

            result.Should().Be("ok");
        }

        [Fact]
        public void GetArgumentPathValue_ReadsDictionariesAndTypedCommands()
        {
            var context = new ResolveFieldContext
            {
                Arguments = new Dictionary<string, ArgumentValue>
                {
                    ["command"] = new(new Dictionary<string, object>
                    {
                        ["storeId"] = "B2B-store",
                        ["account"] = new Dictionary<string, object> { ["email"] = "buyer@example.com" },
                    }, ArgumentSource.Literal),
                    ["typed"] = new(new TypedCommand { LoginOrEmail = "admin" }, ArgumentSource.Literal),
                },
            };

            context.GetArgumentPathValue("command.storeId").Should().Be("B2B-store");
            context.GetArgumentPathValue("Command.Account.Email").Should().Be("buyer@example.com");
            context.GetArgumentPathValue("typed.loginOrEmail").Should().Be("admin");
            context.GetArgumentPathValue("command.missing.value").Should().BeNull();
        }

        private sealed class TypedCommand
        {
            public string LoginOrEmail { get; set; }
        }

        private static FieldType CreateField(System.Action onResolve)
        {
            return new FieldType
            {
                Name = "requestRegistration",
                Resolver = new FuncFieldResolver<object>(_ =>
                {
                    onResolve();
                    return "ok";
                }),
            };
        }

        private static ResolveFieldContext CreateContext(ICaptchaGuard guard)
        {
            var services = new ServiceCollection();
            if (guard != null)
            {
                services.AddSingleton(guard);
            }

            return new ResolveFieldContext
            {
                RequestServices = services.BuildServiceProvider(),
                Arguments = new Dictionary<string, ArgumentValue>(),
            };
        }
    }
}
