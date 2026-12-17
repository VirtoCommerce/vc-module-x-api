using System;
using System.Collections.Generic;
using GraphQL;
using GraphQL.Types;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Xapi.Core.Helpers;

namespace VirtoCommerce.Xapi.Core.BaseQueries;

public abstract class CommandBuilder<TCommand, TResult, TCommandGraphType, TResultGraphType>
    : RequestBuilder<TCommand, TResult, TResultGraphType>
    where TCommand : IRequest<TResult>
    where TCommandGraphType : IInputObjectGraphType
    where TResultGraphType : IGraphType
{
    private const string _argumentName = "command";

    protected CommandBuilder(IAuthorizationService authorizationService)
        : base(authorizationService)
    {
    }

    [Obsolete("Use the constructor without IMediator. The mediator is resolved from context.RequestServices per request.", DiagnosticId = "VC0015", UrlFormat = "https://docs.virtocommerce.org/products/products-virto3-versions")]
    protected CommandBuilder(IMediator mediator, IAuthorizationService authorizationService)
        : this(authorizationService)
    {
    }

    public override void Build(ISchema schema)
    {
        schema.Mutation?.AddField(GetFieldType());
    }

    protected override IEnumerable<QueryArgument> GetArguments()
    {
        var type = GraphTypeExtensionHelper.GetActualComplexType<NonNullGraphType<TCommandGraphType>>();

        yield return new QueryArgument(type) { Name = _argumentName };
    }

    protected override TCommand GetRequest(IResolveFieldContext<object> context)
    {
        var type = GenericTypeHelper.GetActualType<TCommand>();

        var command = (TCommand)context.GetArgument(type, _argumentName);

        // A variable defaulting to null passes validation of a non-null argument, so null can still arrive here.
        if (command is null)
        {
            throw new ExecutionError($"The '{_argumentName}' argument is required.") { Code = Constants.ValidationErrorCode };
        }

        return command;
    }
}

public abstract class CommandBuilder<TCommand, TResult, TResultGraphType>
    : RequestBuilder<TCommand, TResult, TResultGraphType>
    where TCommand : IRequest<TResult>
    where TResultGraphType : IGraphType
{
    protected CommandBuilder(IAuthorizationService authorizationService)
        : base(authorizationService)
    {
    }

    [Obsolete("Use the constructor without IMediator. The mediator is resolved from context.RequestServices per request.", DiagnosticId = "VC0015", UrlFormat = "https://docs.virtocommerce.org/products/products-virto3-versions")]
    protected CommandBuilder(IMediator mediator, IAuthorizationService authorizationService)
        : this(authorizationService)
    {
    }

    public override void Build(ISchema schema)
    {
        schema.Mutation?.AddField(GetFieldType());
    }

    protected override IEnumerable<QueryArgument> GetArguments()
    {
        // no arguments needed for this type of command builder
        return [];
    }

    protected override TCommand GetRequest(IResolveFieldContext<object> context)
    {
        // just create new instance of command since there's not arguments
        return AbstractTypeFactory<TCommand>.TryCreateInstance();
    }
}
