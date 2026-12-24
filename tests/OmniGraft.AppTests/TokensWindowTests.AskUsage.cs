using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using OmniGraft.App;
using OmniGraft.Core;
using Xunit;

namespace OmniGraft.AppTests;

public sealed partial class TokensWindowTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2.25)]
    public void How_an_assistant_can_ask_is_copied_and_what_is_sent_is_said_first(double scale) => OnWindowThread(async () =>
    {
        var before = TextSize.Scale;
        TextSize.Scale = scale;
        try
        {
            const string program = @"C:\Users\Zoë Ünal\cli\omnigraft.exe";
            KeyValuePair<string, string>[] variables = [new("OMNIGRAFT_HOME", @"D:\Zoë’s files")];
            var (copied, said) = (new List<string>(), new List<string>());
            var dialog = new AskUsageDialog(program, "Claude: default, account 2 (here “jane”)", variables) { Left = -20_000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, Copy = copied.Add, Announce = part => said.Add(((TextBlock)part).Text) };
            dialog.Show();
            async Task Settled() => await dialog.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Settled();
            var body = (FrameworkElement)dialog.FindName("Root");
            Assert.Contains("sends them to its maker", ((TextBlock)dialog.FindName("Sent")).Text);
            Assert.Contains("here “jane”", ((TextBlock)dialog.FindName("Names")).Text);
            Assert.Contains("Reconnect", ((TextBlock)dialog.FindName("Update")).Text);
            foreach (var name in new[] { "Copy the line for Claude Code", "Copy the text for Claude app", "Copy the line for Codex" })
            {
                Inside<Button>(body).Single(b => AutomationProperties.GetName(b) == name).RaiseEvent(new(ButtonBase.ClickEvent));
                await Settled();
                Assert.Single((IEnumerable<AskUsagePlace>)((ItemsControl)dialog.FindName("Places")).ItemsSource, p => p.Answer == "Copied.");
            }
            Assert.Equal([McpSetup.ClaudeCode(program, variables), McpSetup.ClaudeApp(program, variables), McpSetup.Codex(program, variables)], copied);
            Assert.Equal(["Copied.", "Copied.", "Copied."], said);
            foreach (var part in Inside<FrameworkElement>(body).Where(p => p is Button or TextBox or TextBlock { Text.Length: > 0 } && p.IsVisible))
                Assert.InRange(part.TransformToAncestor(body).TransformBounds(new(0, 0, part.ActualWidth, 1)).Right, 1, body.ActualWidth + 0.5);
            var controls = Inside<Control>(body).Where(c => c is Button or TextBox).ToList();
            Assert.Equal(7, controls.Count(c => c.Focusable && c.IsTabStop && (AutomationProperties.GetName(c).Length > 0 || c == dialog.FindName("CloseButton"))));
            dialog.Close();
        }
        finally { TextSize.Scale = before; }
    });
}
