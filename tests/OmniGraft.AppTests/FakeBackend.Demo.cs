using OmniGraft.App;

namespace OmniGraft.AppTests;

internal sealed partial class FakeBackend
{
    public List<string> DemosOpened { get; } = [];
    public int DemosClosed { get; private set; }
    public Exception? DemoProblem { get; set; }
    public void OpenDemo(IReadOnlyList<string> options) { if (DemoProblem is { } e) throw e; DemosOpened.Add(string.Join(' ', options)); }
    public void CloseDemo() => DemosClosed++;
}
