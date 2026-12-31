using System.Globalization;

namespace OmniGraft.Core;

/// <summary>How many of something, in a sentence for a person. Files and the output of commands have a form of their own, which never changes.</summary>
public static class MessageNumbers
{
    /// The form that the person chose in the window. Without one, as Windows has it.
    public static NumberFormatInfo? Chosen { get; set; }

    public static string Count(long count) => count.ToString("N0", Chosen ?? NumberFormatInfo.CurrentInfo);

    public static string Money(decimal amount) => amount.ToString("N2", Chosen ?? NumberFormatInfo.CurrentInfo);

    /// With one decimal, unless that is a zero.
    public static string Tenths(double number) => number.ToString("0.#", Chosen ?? NumberFormatInfo.CurrentInfo);
}
