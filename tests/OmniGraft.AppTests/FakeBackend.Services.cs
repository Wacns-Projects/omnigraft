using OmniGraft.App;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public ServiceBook Provided { get; set; } = new();
    public List<(ApiService Its, string? Key, IReadOnlyList<ServiceHeader>? Headers)> ServicesSaved { get; } = [];
    public Exception? ProviderProblem { get; set; }

    public ServiceBook Services() => Provided;
    public ApiService SaveService(ApiService its, string? key, IReadOnlyList<ServiceHeader>? headers)
    {
        if (ProviderProblem is { } e) throw e;
        var saved = its.Id.Length > 0 ? its : its with { Id = $"s{Provided.Services.Count}" };
        ServicesSaved.Add((saved, key, headers));
        Provided = Provided with { Services = [.. Provided.Services.Where(s => s.Id != saved.Id), saved] };
        return saved;
    }
    public void KeepModels(ApiService its, IReadOnlyList<string> models) => Provided = Provided with { Services = [.. Provided.Services.Select(s => s.Id == its.Id ? s with { Models = models } : s)] };
    public string KeyOf(ApiService its) => ProviderProblem is { } e ? throw e : "made-up-key";
    public ApiService CopyService(ApiService its) => SaveService(its with { Id = "" }, null, null);
    public ApiService MoveService(ApiService its, string host) => SaveService(its.At(host), null, null);
    public void RemoveService(ApiService its) => Provided = Provided with { Services = [.. Provided.Services.Where(s => s.Id != its.Id)] };
    public void ShiftService(ApiService its, int by) { }
    public void UseService(Account account, string? id) => Provided = Provided with { Uses = id is null ? [] : [new(Providers.Key(account.Provider), account.DataDir ?? "", account.Created, id)] };
    public Task<ServiceCheck> CheckServiceAsync(ApiService its, CancellationToken cancel) => ProviderProblem is { } e ? Task.FromException<ServiceCheck>(e) : Task.FromResult(new ServiceCheck(TimeSpan.FromMilliseconds(250), ["big", "small"]));
    public Task<IReadOnlyList<(string Host, TimeSpan? Took)>> ServiceSpeedsAsync(ApiService its, CancellationToken cancel) =>
        Task.FromResult<IReadOnlyList<(string, TimeSpan?)>>([("https://api.example.com", TimeSpan.FromSeconds(2)), ("https://eu.example.com", TimeSpan.FromMilliseconds(90))]);
    public Task<string> ServiceBalanceAsync(ApiService its, CancellationToken cancel) => Task.FromResult("3.10 USD");
    public Task<ServiceReply> AskServiceAsync(ApiService its, string model, string question, CancellationToken cancel) => Task.FromResult(new ServiceReply($"{model}: {question}", TimeSpan.FromSeconds(1.5)));
}
