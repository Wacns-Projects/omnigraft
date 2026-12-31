using System.IO;
using OmniGraft.Core;

namespace OmniGraft.App;

/// <summary>The same as SyncFiles for a folder of this PC. For one at a storage service, our own folder has a copy of it, which is brought up to date before each reading and sent after each writing.</summary>
/// <param name="typed">The service that was typed in a window that is still open.</param>
internal sealed class WebSync(SyncFiles files, WebFolder web, WebFolder typed) : ISettingsSync
{
    private WebFolder? Of(string folder) => folder.Length == 0 ? null : Files.Same(folder, web.Mirror) ? web : Files.Same(folder, typed.Mirror) ? typed : null;

    public SyncState Load() => files.Load();
    public void Save(SyncState state) => files.Save(state);
    public string? Named(string folder) => Of(folder) is not { } its ? null : HiddenNames.Hides || its.Host is not { } host ? Phrase.Of("your storage service") : host;
    public string Connect(string address, string user, string password, string? region)
    {
        typed.ConnectAsync(address, user, password, region).GetAwaiter().GetResult();
        return typed.Mirror;
    }

    public string Keep(string folder)
    {
        if (Of(folder) != typed) { typed.Forget(); return folder; }
        web.TakeOver(typed);
        return web.Mirror;
    }

    public string? Refuses(string folder) => Of(folder) is not { } its ? files.Refuses(folder) : its.Host is null ? Phrase.Of("The address of your storage service is missing. Set it up again.") : null;

    public SyncRead Read(string folder, string own)
    {
        if (Of(folder) is { } its)
            try { its.PullAsync().GetAwaiter().GetResult(); }
            catch (Exception e) when (e is GraftException or IOException or UnauthorizedAccessException) { return new(false, []); }
        return files.Read(folder, own);
    }

    public void Write(string folder, SyncFile file)
    {
        files.Write(folder, file);
        if (Of(folder) is { } its) its.PushAsync(Path.GetFileName(SyncFiles.FileIn(folder, file.Id))).GetAwaiter().GetResult();
    }

    public void Remove(string folder, SyncState state)
    {
        var its = Of(folder);
        its?.PullAsync().GetAwaiter().GetResult();
        files.Remove(folder, state);
        if (its is null) return;
        its.RemoveAsync(Path.GetFileName(SyncFiles.FileIn(folder, state.Id))).GetAwaiter().GetResult();
        its.Forget();
    }
}
