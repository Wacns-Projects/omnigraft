using OmniGraft.Core;

namespace OmniGraft.App;

/// API services. What changes something hands back what is wrong, or null.
internal sealed partial class MainModel
{
    public Task<ServiceBook> ServicesAsync() => Task.Run(backend.Services);
    public Task<string?> SaveServiceAsync(ApiService its, string? key, IReadOnlyList<ServiceHeader>? headers) => TryAsync(() => backend.SaveService(its, key, headers), Phrase.Of("The service couldn’t be saved."));
    public Task<string> KeyOfAsync(ApiService its) => Task.Run(() => backend.KeyOf(its));
    public Task<string?> CopyServiceAsync(ApiService its) => TryAsync(() => backend.CopyService(its), Phrase.Of("The service couldn’t be copied."));
    public Task<string?> RemoveServiceAsync(ApiService its) => TryAsync(() => backend.RemoveService(its), Phrase.Of("The service couldn’t be removed."));
    public Task<string?> ShiftServiceAsync(ApiService its, int by) => TryAsync(() => backend.ShiftService(its, by), Phrase.Of("The service couldn’t be saved."));
    public Task<string?> UseServiceAsync(AccountRow row, string? id) => TryAsync(() => { RefuseWhileErasing(row.Account); backend.UseService(row.Account, id); }, Phrase.Of("The service couldn’t be chosen."));

    /// Says how long it took, and keeps the names of its models for the lists.
    public Task<string> TestServiceAsync(ApiService its) => AnswerAsync(async cancel =>
    {
        var check = await backend.CheckServiceAsync(its, cancel);
        if (check.Models is not { } models) return Phrase.Of($"It answers after {Delay(check.Took)}, but gives no list of models, so the key wasn’t tried.");
        await Task.Run(() => backend.KeepModels(its, models), cancel);
        return Phrase.Count(models.Count, $"It answers after {Delay(check.Took)} and offers 1 model.", $"It answers after {Delay(check.Took)} and offers {Numbers.Count(models.Count):count} models.");
    });

    /// Measures all its addresses, and goes on with the fastest one.
    public Task<string> FastestServiceAsync(ApiService its) => AnswerAsync(async cancel =>
    {
        var speeds = await backend.ServiceSpeedsAsync(its, cancel);
        if (speeds.Where(s => s.Took is not null).OrderBy(s => s.Took).Select(s => s.Host).FirstOrDefault() is not { } best) return Phrase.Of("None of its addresses answers.");
        if (best != speeds[0].Host) await Task.Run(() => backend.MoveService(its, best), cancel);
        var all = string.Join(Phrase.Comma, speeds.Select(s => $"{s.Host}: {(s.Took is { } took ? Delay(took) : Phrase.Of("no answer"))}"));
        return best == speeds[0].Host ? Phrase.Of($"The address in use is the fastest. {all}") : Phrase.Of($"Now uses {best}, the fastest. {all}");
    });

    public Task<string> ServiceBalanceAsync(ApiService its) => AnswerAsync(async cancel => { var left = await backend.ServiceBalanceAsync(its, cancel); return Phrase.Of($"Left: {left}"); });

    public async Task<(string Text, string Took)> AskServiceAsync(ApiService its, string model, string question)
    {
        var took = "";
        var text = await AnswerAsync(async cancel => { var reply = await backend.AskServiceAsync(its, model, question, cancel); took = Delay(reply.Took); return reply.Text; });
        return (text, took);
    }

    internal static string Delay(TimeSpan took) => took.TotalSeconds < 1 ? Phrase.Of($"{Numbers.Count((int)took.TotalMilliseconds)} ms") : Phrase.Of($"{took.TotalSeconds.ToString("0.0", Numbers.Of())} s");

    private async Task<string> AnswerAsync(Func<CancellationToken, Task<string>> work)
    {
        try { return await work(quitting.Token); }
        catch (OperationCanceledException) { return ""; }
        catch (Exception e) when (e is not OutOfMemoryException) { return Problem.Describe(e, Phrase.Of("The service couldn’t be asked.")); }
    }
}
