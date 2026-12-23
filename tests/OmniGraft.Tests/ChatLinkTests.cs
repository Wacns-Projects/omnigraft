using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class ChatLinkTests
{
    private const string Id = "0198a2b4-1111-7222-8333-abcdefabcdef";

    [Theory]
    [InlineData("omnigraft://claude/" + Id)]
    [InlineData("omnigraft://chatgpt/" + Id + "/0a1b2c3d-1234567890123-2")]
    [InlineData("omnigraft://antigravity/" + Id + "/ffffffff-0-0")]
    public void ALinkIsReadBackAsItWasWritten(string text) => Assert.Equal(text, ChatLink.Parse(text)!.ToString());

    [Fact]
    public void CapitalsAndASlashAtTheEndMakeNoDifference() => Assert.Equal(new(Provider.Claude, Id), ChatLink.Parse($"OmniGraft://CLAUDE/{Id.ToUpperInvariant()}/"));

    [Theory]
    [InlineData("")]
    [InlineData("omnigraft://claude")]
    [InlineData("omnigraft://claude/")]
    [InlineData("omnigraft://word/" + Id)]
    [InlineData("omnigraft://claude/../" + Id)]
    [InlineData("omnigraft://claude/" + Id + "?a=b")]
    [InlineData("omnigraft://claude/" + Id + "\n")]
    [InlineData("omnigraft://claude/" + Id + " --demo")]
    [InlineData("omnigraft://claude/" + Id + "\" --demo")]
    [InlineData("omnigraft://claude/%2e%2e/" + Id)]
    [InlineData("omnigraft://claude/" + Id + "/1")]
    [InlineData("omnigraft://claude/" + Id + "/00000000--1-0")]
    [InlineData("omnigraft://claude/" + Id + "/00000000-9999999999999999999-0")]
    [InlineData("omnigraft://claude/" + Id + "/٠٠٠٠٠٠٠٠-١-٢")]
    [InlineData("omnigraft://claude/------------------------------------")]
    [InlineData("https://claude/" + Id)]
    public void AnythingElseIsNoLink(string text) => Assert.Null(ChatLink.Parse(text));

    [Fact]
    public void AStepIsFoundInTheFileOfItsChatAndNowhereElse()
    {
        var chat = new Chat(Account.Default(Provider.Claude), Id, @"X:\one.jsonl", "", "", default);
        var place = new StepPlace(chat.File, 77, 1);
        Assert.Equal(place, ChatLink.To(chat, place)!.PlaceIn(chat));
        Assert.Null(ChatLink.To(chat, new StepPlace(@"X:\other.jsonl", 77, 1)));
        Assert.Null(ChatLink.To(chat)!.PlaceIn(chat));
        Assert.Null(ChatLink.Parse($"omnigraft://claude/{Id}/00000004-77-1")!.PlaceIn(chat));
        Assert.Null(ChatLink.To(chat with { Id = "not a plain one" }));
    }
}
