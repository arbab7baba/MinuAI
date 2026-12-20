using MinuAI.Core;
using MinuAI.Core.Chat;
using MinuAI.Core.Gateway;

namespace MinuAI.Tests;

public sealed class AutoModelPickerTests
{
    private static AppState Catalog()
    {
        var provider = new Provider
        {
            Id = "prv_test",
            Name = "Test",
            Enabled = true,
            Accounts = { new Account { Name = "main", Secret = "sealed", Enabled = true } }
        };
        var state = new AppState { Providers = { provider } };
        foreach (var id in new[] { "gpt-5-mini", "qwen2.5-coder-32b", "gpt-4o", "claude-opus-4" })
        {
            state.Models.Add(new ModelEntry
            {
                ProviderId = provider.Id,
                ModelId = id,
                DisplayName = id
            });
        }
        return state;
    }

    [Fact]
    public void PicksACoderForCodePrompts()
    {
        var state = Catalog();
        var model = AutoModelPicker.Pick(state,
            "```csharp\npublic int Add(int a, int b) => a + b;\n```\nrefactor this function");
        Assert.Equal("qwen2.5-coder-32b", model);
    }

    [Fact]
    public void PicksTheFastModelForShortSimplePrompts()
    {
        var state = Catalog();
        Assert.Equal("gpt-5-mini", AutoModelPicker.Pick(state, "سلام، ساعت چنده؟"));
    }

    [Fact]
    public void PicksAVisionModelWhenAnImageIsAttached()
    {
        var state = Catalog();
        Assert.Equal("gpt-4o", AutoModelPicker.Pick(state, "این تصویر چیست؟", hasImage: true));
    }

    [Fact]
    public void PrefersModelsWhoseProviderHasAUsableAccount()
    {
        var state = Catalog();
        state.Providers[0].Accounts.Clear();
        var model = AutoModelPicker.Pick(state, "hello");
        Assert.Equal("gpt-5-mini", model);
    }

    [Fact]
    public void ReturnsEmptyWhenNothingIsConfigured()
    {
        Assert.Equal("", AutoModelPicker.Pick(new AppState(), "hello"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("auto")]
    [InlineData("AUTO")]
    [InlineData(null)]
    public void TreatsAutoAndBlankAsAutomatic(string? model)
    {
        Assert.True(AutoModelPicker.IsAuto(model));
        Assert.False(AutoModelPicker.IsAuto("gpt-5-mini"));
    }
}

public sealed class ChatBranchTests
{
    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "minu-branch-" + Guid.NewGuid().ToString("n"));

    [Fact]
    public void DeleteAfterKeepsTheEditedMessage()
    {
        using var store = new ChatStore(TempDir());
        var conversation = store.Create("Branch", "m");
        var first = store.Append(conversation.Id, "user", "one");
        store.Append(conversation.Id, "assistant", "two");
        store.Append(conversation.Id, "user", "three");

        Assert.Equal(2, store.DeleteAfter(conversation.Id, first.Id));
        var remaining = store.Messages(conversation.Id);
        Assert.Single(remaining);
        Assert.Equal(first.Id, remaining[0].Id);
    }

    [Fact]
    public void DeleteAfterOnTheLastMessageRemovesNothing()
    {
        using var store = new ChatStore(TempDir());
        var conversation = store.Create("Branch", "m");
        store.Append(conversation.Id, "user", "one");
        var last = store.Append(conversation.Id, "assistant", "two");
        Assert.Equal(0, store.DeleteAfter(conversation.Id, last.Id));
        Assert.Equal(2, store.Messages(conversation.Id).Count);
    }
}
