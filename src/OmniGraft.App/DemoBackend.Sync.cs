using System.Text.Json.Nodes;
using OmniGraft.Core;

namespace OmniGraft.App;

internal partial class DemoBackend
{
    public ISettingsSync Sync => demoSync ??= new();
    private DemoSync? demoSync;

    /// Another PC that isn't there. Nothing is read or written.
    internal sealed class DemoSync : ISettingsSync
    {
        internal const string Folder = @"D:\Cloud";
        internal SyncState State { get; set; } = new();
        internal bool IsMissing { get; set; }
        internal SyncFile? More { get; set; }
        internal bool IsDamaged { get; set; }
        private static readonly string other = new('b', 32);

        private static IReadOnlyDictionary<string, SyncEntry> Entries(params (string Name, JsonNode Value)[] all) => all.ToDictionary(a => a.Name, a => new SyncEntry(a.Value, DateTimeOffset.Now.AddHours(-2).ToUnixTimeMilliseconds(), other));
        public SyncState Load() => State;
        public void Save(SyncState state) => State = state;
        public string? Refuses(string folder) => null;
        public SyncRead Read(string folder, string own) => new(!IsMissing, IsMissing ? [] : [.. More is null ? [] : new[] { More }, new(other, "", Entries(("Theme", "Dark"), ("Rings", true), ("AlertBelow", 20), ("AlertWhenBack", false), ("QuietAtNight", true), ("PanelSize", "Compact")))]) { Damaged = IsDamaged ? [new('e', 32)] : [] };
        public void Write(string folder, SyncFile file) { }
        public void Remove(string folder, SyncState state) { }
    }
}
