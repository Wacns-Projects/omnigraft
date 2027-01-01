using System.Globalization;
using System.Text;

namespace OmniGraft.Core;

/// What stands in the file. It is for programs, so it isn't translated.
public sealed partial class Metrics
{
    private const string First = "# Written by OmniGraft.";

    /// No times stand beside the values, as the textfile collector refuses a file with them. When a limit was read is a value of its own.
    public static string Text(PcUsage its)
    {
        var text = new StringBuilder(First).Append('\n');
        void Add(string name, string help, IEnumerable<(string Labels, double Value)> values)
        {
            var all = values.DistinctBy(v => v.Labels).ToList();
            if (all.Count == 0) return;
            text.Append($"# HELP {name} {help}\n# TYPE {name} gauge\n");
            foreach (var (labels, value) in all) text.Append(CultureInfo.InvariantCulture, $"{name}{labels} {value:0.######}\n");
        }
        static string Of(PcAccount a, PcLimit? l = null) => $"{{app=\"{Label(a.App)}\",account=\"{Label(a.Name)}\"{(l is null ? "" : $",limit=\"{Label(l.Name)}\"")}}}";
        var limits = its.Accounts.SelectMany(a => a.Limits.Select(l => (Account: a, Limit: l))).ToList();
        Add("omnigraft_limit_remaining_ratio", "How much of a limit is left, from 0 to 1, as last read.", limits.Select(l => (Of(l.Account, l.Limit), l.Limit.Left / 100)));
        Add("omnigraft_limit_reset_timestamp_seconds", "When a limit resets.", limits.Where(l => l.Limit.Resets is not null).Select(l => (Of(l.Account, l.Limit), (double)l.Limit.Resets!.Value.ToUnixTimeSeconds())));
        Add("omnigraft_limits_read_timestamp_seconds", "When the limits of an account were last read.", its.Accounts.Where(a => a.Read is not null).Select(a => (Of(a), (double)a.Read!.Value.ToUnixTimeSeconds())));
        Add("omnigraft_tokens_30d", "Tokens counted on this PC in the last 30 days.", its.Accounts.Select(a => (Of(a), (double)a.Tokens)));
        Add("omnigraft_estimated_cost_30d_usd", "What they would cost at API prices. This is not a bill.", its.Accounts.Select(a => (Of(a), a.Cost)));
        Add("omnigraft_written_timestamp_seconds", "When OmniGraft wrote this.", [("", its.At.ToUnixTimeSeconds())]);
        return text.ToString();
    }

    private static string Label(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n");
}
