using System.Reflection;
using System.Reflection.Emit;
using OmniGraft.Core;

namespace OmniGraft.AppTests;

/// <summary>Looks through the compiled code for numbers that are written with marks, or could be, without saying in which form. Text alone wouldn't tell a number with decimals from another one.</summary>
internal static class NumberCalls
{
    private static readonly Dictionary<int, OpCode> codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => c.Value & 0xffff);
    private static readonly Type[] broken = [typeof(double), typeof(float), typeof(decimal)], whole = [typeof(int), typeof(long), typeof(uint), typeof(ulong), typeof(short), typeof(ushort)];

    /// Type and method of each, without the names that the compiler makes for lambdas and async methods.
    public static List<string> Of(Assembly assembly, Type knows) => [.. assembly.GetTypes().Where(t => t != knows && t.DeclaringType != knows).SelectMany(Of).Distinct()];

    public static IEnumerable<string> Of(Type type)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            if (method.GetMethodBody()?.GetILAsByteArray() is { } il && Writes(method, il)) yield return $"{NameOf(type)}.{Own(method.Name)}";
    }

    internal static OpCode CodeAt(byte[] il, int at) => codes[il[at] == 0xfe ? 0xfe00 | il[at + 1] : il[at]];

    internal static string NameOf(Type type)
    {
        // An async method is a type of its own, named after the method.
        var made = "";
        while (type.Name[0] == '<' && type.DeclaringType is { } outer) { if (made.Length == 0 && Own(type.Name) is { Length: > 0 } own) made = "." + own; type = outer; }
        return type.Name + made;
    }
    internal static string Own(string name) => name[0] == '<' && name.IndexOf('>') is > 0 and var end ? name[1..end] : name;

    private static bool Writes(MethodBase method, byte[] il)
    {
        var (word, isFixed) = ("", false);
        for (var at = 0; at < il.Length;)
        {
            var code = CodeAt(il, at);
            at += code.Size;
            if (code.OperandType == OperandType.InlineString) word += method.Module.ResolveString(BitConverter.ToInt32(il, at));
            else if (code.OperandType == OperandType.InlineMethod && Called(method, BitConverter.ToInt32(il, at)) is { } called)
            {
                // {n:count} only marks a number of things for Phrase, and writes it as it is. The app has Numbers.Count for it.
                if (IsNumber(called, word, isFixed) && !(word == "count" && method.Module == typeof(Phrase).Module)) return true;
                // A pattern can be one of several, and only the provider is called after it.
                if (!typeof(IFormatProvider).IsAssignableFrom((called as MethodInfo)?.ReturnType)) word = "";
                // The provider is the last thing before the call.
                isFixed = called is { Name: "get_InvariantCulture" or "get_InvariantInfo" } || called.DeclaringType?.Name == "Numbers";
            }
            at += SizeOf(code, il, at);
        }
        return false;
    }

    /// Of what stands behind a code.
    internal static int SizeOf(OpCode code, byte[] il, int at) => code.OperandType switch
    {
        OperandType.InlineNone => 0, OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1, OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8, OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, at), _ => 4,
    };

    internal static MethodBase? Called(MethodBase method, int token)
    {
        try { return method.Module.ResolveMethod(token, method.DeclaringType is { IsGenericType: true } t ? t.GetGenericArguments() : null, method.IsGenericMethod ? method.GetGenericArguments() : null); }
        catch (Exception e) when (e is ArgumentException or BadImageFormatException) { return null; }
    }

    private static bool IsNumber(MethodBase called, string word, bool isFixed)
    {
        var takes = called.GetParameters().Select(p => p.ParameterType).ToList();
        var isHole = called is { Name: "AppendFormatted", IsGenericMethod: true };
        var type = isHole ? called.GetGenericArguments()[0] : called.Name == "ToString" ? called.DeclaringType! : typeof(object);
        type = Nullable.GetUnderlyingType(type) ?? type;
        var (hasForm, hasProvider) = (takes.Contains(typeof(string)), takes.Contains(typeof(IFormatProvider)));
        if (hasProvider ? isFixed : false) return false;
        // Without marks it is the same everywhere: a percentage, or a number of hours.
        var hasMarks = !hasForm || word.IndexOfAny(['.', ',', 'N', 'C', 'F', 'P', 'n', 'c', 'f', 'p']) >= 0;
        return hasMarks && (broken.Contains(type) || hasForm && whole.Contains(type));
    }
}
