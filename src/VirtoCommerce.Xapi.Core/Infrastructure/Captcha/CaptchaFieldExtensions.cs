using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GraphQL;
using GraphQL.Resolvers;
using GraphQL.Types;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.Platform.Core.Security.Captcha;

namespace VirtoCommerce.Xapi.Core.Infrastructure.Captcha;

public static class CaptchaFieldExtensions
{
    public const string StoreScopeType = "Store";

    /// <summary>
    /// Protects a root field with a captcha, reading the store id and the subject from argument paths such as "command.storeId" and "command.account.email".
    /// </summary>
    public static FieldType RequireCaptcha(this FieldType field, string storeIdPath, string subjectPath, string operation = null)
    {
        return field.RequireCaptcha(
            storeIdPath == null ? null : context => context.GetArgumentPathValue(storeIdPath),
            subjectPath == null ? null : context => context.GetArgumentPathValue(subjectPath),
            operation);
    }

    /// <summary>
    /// Protects a root field with a captcha. Before the resolver runs, the platform's <see cref="ICaptchaGuard"/> decides whether a token
    /// (the X-Captcha-Token header) is needed; without a captcha module the field works as before.
    /// A refusal is a <see cref="CaptchaExecutionError"/>; when every root field of the request is refused, the response is 403 (or 503 when the provider is down).
    /// Call it after the resolver is set.
    /// </summary>
    /// <param name="field">The field to protect.</param>
    /// <param name="storeId">Reads the store whose captcha settings apply; null for the global settings. When it returns an empty value, the strictest settings among the stores apply.</param>
    /// <param name="subject">Reads the login or e-mail the operation is about, to count requests per address.</param>
    /// <param name="operation">The operation name in the captcha settings; the field name by default.</param>
    public static FieldType RequireCaptcha(this FieldType field, Func<IResolveFieldContext, string> storeId = null, Func<IResolveFieldContext, string> subject = null, string operation = null)
    {
        ArgumentNullException.ThrowIfNull(field);

        var resolver = field.Resolver ?? throw new InvalidOperationException($"Set the resolver of the '{field.Name}' field before RequireCaptcha.");
        var operationName = string.IsNullOrEmpty(operation) ? field.Name : operation;

        field.Resolver = new FuncFieldResolver<object>(async context =>
        {
            var guard = context.RequestServices?.GetService<ICaptchaGuard>();
            if (guard != null)
            {
                var result = await guard.CheckAsync(new CaptchaRequest
                {
                    Operation = operationName,
                    // A store field left empty is not "no store": the guard then applies the strictest store, so omitting the id avoids nothing
                    ScopeType = storeId == null ? null : StoreScopeType,
                    ScopeId = storeId?.Invoke(context),
                    Subject = subject?.Invoke(context),
                }, context.CancellationToken);

                if (result.IsRejected)
                {
                    throw new CaptchaExecutionError(result);
                }
            }

            return await resolver.ResolveAsync(context);
        });

        return field;
    }

    /// <summary>
    /// The value at a dotted path inside the field arguments: an input object parsed to a dictionary or to a typed command, case-insensitive.
    /// </summary>
    public static string GetArgumentPathValue(this IResolveFieldContext context, string path)
    {
        if (string.IsNullOrEmpty(path) || context?.Arguments == null)
        {
            return null;
        }

        var parts = path.Split('.');
        var argument = context.Arguments.FirstOrDefault(x => string.Equals(x.Key, parts[0], StringComparison.OrdinalIgnoreCase));
        object current = argument.Key == null ? null : argument.Value.Value;

        foreach (var part in parts.Skip(1))
        {
            current = GetMemberValue(current, part);
        }

        return current?.ToString();
    }

    private static object GetMemberValue(object source, string name)
    {
        return source switch
        {
            null => null,
            IDictionary<string, object> dictionary => dictionary.FirstOrDefault(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Value,
            _ => source.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)?.GetValue(source),
        };
    }
}
