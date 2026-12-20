using MinuAI.Core.Security;

namespace MinuAI.Tests;

public sealed class SecretScrubberTests
{
    [Fact]
    public void NormalText_IsUnchanged()
    {
        var input = "Please explain async/await in C# and show a clean example.";
        var result = SecretScrubber.Scrub(input);

        Assert.False(result.HadSecrets);
        Assert.Empty(result.RedactedKinds);
        Assert.Equal(input, result.Text);
    }

    [Fact]
    public void RedactsCommonApiKeysAndTokensWithoutLeakingValues()
    {
        var fakeOpenAi = "sk-proj-abcdefghijklmnopqrstuvwxyz123456";
        var fakeAnthropic = "sk-ant-api03-abcdefghijklmnopqrstuvwxyz";
        var fakeGoogle = "AIzaSyA123456789012345678901234567890123";
        var fakeGitHub = "ghp_1234567890abcdefghijklmnopqrstuvwxyz";
        var fakeAws = "AKIAIOSFODNN7EXAMPLE";
        var fakeJwt = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U";
        var fakePem = "-----BEGIN RSA PRIVATE KEY-----\nMIIEpAIBAAKCAQEAtest\n-----END RSA PRIVATE KEY-----";

        var input = $"""
            OPENAI={fakeOpenAi}
            ANTHROPIC={fakeAnthropic}
            GOOGLE={fakeGoogle}
            GH={fakeGitHub}
            AWS={fakeAws}
            Authorization: Bearer secret_token_value_1234567890
            JWT={fakeJwt}
            {fakePem}
            """;

        var result = SecretScrubber.Scrub(input);

        Assert.True(result.HadSecrets);
        Assert.DoesNotContain(fakeOpenAi, result.Text);
        Assert.DoesNotContain(fakeAnthropic, result.Text);
        Assert.DoesNotContain(fakeGoogle, result.Text);
        Assert.DoesNotContain(fakeGitHub, result.Text);
        Assert.DoesNotContain(fakeAws, result.Text);
        Assert.DoesNotContain("secret_token_value_1234567890", result.Text);
        Assert.DoesNotContain(fakeJwt, result.Text);
        Assert.DoesNotContain("MIIEpAIBAAKCAQEAtest", result.Text);

        Assert.Contains("openai_key", result.RedactedKinds);
        Assert.Contains("anthropic_key", result.RedactedKinds);
        Assert.Contains("google_api_key", result.RedactedKinds);
        Assert.Contains("github_token", result.RedactedKinds);
        Assert.Contains("aws_access_key", result.RedactedKinds);
        Assert.Contains("bearer_token", result.RedactedKinds);
        Assert.Contains("jwt", result.RedactedKinds);
        Assert.Contains("private_key", result.RedactedKinds);
    }
}
