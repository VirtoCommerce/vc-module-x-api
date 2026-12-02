using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using GraphQL.Execution;
using GraphQL.Validation;
using GraphQLParser.AST;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.GenericCrud;
using static VirtoCommerce.Xapi.Core.ModuleConstants;

namespace VirtoCommerce.Xapi.Core.Infrastructure.Validation;

/// <summary>
/// Rejects connection fields with a negative "after"
/// or with after + first above the platform Crud:MaxResultWindow.
/// </summary>
public class ResultWindowValidationRule(IOptionsMonitor<CrudOptions> crudOptions) : ValidationRuleBase
{
    public const string ErrorCode = "RESULT_WINDOW_EXCEEDED";
    public const string NegativeAfterErrorCode = "NEGATIVE_AFTER";

    private const string FirstArgumentName = "first";
    private const string AfterArgumentName = "after";

    private readonly IOptionsMonitor<CrudOptions> _crudOptions = crudOptions;

    // Argument values, including variables, are available only in the post-node visitor
    public override ValueTask<INodeVisitor> GetPostNodeVisitorAsync(ValidationContext context)
    {
        if (context.ArgumentValues == null)
        {
            return default;
        }

        var maxResultWindow = _crudOptions.CurrentValue.MaxResultWindow;

        foreach (var (field, arguments) in context.ArgumentValues)
        {
            var hasFirst = TryGetInt(arguments, FirstArgumentName, out var first);
            var hasAfter = TryGetInt(arguments, AfterArgumentName, out var after);

            if (hasAfter && after < 0)
            {
                ReportError(context, field, NegativeAfterErrorCode, $"'after' {after} of field '{GetName(field)}' must not be negative");
                continue;
            }

            if ((!hasFirst && !hasAfter) || maxResultWindow == int.MaxValue)
            {
                continue;
            }

            var take = hasFirst ? first : Connections.DefaultPageSize;
            var resultWindow = (long)after + Math.Max(take, 0);

            if (resultWindow > maxResultWindow)
            {
                ReportError(context, field, ErrorCode, $"Results window {resultWindow} (after + first) of field '{GetName(field)}' exceeds maximum allowed value {maxResultWindow}");
            }
        }

        return default;
    }

    private static void ReportError(ValidationContext context, GraphQLField field, string code, string message)
    {
        context.ReportError(new ValidationError(context.Document.Source, number: null, message, field)
        {
            Code = code,
        });
    }

    private static string GetName(GraphQLField field)
    {
        return field.Alias?.Name.StringValue ?? field.Name.StringValue;
    }

    private static bool TryGetInt(IDictionary<string, ArgumentValue> arguments, string name, out int value)
    {
        value = 0;

        if (!arguments.TryGetValue(name, out var argument))
        {
            return false;
        }

        switch (argument.Value)
        {
            case int intValue:
                value = intValue;
                return true;
            case long longValue:
                value = (int)Math.Clamp(longValue, int.MinValue, int.MaxValue);
                return true;
            // Connections take the number of items to skip as the "after" cursor
            case string stringValue when int.TryParse(stringValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed):
                value = parsed;
                return true;
            default:
                return false;
        }
    }
}
