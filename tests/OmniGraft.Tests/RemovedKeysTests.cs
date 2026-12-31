using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class RemovedKeysTests : IDisposable
{
    private readonly ScratchFolder temp = new();
    private readonly Made made = new();
    private RemovedKeys Keys => new(temp.Folder("own"), made);
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
    public void Dispose() => temp.Dispose();

    private sealed class Made : Dictionary<string, (string Text, bool Expands)>, IUserVariables
    {
        public (string Text, bool Expands)? Read(string name) => TryGetValue(name, out var its) ? its : null;
        public void Write(string name, (string Text, bool Expands)? value) { if (value is { } its) this[name] = its; else Remove(name); }
    }

    [Fact]
    public void AKeyGoesAndComesBackAsItWas()
    {
        made["ANTHROPIC_API_KEY"] = ("made-up %USERPROFILE% key", true);
        made["Path"] = ("C:\\x", false);
        Keys.Remove(["ANTHROPIC_API_KEY", "Path", "CODEX_API_KEY"], Now);
        Assert.Equal(["Path"], made.Keys);
        Assert.Equal([new RemovedKey("ANTHROPIC_API_KEY", Now)], Keys.All());
        Assert.DoesNotContain("made-up", File.ReadAllText(temp.At("own", RemovedKeys.FileName)));
        Keys.PutBack("ANTHROPIC_API_KEY", Now);
        Assert.Equal(("made-up %USERPROFILE% key", true), made["ANTHROPIC_API_KEY"]);
        Assert.Empty(Keys.All());
        Assert.False(File.Exists(temp.At("own", RemovedKeys.FileName)));
    }

    [Fact]
    public void NothingIsWrittenOver()
    {
        made["CODEX_API_KEY"] = ("first", false);
        Keys.Remove(["CODEX_API_KEY"], Now);
        made["CODEX_API_KEY"] = ("second", false);
        Assert.Throws<GraftException>(() => Keys.PutBack("CODEX_API_KEY", Now));
        Assert.Equal("second", made["CODEX_API_KEY"].Text);
        Assert.Single(Keys.All());
        // Both are kept, as each can be the only copy.
        Keys.Remove(["CODEX_API_KEY"], Now.AddDays(1));
        Assert.Equal(2, Keys.All().Count);
        Keys.PutBack("CODEX_API_KEY", Now);
        Assert.Equal("first", made["CODEX_API_KEY"].Text);
        Assert.Equal([new RemovedKey("CODEX_API_KEY", Now.AddDays(1))], Keys.All());
        made["CODEX_API_KEY"] = ("second", false);
        File.WriteAllText(temp.At("own", RemovedKeys.FileName), "[{]");
        Assert.Throws<GraftException>(() => Keys.Remove(["CODEX_API_KEY"], Now));
        Assert.Equal("second", made["CODEX_API_KEY"].Text);
    }
}
