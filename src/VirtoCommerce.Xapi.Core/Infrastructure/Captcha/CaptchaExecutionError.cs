using GraphQL;
using VirtoCommerce.Platform.Core.Security.Captcha;

namespace VirtoCommerce.Xapi.Core.Infrastructure.Captcha;

/// <summary>
/// A protected field refused for a captcha: extensions.code is CAPTCHA_REQUIRED, CAPTCHA_INVALID or CAPTCHA_UNAVAILABLE,
/// extensions.captcha tells the client which widget to show (provider, siteKey, action); see <see cref="XapiErrorInfoProvider"/>.
/// </summary>
public class CaptchaExecutionError : ExecutionError
{
    public CaptchaExecutionError(CaptchaCheckResult result)
        : base(result.Message ?? result.ErrorCode)
    {
        Result = result;
        Code = result.ErrorCode;
    }

    public CaptchaCheckResult Result { get; }
}
