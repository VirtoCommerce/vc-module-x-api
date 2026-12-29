using FluentAssertions;
using VirtoCommerce.CoreModule.Core.Common;
using VirtoCommerce.CoreModule.Core.Currency;
using VirtoCommerce.TaxModule.Core.Model;
using VirtoCommerce.Xapi.Core.Models;
using Xunit;

namespace VirtoCommerce.Xapi.Tests.Models
{
    public class TierPriceTests
    {
        private const string _productId = "product";
        private const decimal _taxPercentRate = 0.21m;

        public static TheoryData<string, decimal, decimal, decimal, decimal, decimal> Prices => new()
        {
            // roundingType, list, sale, promotion, expected price, expected price with tax
            { "Rounding001", 12.5549m, 6.52m, 0m, 6.52m, 7.89m },
            { "Rounding001", 12.5549m, 6.37m, 0m, 6.37m, 7.71m },
            { "Rounding001", 29.99m, 29.99m, 0m, 29.99m, 36.29m },
            { "Rounding005Up", 24.99m, 8.01m, 0m, 8.05m, 9.70m },
            { "Rounding005Up", 24.99m, 8.01m, 0.1m, 7.25m, 8.75m },
        };

        [Theory]
        [MemberData(nameof(Prices))]
        public void ApplyTaxRates_AbsoluteRate_ActualPriceWithTaxIncludesTax(string roundingType, decimal list, decimal sale, decimal promotion, decimal expectedPrice, decimal expectedPriceWithTax)
        {
            var tierPrice = GetTierPrice(roundingType, list, sale, promotion);
            var taxLine = GetTaxLine(tierPrice.Price.Amount);

            ApplyTaxRate(tierPrice, new TaxRate { Line = taxLine, Rate = taxLine.Amount * _taxPercentRate });

            tierPrice.TaxPercentRate.Should().Be(_taxPercentRate);
            tierPrice.ActualPrice.Amount.Should().Be(expectedPrice);
            tierPrice.ActualPriceWithTax.Amount.Should().Be(expectedPriceWithTax);
        }

        [Theory]
        [MemberData(nameof(Prices))]
        public void ApplyTaxRates_PercentRate_ActualPriceWithTaxIncludesTax(string roundingType, decimal list, decimal sale, decimal promotion, decimal expectedPrice, decimal expectedPriceWithTax)
        {
            var tierPrice = GetTierPrice(roundingType, list, sale, promotion);

            ApplyTaxRate(tierPrice, new TaxRate { Line = GetTaxLine(tierPrice.Price.Amount), PercentRate = _taxPercentRate });

            tierPrice.ActualPrice.Amount.Should().Be(expectedPrice);
            tierPrice.ActualPriceWithTax.Amount.Should().Be(expectedPriceWithTax);
            tierPrice.TaxTotal.InternalAmount.Should().Be(tierPrice.ActualPrice.InternalAmount * _taxPercentRate);
        }

        [Fact]
        public void ApplyTaxRates_TaxLineWithoutAmount_RateIsRelativeToActualPrice()
        {
            var tierPrice = GetTierPrice("Rounding001", list: 20m, sale: 10m, promotion: 0m);

            ApplyTaxRate(tierPrice, new TaxRate { Line = GetTaxLine(0m), Rate = 2.1m });

            tierPrice.TaxPercentRate.Should().Be(_taxPercentRate);
            tierPrice.ActualPriceWithTax.Amount.Should().Be(12.1m);
        }

        [Fact]
        public void ActualPriceWithTax_NoTax_EqualsActualPrice()
        {
            var tierPrice = GetTierPrice("Rounding001", list: 12.5549m, sale: 6.52m, promotion: 0m);

            tierPrice.PriceWithTax.Should().Be(tierPrice.Price);
            tierPrice.ActualPriceWithTax.Should().Be(tierPrice.ActualPrice);
        }

        [Fact]
        public void PriceWithTax_ExplicitValue_IsNotRecalculated()
        {
            var tierPrice = GetTierPrice("Rounding001", list: 20m, sale: 10m, promotion: 0m);
            tierPrice.PriceWithTax = new Money(25m, tierPrice.Currency);

            ApplyTaxRate(tierPrice, new TaxRate { Line = GetTaxLine(20m), PercentRate = _taxPercentRate });

            tierPrice.PriceWithTax.Amount.Should().Be(25m);
        }

        private static TierPrice GetTierPrice(string roundingType, decimal list, decimal sale, decimal promotion)
        {
            var currency = new Currency(new Language("en-US"), "USD")
            {
                RoundingPolicy = new DefaultMoneyRoundingPolicy(),
                RoundingType = roundingType,
            };

            var tierPrice = new TierPrice(new Money(list, currency), new Money(sale, currency), 1);
            tierPrice.DiscountAmount += sale * promotion;

            return tierPrice;
        }

        // The catalog sends the tier list price for tax calculation, not the discounted one
        private static TaxLine GetTaxLine(decimal amount)
        {
            return new TaxLine { Id = _productId, Quantity = 1, Amount = amount };
        }

        private static void ApplyTaxRate(TierPrice tierPrice, TaxRate taxRate)
        {
            var productPrice = new ProductPrice(tierPrice.Currency) { ProductId = _productId };
            productPrice.TierPrices.Add(tierPrice);
            productPrice.ApplyTaxRates([taxRate]);
        }
    }
}
