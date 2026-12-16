using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using GraphQL;
using GraphQL.Transport;
using GraphQLParser.AST;
using Microsoft.AspNetCore.Http;
using VirtoCommerce.ApplicationInsights.Core.Telemetry;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Xapi.Core.Helpers;
using VirtoCommerce.Xapi.Core.Security.Authorization;

namespace VirtoCommerce.Xapi.Core.Infrastructure;

/// <summary>
/// One operation of an HTTP GraphQL request, described from its parsed document.
/// </summary>
public sealed class GraphQLOperationRecord
{
    /// <summary>The operation name in the document; null for an unnamed or unknown operation.</summary>
    public string Name { get; init; }

    /// <summary>The operationName the client sent, kept only when the operation could not be determined.</summary>
    public string RequestedName { get; init; }

    /// <summary>query, mutation or subscription; null when the operation could not be determined.</summary>
    public string Type { get; init; }

    public IList<string> RootFields { get; init; } = [];

    public bool IsIntrospectionOnly { get; init; }

    public IList<ExecutionError> Errors { get; init; } = [];

    public static GraphQLOperationRecord Create(GraphQLRequest request, ExecutionResult result)
    {
        var document = result?.Document;
        var operation = result?.Operation;

        // the executer returns no operation when validation fails, for an unknown operation name and when it throws
        if (operation == null)
        {
            (document, operation) = ParseRequest(request);
        }

        return Describe(request, document, operation, result?.Errors);
    }

    private static GraphQLOperationRecord Describe(GraphQLRequest request, GraphQLDocument document, GraphQLOperationDefinition operation, ExecutionErrors errors)
    {
        var rootFields = GraphQLOperationInfo.GetRootFieldNames(document, operation);

        if (operation == null)
        {
            return new GraphQLOperationRecord
            {
                RequestedName = request?.OperationName,
                RootFields = rootFields,
                Errors = errors?.ToList() ?? [],
            };
        }

        return new GraphQLOperationRecord
        {
            Name = operation.Name?.StringValue,
            Type = operation.Operation.ToString().ToLowerInvariant(),
            RootFields = rootFields,
            IsIntrospectionOnly = GraphQLOperationInfo.IsIntrospectionOnly(operation, rootFields),
            Errors = errors?.ToList() ?? [],
        };
    }

    private static (GraphQLDocument document, GraphQLOperationDefinition operation) ParseRequest(GraphQLRequest request)
    {
        if (request?.Query.IsNullOrEmpty() != false)
        {
            return (null, null);
        }

        GraphQLDocument document;
        try
        {
            document = GraphQLParser.Parser.Parse(request.Query);
        }
        // syntax errors and documents deeper than the parser limit
        catch (GraphQLParser.Exceptions.GraphQLParserException)
        {
            return (null, null);
        }

        return (document, SelectOperation(document, request.OperationName));
    }

    // the operation GraphQL would run: the named one, or the only one when no name is given
    private static GraphQLOperationDefinition SelectOperation(GraphQLDocument document, string operationName)
    {
        var operations = document.Definitions.OfType<GraphQLOperationDefinition>().ToList();

        if (!operationName.IsNullOrEmpty())
        {
            return operations.FirstOrDefault(x => x.Name?.StringValue == operationName);
        }

        return operations.Count == 1 ? operations[0] : null;
    }
}

/// <summary>
/// Collects the operations of one HTTP GraphQL request (several in a batch, possibly executed in parallel)
/// and writes them to the request activity as one description, so no operation overwrites another.
/// </summary>
public sealed class GraphQLRequestTelemetry
{
    private const int ServerErrorStatusCode = 500;
    private const int ForbiddenStatusCode = 403;
    private const int UnauthorizedStatusCode = 401;

    private static readonly object _itemsKey = new();

    private readonly object _lock = new();
    private readonly List<GraphQLOperationRecord> _records = [];

