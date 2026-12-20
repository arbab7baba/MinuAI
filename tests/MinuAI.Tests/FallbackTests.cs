using MinuAI.Core.Gateway;

namespace MinuAI.Tests;

public sealed class FallbackTests
{
    [Fact]
    public void BuildKeepsOrderAndDropsDuplicates()
    {
        var chain = FallbackChain.Build("gpt-5", " gpt-4o , gpt-5 ,claude-haiku-4");
        Assert.Equal(new[] { "gpt-5", "gpt-4o", "claude-haiku-4" }, chain);
    }

    [Fact]
    public void BuildWithoutFallbacksReturnsOnlyThePrimary()
    {
        Assert.Equal(new[] { "m1" }, FallbackChain.Build("m1", ""));
        Assert.Empty(FallbackChain.Build("", "  "));
    }

    [Theory]
    [InlineData("model_not_found", true)]
    [InlineData("no_account", true)]
    [InlineData("rate_limited", true)]
    [InlineData("upstream_timeout", true)]
    [InlineData("upstream_unreachable", true)]
    [InlineData("upstream_error", true)]
    [InlineData("no_route", true)]
    [InlineData("upstream_auth", false)]
    [InlineData("upstream_rejected", false)]
    [InlineData("", false)]
    public void OnlyOutagesFallThroughToTheNextModel(string code, bool expected)
    {
        Assert.Equal(expected, FallbackChain.IsRetryable(code));
    }
}
