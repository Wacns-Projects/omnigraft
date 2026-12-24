using System.Runtime.InteropServices;
using System.Text;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.Tests;

public sealed class AntigravityWorkTests : IDisposable
{
    private const string Columns = "conversation_id TEXT, status TEXT, not_fully_idle numeric", Idle = "CASCADE_RUN_STATUS_IDLE";
    private readonly string data = Directory.CreateTempSubdirectory("og-work-").FullName;
    private readonly List<nint> open = [];

    private string Place => Path.Combine(data, "antigravity-cli");

    public void Dispose()
    {
        foreach (var connection in open) sqlite3_close_v2(connection);
        Directory.Delete(data, true);
    }

    /// Stays open, as it is while Antigravity runs.
    private void Database(string name, params string[] sql)
    {
        var file = Path.Combine(Place, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Assert.Equal(0, sqlite3_open_v2(Encoding.UTF8.GetBytes(file + '\0'), out var connection, 6, 0));
        open.Add(connection);
        foreach (var one in sql.Prepend("PRAGMA journal_mode = WAL")) Assert.Equal(0, sqlite3_exec(connection, Encoding.UTF8.GetBytes(one + '\0'), 0, 0, 0));
    }

    private void Listed(string? status, int notIdle = 0) => Database("conversation_summaries.db", $"CREATE TABLE conversation_summaries ({Columns})",
        $"INSERT INTO conversation_summaries VALUES ('0', '{Idle}', 0)", $"INSERT INTO conversation_summaries VALUES ('1', {(status is null ? "NULL" : $"'{status}'")}, {notIdle})");

    private void Steps(params int[] status) =>
        Database(@"conversations\1.db", ["CREATE TABLE steps (idx integer, status integer)", .. status.Select((s, i) => $"INSERT INTO steps VALUES ({i}, {s})")]);

    private bool MayAsk()
    {
        try { AntigravityWork.RefuseIfAny(data); return true; }
        catch (AtWorkException) { return false; }
    }

    [Fact]
    public void Without_any_conversations_the_limits_can_be_asked_for() => Assert.True(MayAsk());

    [Theory]
    [InlineData(Idle, 0, true)]
    [InlineData("", 0, true)]
    [InlineData(null, 0, true)]
    [InlineData(Idle, 1, false)]
    [InlineData("CASCADE_RUN_STATUS_RUNNING", 0, false)]
    [InlineData("CASCADE_RUN_STATUS_BUSY", 0, false)]
    [InlineData("CASCADE_RUN_STATUS_CANCELING", 0, false)]
    [InlineData("CASCADE_RUN_STATUS_SOMETHING_NEW", 0, false)]
    public void The_list_tells_whether_one_is_at_work(string? status, int notIdle, bool mayAsk)
    {
        Listed(status, notIdle);
        Assert.Equal(mayAsk, MayAsk());
    }

    [Theory]
    [InlineData(9, false)]
    [InlineData(2, false)]
    [InlineData(8, false)]
    [InlineData(99, false)]
    [InlineData(3, true)]
    [InlineData(6, true)]
    [InlineData(7, true)]
    public void A_step_counts_even_when_the_list_says_that_all_is_done(int status, bool mayAsk)
    {
        Listed(Idle);
        Steps(3, status);
        Assert.Equal(mayAsk, MayAsk());
    }

    [Fact]
    public void A_list_of_an_older_version_without_a_state_does_not_stop_the_check()
    {
        Database("conversation_summaries.db", "CREATE TABLE conversation_summaries (conversation_id TEXT)", "INSERT INTO conversation_summaries VALUES ('1')");
        Assert.True(MayAsk());
    }

    [Fact]
    public void What_cannot_be_read_counts_as_at_work()
    {
        Directory.CreateDirectory(Place);
        File.WriteAllText(Path.Combine(Place, "conversation_summaries.db"), "This is no database, but a made-up text that is long enough to look like one.");
        Assert.False(MayAsk());
    }

    [Fact]
    public void An_account_is_judged_by_the_folder_its_own_command_uses()
    {
        var home = Path.Combine(data, "home");
        var account = new Account { Provider = Provider.Antigravity, Name = "work", DataDir = Path.Combine(data, "data"), HomeDir = home };
        Assert.Equal(Path.Combine(home, ".gemini"), Usage.AntigravityData(Usage.AntigravityStart(account, @"C:\Apps\agy.exe")));
        Assert.Equal(TokenRecords.Home(Account.Default(Provider.Antigravity)), Usage.AntigravityData(Usage.AntigravityStart(Account.Default(Provider.Antigravity), @"C:\Apps\agy.exe")));
    }

    [DllImport("winsqlite3.dll")] private static extern int sqlite3_open_v2(byte[] file, out nint connection, int flags, nint system);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_exec(nint connection, byte[] sql, nint use, nint data, nint error);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_close_v2(nint connection);
}
