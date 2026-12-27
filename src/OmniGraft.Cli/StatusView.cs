using System.Globalization;
using OmniGraft.Core;

/// <summary>What `omnigraft status` writes for a person. Faults is null when the page couldn't be read.</summary>
internal static class StatusView
{
    public static IEnumerable<(string Text, bool IsProblem)> Lines(IReadOnlyList<(Provider App, IReadOnlyList<ServiceFault>? Faults)> answers)
    {
        if (answers.Count == 0) yield return ("None of the apps whose status page OmniGraft knows was found here. Name one to check it anyway, such as 'omnigraft status claude'.", false);
        foreach (var (app, faults) in answers)
        {
            var (name, maker, page) = (Providers.Label(app), ServiceStatus.MakerOf(app), ServiceStatus.PageOf(app));
            if (!AppParts.HasDesktop(app)) yield return ($"{name}: not checked. OmniGraft can't read a status page of {maker} yet.", false);
            else if (page is null) yield return ($"{name}: not checked. {maker}'s public status pages cover only its edition for enterprises.", false);
            else if (faults is null) yield return ($"{name}: the status page couldn't be read. It is at {page}", true);
            else if (faults.Count == 0) yield return ($"{name}: {maker} reports no fault. {page}", false);
            else
            {
                yield return ($"{name}: {maker} reports {(faults.Count == 1 ? "a fault" : $"{faults.Count} faults")}. {page}", false);
                foreach (var fault in faults) yield return ("  " + Line(fault), false);
            }
        }
    }

    private static string Line(ServiceFault fault)
    {
        var more = new[]
        {
            fault.Impact == ServiceStatus.NoImpact ? "" : fault.Impact,
            fault.Since is { } since ? $"since {since.ToLocalTime().ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture)}" : "",
            fault.MayBeFixed ? "may be fixed by now" : "",
        }.Where(t => t.Length > 0).ToList();
        return more.Count == 0 ? fault.Title : $"{fault.Title} ({string.Join(", ", more)})";
    }
}
