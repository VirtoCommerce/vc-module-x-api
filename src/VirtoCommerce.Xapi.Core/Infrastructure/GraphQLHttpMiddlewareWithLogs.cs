using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.WebSockets;
using System.Threading.Tasks;
using GraphQL;
using GraphQL.Server.Transports.AspNetCore;
using GraphQL.Transport;
using GraphQL.Types;
using GraphQLParser.AST;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VirtoCommerce.ApplicationInsights.Core.Telemetry;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Xapi.Core.Helpers;
using VirtoCommerce.Xapi.Core.Security.Authorization;

namespace VirtoCommerce.Xapi.Core.Infrastructure
{
    /// <summary>
    /// Relies solely on <see cref="System.Diagnostics.Activity"/> telemetry
    /// instead of direct <c>Microsoft.ApplicationInsights</c> types. Any configured
    /// OpenTelemetry exporter (Application Insights, OTLP, etc.) picks up the data automatically.
    /// </summary>
    public class GraphQLHttpMiddlewareWithLogs<TSchema> : GraphQLHttpMiddleware<TSchema>
        where TSchema : ISchema
    {
        private readonly ILogger _logger;

        public GraphQLHttpMiddlewareWithLogs(
            RequestDelegate next,
            IGraphQLTextSerializer serializer,
            IDocumentExecuter<TSchema> documentExecuter,
            IServiceScopeFactory serviceScopeFactory,
            GraphQLHttpMiddlewareOptions options,
            IHostApplicationLifetime hostApplicationLifetime,
            ILogger<GraphQLHttpMiddlewareWithLogs<TSchema>> logger)
            : base(next, serializer, documentExecuter, serviceScopeFactory, options, hostApplicationLifetime)
        {
            _logger = logger;
        }

        protected override async Task<ExecutionResult> ExecuteRequestAsync(
            HttpContext context,
            GraphQLRequest request,
            IServiceProvider serviceProvider,
            IDictionary<string, object> userContext)
        {
            ExecutionResult result = null;
            try
            {
                result = await base.ExecuteRequestAsync(context, request, serviceProvider, userContext);
                return result;
            }
            finally
            {
                // enrich the server activity created by AspNetCore OTel instrumentation, also when execution throws
                var activity = Activity.Current;
                if (activity != null)
                {
                    EnrichActivity(activity, request, result);
                }
            }
        }

        /// <summary>
        /// Describes the executed operation on the request activity. The operation type and root fields come from the
        /// parsed document, so they reflect what the server ran. Pure introspection queries (every root field is a
        /// <c>__</c> meta-field) are left as is, and the telemetry filter drops them as before.
        /// </summary>
        protected virtual void EnrichActivity(Activity activity, GraphQLRequest request, ExecutionResult result)
        {
            var operation = result?.Operation;
            var rootFields = GraphQLOperationInfo.GetRootFieldNames(result?.Document, operation);

            if (GraphQLOperationInfo.IsIntrospectionOnly(operation, rootFields))
            {
                return;
            }

            var operationName = GetOperationName(request, operation);
            var route = operationName.IsNullOrEmpty() ? "graphql" : $"graphql/{operationName}";
            activity.DisplayName = $"POST {route}";
            activity.SetTag("http.route", route);
            activity.SetTag("graphql.type", "GraphQL");

            SetOperationTags(activity, operationName, operation, rootFields);

            if (result?.Errors.IsNullOrEmpty() == false)
            {
                TrackErrors(activity, result.Errors);
            }
        }

        private static string GetOperationName(GraphQLRequest request, GraphQLOperationDefinition operation)
        {
            // the name in the parsed document; the request value only when the document could not be parsed
            return operation != null
                ? operation.Name?.StringValue
                : request?.OperationName;
        }

        private static void SetOperationTags(Activity activity, string operationName, GraphQLOperationDefinition operation, IList<string> rootFields)
        {
            // SetTag with a null value adds nothing
            activity.SetTag("graphql.operation.name", operationName.IsNullOrEmpty() ? null : operationName);
            activity.SetTag("graphql.operation.type", operation?.Operation.ToString().ToLowerInvariant());
            activity.SetTag("graphql.operation.root_fields", rootFields.Count > 0 ? string.Join(",", rootFields) : null);
        }

        private static void TrackErrors(Activity activity, ExecutionErrors errors)
        {
            activity.SetTag("graphql.error.codes", string.Join(",", errors.Select(x => x.Code).Where(x => !x.IsNullOrEmpty()).Distinct()));

            // an authorization outcome is not a server fault: the client gets HTTP 200 with the error code,
            // so leave the span status unset (as OTel does for 4xx on server spans) and do not record an exception
            if (errors.All(x => x is AuthorizationError))
            {
                var responseCode = errors.All(x => x.Code == Constants.ForbiddenCode) ? 403 : 401;
                activity.SetStatus(ActivityStatusCode.Error);
                activity.SetTag(TelemetryTags.ResponseStatusCodeOverride, responseCode);

                return;
            }

            activity.SetTag(TelemetryTags.ResponseStatusCodeOverride, 500);

            Exception exception = errors.Count > 1
                ? new AggregateException(errors)
                : errors[0];

            activity.SetStatus(ActivityStatusCode.Error, exception.Message);
            activity.AddException(exception);
        }

        public override async Task InvokeAsync(HttpContext context)
        {
            try
            {
                await base.InvokeAsync(context);
            }
            catch (WebSocketException ex) when (ex.WebSocketErrorCode is WebSocketError.ConnectionClosedPrematurely or WebSocketError.InvalidState)
            {
                // These are common and expected during client disconnects
                _logger.LogWarning(ex, "The WebSocket connection was terminated unexpectedly");
            }
        }
    }
}