    public static GraphQLRequestTelemetry Get(HttpContext context)
    {
        lock (context.Items)
        {
            if (context.Items.TryGetValue(_itemsKey, out var value) && value is GraphQLRequestTelemetry telemetry)
            {
                return telemetry;
            }

            telemetry = new GraphQLRequestTelemetry();
            context.Items[_itemsKey] = telemetry;

            return telemetry;
        }
    }

    /// <summary>
    /// Adds an executed operation and rewrites the activity from all operations recorded so far.
    /// Error-free introspection-only operations are not described; a request made only of them keeps no tags,
    /// and the telemetry filter drops it.
    /// </summary>
    public void Record(Activity activity, string httpMethod, GraphQLOperationRecord record)
    {
        lock (_lock)
        {
            _records.Add(record);

            var described = _records.Where(x => !x.IsIntrospectionOnly || x.Errors.Count > 0).ToList();
            if (described.Count == 0)
            {
                return;
            }

            WriteOperations(activity, httpMethod, described);

            if (described.Any(x => x.Errors.Count > 0))
            {
                WriteErrors(activity, described.SelectMany(x => x.Errors).ToList(), record.Errors);
            }
        }
    }

    private void WriteOperations(Activity activity, string httpMethod, List<GraphQLOperationRecord> described)
    {
        // sorted, so a parallel batch gets the same description whatever order its operations finish in
        var names = Distinct(described.Select(x => x.Name));
        var route = names.Count == 0 ? "graphql" : $"graphql/{string.Join(",", names)}";

        activity.DisplayName = $"{(httpMethod.IsNullOrEmpty() ? "POST" : httpMethod)} {route}";
        activity.SetTag("http.route", route);
        activity.SetTag("graphql.type", "GraphQL");

        // the tags are rewritten from all operations each time, so a null value only removes what no operation has
        activity.SetTag("graphql.operation.name", JoinOrNull(names));
        activity.SetTag("graphql.operation.type", JoinOrNull(Distinct(described.Select(x => x.Type))));
        activity.SetTag("graphql.operation.root_fields", JoinOrNull(Distinct(described.SelectMany(x => x.RootFields))));
        activity.SetTag("graphql.request.operation_name", JoinOrNull(Distinct(described.Select(x => x.RequestedName))));
        activity.SetTag("graphql.batch.size", _records.Count > 1 ? _records.Count : null);
    }

    private static void WriteErrors(Activity activity, List<ExecutionError> allErrors, IList<ExecutionError> newErrors)
    {
        activity.SetTag("graphql.error.codes", string.Join(",", Distinct(allErrors.Select(x => x.Code))));

        // an authorization outcome is not a server fault: the client gets HTTP 200 with the error code,
        // so leave the span status unset (as OTel does for 4xx on server spans) and do not record an exception
        if (allErrors.All(x => x is AuthorizationError))
        {
            var responseCode = allErrors.All(x => x.Code == Constants.ForbiddenCode) ? ForbiddenStatusCode : UnauthorizedStatusCode;
            activity.SetStatus(ActivityStatusCode.Error);
            activity.SetTag(TelemetryTags.ResponseStatusCodeOverride, responseCode);

            return;
        }

        activity.SetTag(TelemetryTags.ResponseStatusCodeOverride, ServerErrorStatusCode);

        var serverErrors = allErrors.Where(x => x is not AuthorizationError).ToList();
        activity.SetStatus(ActivityStatusCode.Error, serverErrors[0].Message);

        // each operation's exception is recorded once, when that operation is added,
        // and an operation with only authorization errors adds none
        if (newErrors.Any(x => x is not AuthorizationError))
        {
            Exception exception = newErrors.Count > 1
                ? new AggregateException(newErrors)
                : newErrors[0];

            activity.AddException(exception);
        }
    }

    private static List<string> Distinct(IEnumerable<string> values)
    {
        return values.Where(x => !x.IsNullOrEmpty()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
    }

    private static string JoinOrNull(List<string> values)
    {
        return values.Count > 0 ? string.Join(",", values) : null;
    }
}
