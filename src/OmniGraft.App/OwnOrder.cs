namespace OmniGraft.App;

/// <summary>The person's order of the things that a menu has, saved by name. Pages and the menu by the clock both use it.</summary>
internal static class OwnOrder<T> where T : struct, Enum
{
    private static readonly T[] all = Enum.GetValues<T>();

    /// Every one of them. One that the saved order doesn't know, as it is new, comes after the one it follows originally.
    public static IReadOnlyList<T> Of(IEnumerable<string> saved)
    {
        // By name only, as a number would be read as one of them too.
        var names = Enum.GetNames<T>();
        return [.. Names(saved).Where(names.Contains).Select(Enum.Parse<T>)];
    }

    /// Also those that only a newer version has, in their places.
    private static List<string> Names(IEnumerable<string> saved)
    {
        var order = saved.ToList();
        for (var i = 0; i < all.Length; i++)
            if (!order.Contains($"{all[i]}")) order.Insert(i == 0 ? 0 : order.IndexOf($"{all[i - 1]}") + 1, $"{all[i]}");
        return order;
    }

    /// The order to save. Only this one moves, also among those that only a newer version has.
    public static List<string> Moved(IEnumerable<string> saved, T its, T beside, bool after)
    {
        var order = Names(saved);
        if (its.Equals(beside)) return [.. saved];
        order.Remove($"{its}");
        order.Insert(order.IndexOf($"{beside}") + (after ? 1 : 0), $"{its}");
        return order;
    }

    /// The one that it goes past. Null at the end.
    public static T? Next(T its, bool up, IReadOnlyList<T> among)
    {
        var at = among.ToList().IndexOf(its);
        var to = up ? at - 1 : at + 1;
        return at < 0 || to < 0 || to >= among.Count ? null : among[to];
    }

    public static bool IsOriginal(IEnumerable<string> saved) => Of(saved).SequenceEqual(all);
}
