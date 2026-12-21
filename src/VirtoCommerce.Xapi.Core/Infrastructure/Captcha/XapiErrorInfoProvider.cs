using System.Collections.Generic;
using GraphQL;
using GraphQL.Execution;
using VirtoCommerce.Platform.Core.Security.Captcha;

namespace VirtoCommerce.Xapi.Core.Infrastructure.Captcha;

/// <summary>
/// The standard error info, plus extensions.captcha (provider, siteKey, action) on a captcha refusal, so a client can show the widget and repeat the request.
/// </summary>
public class XapiErrorInfoProvider(ErrorInfoProviderOptions options) : ErrorInfoProvider(options)
{
    public override ErrorInfo GetInfo(ExecutionError executionError)
    {
        var info = base.GetInfo(executionError);

        if (executionError is CaptchaExecutionError captchaError)
        {
            var extensions = info.Extensions ?? new Dictionary<string, object>();
            // Plain camelCase keys: the GraphQL serializer keeps property names of arbitrary objects as they are
            var challenge = captchaError.Result.ToChallenge();
            extensions["captcha"] = new Dictionary<string, object>
            {
                ["code"] = challenge.Code,
                ["provider"] = challenge.Provider,
                ["siteKey"] = challenge.SiteKey,
                ["action"] = challenge.Action,
            };
            info.Extensions = extensions;
        }

        return info;
    }
}
