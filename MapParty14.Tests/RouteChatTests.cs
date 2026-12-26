using MapParty14.Core;
using Xunit;

namespace MapParty14.Tests;

public class ChatLineTests
{
    [Theory]
    [InlineData("<flag>", true)]
    [InlineData("My map: <flag>", true)]
    [InlineData("/shout hi", false)]
    [InlineData("two\nlines", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void Guard(string line, bool ok) => Assert.Equal(ok, ChatLines.IsSendable(line));

    [Fact]
    public void TooLongIsRefused() => Assert.False(ChatLines.IsSendable(new string('a', 401)));

    [Fact]
    public void PlaceholdersFollowMapPartyAssist()
    {
        Assert.Equal("Next: Ann Lee <flag>", ChatLines.Fill("Next: <name> <flag>", ChatLines.DefaultAnnounce, "Ann Lee@Zurvan"));
        Assert.Equal("Ann <flag>", ChatLines.Fill("<firstname> <flag>", ChatLines.DefaultAnnounce, "Ann Lee@Zurvan"));
        Assert.Equal("Ann Lee@Zurvan <flag>", ChatLines.Fill("<fullname> <flag>", ChatLines.DefaultAnnounce, "Ann Lee@Zurvan"));
        Assert.Equal("<flag>", ChatLines.Fill("  ", ChatLines.DefaultAnnounce, "Ann Lee@Zurvan")); // blank falls back
        Assert.Equal("<flag>", ChatLines.Fill("<name> <flag>", ChatLines.DefaultAnnounce, null));
        Assert.Null(ChatLines.PartyCommand("/random"));
        Assert.Equal("/p <flag>", ChatLines.PartyCommand("<flag>"));
    }

    [Fact]
    public void OutboxSpacesLinesAndRefusesABurst()
    {
        var o = new Outbox();
        Assert.True(o.Enqueue("/p a"));
        Assert.True(o.Enqueue("/p b"));
        Assert.True(o.Enqueue("/p c"));
        Assert.False(o.Enqueue("/p d"));
        Assert.Equal("/p a", o.Due(10_000));
        Assert.Null(o.Due(11_999));
        Assert.Equal("/p b", o.Due(12_000));
        Assert.Equal("/p c", o.Due(14_000));
        Assert.Null(o.Due(99_000));
    }
}
