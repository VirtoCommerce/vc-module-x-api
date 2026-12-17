using System;
using System.Collections.Generic;
using System.Linq;
using VirtoCommerce.CoreModule.Core.Common;
using VirtoCommerce.CoreModule.Core.Currency;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.Xapi.Core.Extensions
{
    public static class CurrencyExtensions
    {
        public static Currency GetCurrencyForLanguage(this IEnumerable<Currency> currencies, string currencyCode, string cultureName)
        {
            ArgumentNullException.ThrowIfNull(currencies);

            var currency = currencies.FirstOrDefault(x => x.Code.EqualsIgnoreCase(currencyCode));
            if (currency == null)
            {
                throw new OperationCanceledException($"currency with code: {currencyCode} is not registered in the system");
            }

            //Clone currency with specified language
            var result = new Currency(
                cultureName != null ? new Language(cultureName) : Language.InvariantLanguage,
                currency.Code,
                currency.Name,
                currency.Symbol,
                currency.ExchangeRate
            )
            {
                CustomFormatting = currency.CustomFormatting,
                RoundingPolicy = currency.RoundingPolicy,
                RoundingType = currency.RoundingType,
                MidpointRounding = currency.MidpointRounding,
                DecimalDigits = currency.DecimalDigits,
            };

            // The constructor sets the number format from the default 2 digits; DecimalDigits set afterwards does not update it
            result.NumberFormat.CurrencyDecimalDigits = currency.DecimalDigits;

            return result;
        }
    }
}
