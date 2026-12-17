using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using GraphQL;
using GraphQL.Execution;
using GraphQL.Types;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VirtoCommerce.Xapi.Core.BaseQueries;
using VirtoCommerce.Xapi.Core.Helpers;
using Xunit;

namespace VirtoCommerce.Xapi.Tests.BaseQueries
{
    public class CommandBuilderTests
    {
        [Fact]
        public async Task Resolve_NullCommand_ThrowsValidationError()
        {
            var mediatorMock = new Mock<IMediator>(MockBehavior.Strict);

            var services = new ServiceCollection();
            services.AddSingleton(mediatorMock.Object);
            var provider = services.BuildServiceProvider();

            var sut = new TestCommandBuilder(Mock.Of<IAuthorizationService>());
            var context = new ResolveFieldContext<object>
            {
                RequestServices = provider,
                Arguments = new Dictionary<string, ArgumentValue>(),
            };

            var act = () => sut.InvokeResolve(context);

            var exception = await act.Should().ThrowAsync<ExecutionError>();
            exception.Which.Code.Should().Be(Constants.ValidationErrorCode);
            mediatorMock.Verify(x => x.Send(It.IsAny<IRequest<TestResponse>>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        private sealed class TestResponse
        {
            public string Value { get; set; }
        }

        private sealed class TestCommand : IRequest<TestResponse>
        {
            public string Value { get; set; }
        }

        private sealed class TestCommandInputType : InputObjectGraphType<TestCommand>
        {
        }

        private sealed class TestCommandBuilder : CommandBuilder<TestCommand, TestResponse, TestCommandInputType, StringGraphType>
        {
            protected override string Name => "test";

            public TestCommandBuilder(IAuthorizationService authorizationService)
                : base(authorizationService)
            {
            }

            public Task<(TestCommand Request, TestResponse Response)> InvokeResolve(IResolveFieldContext<object> context)
            {
                return Resolve(context);
            }
        }
    }
}
