using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using GraphQL;
using GraphQL.Types;
using GraphQL.Validation;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core.GenericCrud;
using VirtoCommerce.Xapi.Core.Infrastructure.Validation;
using Xunit;

namespace VirtoCommerce.Xapi.Tests.Infrastructure;

public class ResultWindowValidationRuleTests
{
    private const int MaxResultWindow = 10000;

    private static readonly ISchema _schema = Schema.For("""
        type Query {
            items(first: Int, after: String): [String]
            other(take: Int): String
        }
        """);

    [Theory]
    [InlineData("{ items(first: 20) }")]
    [InlineData("{ items(first: 20, after: \"9980\") }")]
    [InlineData("{ items(first: 10000) }")]
    [InlineData("{ items }")]
    [InlineData("{ items(after: \"9980\") }")]
    // A cursor that is not a number is not an offset
    [InlineData("{ items(first: 20, after: \"opaque-cursor\") }")]
    // Only connection arguments are checked
    [InlineData("{ other(take: 2147483647) }")]
    public async Task RequestWithinTheWindow_IsValid(string query)
    {
        var result = await ExecuteAsync(query);

        result.Errors.Should().BeNullOrEmpty();
    }

    [Theory]
    [InlineData("{ items(first: 2147483647) }", 2147483647L)]
    [InlineData("{ items(first: 10001) }", 10001L)]
    [InlineData("{ items(first: 20, after: \"9990\") }", 10010L)]
    // Without first the default page size (20) is assumed
    [InlineData("{ items(after: \"9990\") }", 10010L)]
    // after + first overflows int and must not slip through as a negative number
    [InlineData("{ items(first: 2147483647, after: \"1\") }", 2147483648L)]
    public async Task RequestOverTheWindow_IsRejected(string query, long resultWindow)
    {
        var result = await ExecuteAsync(query);

        var error = result.Errors.Should().ContainSingle().Subject;
        error.Code.Should().Be(ResultWindowValidationRule.ErrorCode);
        error.Message.Should().Be($"Results window {resultWindow} (after + first) of field 'items' exceeds maximum allowed value {MaxResultWindow}");
        result.Executed.Should().BeFalse();
    }

    [Theory]
    [InlineData("{ items(first: 20, after: \"-5\") }", MaxResultWindow)]
    [InlineData("{ items(after: \"-1\") }", MaxResultWindow)]
    // Rejected with the default window too: the database refuses a negative offset
    [InlineData("{ items(first: 20, after: \"-5\") }", int.MaxValue)]
    public async Task NegativeAfter_IsRejected(string query, int maxResultWindow)
    {
        var result = await ExecuteAsync(query, maxResultWindow: maxResultWindow);

        var error = result.Errors.Should().ContainSingle().Subject;
        error.Code.Should().Be(ResultWindowValidationRule.NegativeAfterErrorCode);
        error.Message.Should().MatchRegex("^'after' -[0-9]+ of field 'items' must not be negative$");
        result.Executed.Should().BeFalse();
    }

    [Fact]
    public async Task ValuesFromVariables_AreChecked()
    {
        var result = await ExecuteAsync(
            "query ($first: Int, $after: String) { items(first: $first, after: $after) }",
            new Inputs(new Dictionary<string, object> { ["first"] = 100, ["after"] = "9950" }));

        result.Errors.Should().ContainSingle().Which.Code.Should().Be(ResultWindowValidationRule.ErrorCode);
    }

    [Fact]
    public async Task EachFieldOverTheWindow_IsReported()
    {
        var result = await ExecuteAsync("{ a: items(first: 20000) b: items(first: 30000) c: items(first: 5) }");

        result.Errors.Should().HaveCount(2);
    }

    [Fact]
    public async Task AliasedField_IsNamedByItsAlias()
    {
        var result = await ExecuteAsync("{ bigPage: items(first: 20000) }");

        result.Errors.Should().ContainSingle().Which.Message.Should().Contain("of field 'bigPage'");
    }

    [Fact]
    public async Task DefaultWindow_MeansNoLimit()
    {
        var result = await ExecuteAsync("{ items(first: 2147483647, after: \"1\") }", maxResultWindow: int.MaxValue);

        result.Errors.Should().BeNullOrEmpty();
    }

    private static Task<ExecutionResult> ExecuteAsync(string query, Inputs variables = null, int maxResultWindow = MaxResultWindow)
    {
        var options = new Mock<IOptionsMonitor<CrudOptions>>();
        options.SetupGet(x => x.CurrentValue).Returns(new CrudOptions { MaxResultWindow = maxResultWindow });
        var rule = new ResultWindowValidationRule(options.Object);

        return new DocumentExecuter().ExecuteAsync(options =>
        {
            options.Schema = _schema;
            options.Query = query;
            options.Variables = variables;
            options.ValidationRules = DocumentValidator.CoreRules.Append(rule);
        });
    }
}
