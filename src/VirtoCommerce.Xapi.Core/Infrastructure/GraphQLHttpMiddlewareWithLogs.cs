using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Threading.Tasks;
using GraphQL;
using GraphQL.Execution;
using GraphQL.Server.Transports.AspNetCore;
using GraphQL.Transport;
using GraphQL.Types;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VirtoCommerce.Platform.Core.Security.Captcha;
using VirtoCommerce.Xapi.Core.Infrastructure.Captcha;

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
                TryEnrichActivity(context, request, result);
            }
        }

        // telemetry must never change the outcome of the request: a failure here is logged, not thrown
        private void TryEnrichActivity(HttpContext context, GraphQLRequest request, ExecutionResult result)
        {
            try
            {
                var activity = context.Features.Get<IHttpActivityFeature>()?.Activity ?? Activity.Current;
                if (activity != null)
                {
                    EnrichActivity(activity, context, request, result);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to enrich the GraphQL request telemetry");
            }
        }

        /// <summary>
        /// Describes the operation on the request activity: its name, type and the root fields it selects, taken from
        /// the parsed document. Runs once per operation; the operations of a batched request are described together.
        /// Introspection-only operations without errors are left out, and a request made only of them is dropped by
        /// the telemetry filter as before.
        /// </summary>
        protected virtual void EnrichActivity(Activity activity, HttpContext context, GraphQLRequest request, ExecutionResult result)
        {
            var record = GraphQLOperationRecord.Create(request, result);
            GraphQLRequestTelemetry.Get(context).Record(activity, context.Request.Method, record);
        }

        /// <summary>
        /// A request whose every root field was refused for a captcha answers 403 (503 when the provider is down) with the X-Captcha-Result header,
        /// so edges and monitoring see it without reading the body. A request where something else ran keeps 200.
        /// </summary>
        protected override Task WriteJsonResponseAsync(HttpContext context, ExecutionResult result)
        {
            var captchaResult = GetCaptchaRefusal(result);
            if (captchaResult == null)
            {
                return base.WriteJsonResponseAsync(context, result);
            }

            context.Response.AddCaptchaResultHeader(captchaResult);
            return WriteJsonResponseAsync(context, (HttpStatusCode)captchaResult.GetHttpStatusCode(), result);
        }

        /// <summary>
        /// A batched request keeps its 200, because every operation of the batch has its own result, but the refusal is still named in the X-Captcha-Result header.
        /// </summary>
        protected override Task WriteJsonResponseAsync<TResult>(HttpContext context, HttpStatusCode httpStatusCode, TResult result)
        {
            if (result is IEnumerable<ExecutionResult> batch)
            {
                var refusals = batch.Select(GetCaptchaRefusal).Where(x => x != null).ToList();
                if (refusals.Count > 0)
                {
                    context.Response.AddCaptchaResultHeader(refusals.Find(x => x.Status == CaptchaCheckStatus.Unavailable) ?? refusals[0]);
                }
            }

            return base.WriteJsonResponseAsync(context, httpStatusCode, result);
        }

        private static CaptchaCheckResult GetCaptchaRefusal(ExecutionResult result)
        {
            if (result?.Errors == null || result.Errors.Count == 0 || !result.Errors.All(x => x is CaptchaExecutionError))
            {
                return null;
            }

            // Every root field must be refused: one that ran, even with a null result, keeps the response a normal 200
            var refusedFields = result.Errors.Select(x => x.Path?.FirstOrDefault() as string).ToHashSet();
            if (result.Data is ObjectExecutionNode { SubFields: { } fields } &&
                fields.Any(x => !x.Field.Name.Value.Span.StartsWith("__") && !refusedFields.Contains(x.Name)))
            {
                return null;
            }

            var refusals = result.Errors.OfType<CaptchaExecutionError>().Select(x => x.Result).ToList();
            return refusals.FirstOrDefault(x => x.Status == CaptchaCheckStatus.Unavailable) ?? refusals[0];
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
