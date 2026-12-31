using OmniGraft.Core;

namespace OmniGraft.App;

/// AI services with a key of their own, which the command of an account can use instead of its sign-in.
internal partial interface IBackend
{
    ServiceBook Services();
    /// Null keeps the key or the headers that are saved.
    ApiService SaveService(ApiService its, string? key, IReadOnlyList<ServiceHeader>? headers);
    /// What a test found, and nothing else of it, as it can have been changed or removed meanwhile.
    void KeepModels(ApiService its, IReadOnlyList<string> models);
    string KeyOf(ApiService its);
    ApiService CopyService(ApiService its);
    ApiService MoveService(ApiService its, string host);
    void RemoveService(ApiService its);
    void ShiftService(ApiService its, int by);
    void UseService(Account account, string? id);
    Task<ServiceCheck> CheckServiceAsync(ApiService its, CancellationToken cancel);
    Task<IReadOnlyList<(string Host, TimeSpan? Took)>> ServiceSpeedsAsync(ApiService its, CancellationToken cancel);
    Task<string> ServiceBalanceAsync(ApiService its, CancellationToken cancel);
    Task<ServiceReply> AskServiceAsync(ApiService its, string model, string question, CancellationToken cancel);
}

internal sealed partial class LiveBackend
{
    private ApiServices OwnServices { get; } = new(AccountStore.DefaultRoot);
    public ServiceBook Services() => OwnServices.Load();
    public ApiService SaveService(ApiService its, string? key, IReadOnlyList<ServiceHeader>? headers) => OwnServices.SaveParts(its, key, headers);
    public void KeepModels(ApiService its, IReadOnlyList<string> models) => OwnServices.KeepModels(its.Id, models);
    public string KeyOf(ApiService its) => OwnServices.KeyOf(its.Id);
    public ApiService CopyService(ApiService its) => OwnServices.Copy(its);
    public ApiService MoveService(ApiService its, string host) => OwnServices.Move(its, host);
    public void RemoveService(ApiService its) => OwnServices.Remove(its.Id);
    public void ShiftService(ApiService its, int by) => OwnServices.Shift(its.Id, by);
    public void UseService(Account account, string? id) => OwnServices.Use(account, id);
    public Task<ServiceCheck> CheckServiceAsync(ApiService its, CancellationToken cancel) => ServiceClient.CheckAsync(its, cancel);
    public Task<IReadOnlyList<(string Host, TimeSpan? Took)>> ServiceSpeedsAsync(ApiService its, CancellationToken cancel) => ServiceClient.SpeedsAsync(its, cancel);
    public Task<string> ServiceBalanceAsync(ApiService its, CancellationToken cancel) => ServiceClient.BalanceAsync(its, cancel);
    public Task<ServiceReply> AskServiceAsync(ApiService its, string model, string question, CancellationToken cancel) => ServiceClient.AskAsync(its, model, question, cancel);
}

/// Nothing of it is asked, and there are no keys.
internal partial class DemoBackend
{
    private ServiceBook services = new()
    {
        Services = [.. ReadyServices.All.Where(s => s.Name is "OpenRouter" or "MiniMax" or "Ollama").Select((s, i) => s with { Id = $"demo{i}", Note = i == 0 ? "For long tasks at the end of the week" : "", Models = [.. new[] { s.Model, s.Opus, s.Sonnet, s.Haiku, s.CodexModel }.Where(m => m.Length > 0).Distinct()] })],
    };

    public ServiceBook Services() { lock (gate) return services; }
    private ServiceBook Change(Func<ServiceBook, ServiceBook> change) { lock (gate) return services = change(services); }
    public ApiService SaveService(ApiService its, string? key, IReadOnlyList<ServiceHeader>? headers)
    {
        if (its.Problem() is { } wrong) throw new GraftException(wrong);
        var saved = its.Id.Length > 0 ? its : its with { Id = $"demo{Services().Services.Count}{its.Name.Length}" };
        Change(b => b with { Services = b.Services.Any(s => s.Id == saved.Id) ? [.. b.Services.Select(s => s.Id == saved.Id ? saved : s)] : [.. b.Services, saved] });
        return saved;
    }
    public void KeepModels(ApiService its, IReadOnlyList<string> models) => Change(b => b with { Services = [.. b.Services.Select(s => s.Id == its.Id ? s with { Models = models } : s)] });
    public string KeyOf(ApiService its) => "made-up-key";
    public ApiService CopyService(ApiService its) => SaveService(its with { Id = "", Name = its.Name + " 2" }, null, null);
    public ApiService MoveService(ApiService its, string host) => SaveService(its.At(host), null, null);
    public void RemoveService(ApiService its) => Change(b => b with { Services = [.. b.Services.Where(s => s.Id != its.Id)], Uses = [.. b.Uses.Where(u => u.Service != its.Id)] });
    public void ShiftService(ApiService its, int by) => Change(b =>
    {
        var all = b.Services.Where(s => s.Id != its.Id).ToList();
        all.Insert(Math.Clamp(b.Services.ToList().FindIndex(s => s.Id == its.Id) + by, 0, all.Count), its);
        return b with { Services = all };
    });
    public void UseService(Account account, string? id) => Change(b => b with { Uses = [.. b.Uses.Where(u => u.App != Providers.Key(account.Provider) || u.Created != account.Created || u.Account != (account.DataDir ?? "")), .. id is null ? Array.Empty<ServiceUse>() : [new(Providers.Key(account.Provider), account.DataDir ?? "", account.Created, id)]] });
    public Task<ServiceCheck> CheckServiceAsync(ApiService its, CancellationToken cancel) => Task.FromResult(new ServiceCheck(TimeSpan.FromMilliseconds(240), its.Models));
    public Task<IReadOnlyList<(string Host, TimeSpan? Took)>> ServiceSpeedsAsync(ApiService its, CancellationToken cancel) =>
        Task.FromResult<IReadOnlyList<(string, TimeSpan?)>>([.. its.OtherHosts.Prepend(new Uri(its.Addresses[0]).GetLeftPart(UriPartial.Authority)).Select((h, i) => (h, (TimeSpan?)TimeSpan.FromMilliseconds(310 - 120 * i)))]);
    public Task<string> ServiceBalanceAsync(ApiService its, CancellationToken cancel) => Task.FromResult("12.40 USD");
    public Task<ServiceReply> AskServiceAsync(ApiService its, string model, string question, CancellationToken cancel) =>
        Task.FromResult(new ServiceReply(Phrase.Of("The demo asks nobody. An answer would stand here."), TimeSpan.FromMilliseconds(900 + model.Length * 40)));
}
