using System.Diagnostics;
using Xunit;

namespace OmniGraft.Tests;

public sealed class HookCallTests
{
    [Fact]
    public async Task The_command_ends_well_whatever_it_is_given()
    {
        var command = Path.Combine(AppContext.BaseDirectory, "omnigraft.dll");
        foreach (var arguments in new[] { "hook", "hook claude", "hook claude x y", "hook claude 0123456789abcdef 0123456789ABCDEF" })
        {
            using var its = Process.Start(new ProcessStartInfo("dotnet", $"\"{command}\" {arguments}") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })!;
            try { its.StandardInput.Write("{\"hook_event_name\":\"PermissionRequest\",\"session_id\":\"s\",\"tool_name\":\"Bash\",\"tool_input\":{}}"); its.StandardInput.Close(); } catch (IOException) { }
            var said = await its.StandardOutput.ReadToEndAsync() + await its.StandardError.ReadToEndAsync();
            await its.WaitForExitAsync();
            Assert.Equal((0, ""), (its.ExitCode, said));
        }
    }
}
