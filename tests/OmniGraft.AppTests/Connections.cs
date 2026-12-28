using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;

namespace OmniGraft.AppTests;

/// <summary>Finds in the compiled code whatever could make a connection to the internet: what connects by itself, and programs that are started. Shared by both test projects, as neither sees all of OmniGraft.</summary>
internal static class Connections
{
    private static readonly string[] libraries = ["winhttp", "wininet", "urlmon", "ws2_32", "webio"];

    /// Every method and what it calls, without the names that the compiler makes.
    private static IEnumerable<(string From, MethodBase To)> Calls(Assembly assembly)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var type in assembly.GetTypes())
            foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                if (method.GetMethodBody()?.GetILAsByteArray() is not { } il) continue;
                var name = $"{NumberCalls.NameOf(type)}.{NumberCalls.Own(method.Name)}".Replace(".MoveNext", "").Replace("..", ".");
                for (var at = 0; at < il.Length;)
                {
                    var code = NumberCalls.CodeAt(il, at);
                    at += code.Size;
                    if (code.OperandType is OperandType.InlineMethod or OperandType.InlineTok && NumberCalls.Called(method, BitConverter.ToInt32(il, at)) is { DeclaringType: not null } to) yield return (name, to);
                    at += NumberCalls.SizeOf(code, il, at);
                }
            }
    }

    private static List<string> From(Assembly assembly, Func<MethodBase, bool> which) => [.. Calls(assembly).Where(c => which(c.To)).Select(c => c.From).Distinct().Order(StringComparer.Ordinal)];

    /// What the one place may use, and nobody else.
    public static List<string> OfItself(Assembly assembly) => [.. From(assembly, to => Connects(to)), .. assembly.GetTypes().SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
        .Where(m => m.GetCustomAttribute<DllImportAttribute>() is { } its && libraries.Any(l => its.Value.StartsWith(l, StringComparison.OrdinalIgnoreCase))).Select(m => $"{m.DeclaringType!.Name}.{m.Name}")];

    private static bool Connects(MethodBase to)
    {
        var (type, isMade) = (to.DeclaringType!, to.IsConstructor);
        return type.Name is "SocketsHttpHandler" or "HttpClientHandler" or "WebClient" && isMade
            || type.Namespace is "System.Net.Sockets" && type.Name != "SocketException" || type.Namespace is "System.Net.WebSockets" or "System.Net.Mail" or "System.Net.Quic"
            || type.FullName is "System.Net.Dns" or "System.Net.WebRequest" or "System.Net.HttpWebRequest" or "System.Net.NetworkInformation.Ping"
            // Without a way of its own it takes one that nobody can stop.
            || type.Name == "HttpClient" && isMade && to.GetParameters().Length == 0
            || type.Namespace == "Velopack.Sources" && isMade && type.Name is "GithubSource" or "GiteaSource" or "GitlabSource" or "SimpleWebSource" or "VelopackFlowSource" && to.GetParameters().All(p => p.ParameterType.Name != "IFileDownloader")
            || type.Name == "UpdateManager" && isMade && to.GetParameters()[0].ParameterType == typeof(string);
    }

    /// Those that make a client, and those of them that take the way that can be stopped.
    public static (List<string> All, List<string> Stoppable) Clients(Assembly assembly) =>
        (From(assembly, to => to is { DeclaringType.Name: "HttpClient" or "HttpMessageInvoker", IsConstructor: true }), From(assembly, to => to is { DeclaringType.Name: "Internet", Name: "Handler" }));

    /// Windows itself opens a file or Explorer for those of its shell.
    public static List<string> Starts(Assembly assembly) => From(assembly, to => to is { DeclaringType.FullName: "System.Diagnostics.Process", Name: "Start" }
        || to.GetCustomAttribute<DllImportAttribute>() is { } its && its.Value.StartsWith("shell32", StringComparison.OrdinalIgnoreCase)
            && opening.Any(o => (its.EntryPoint ?? to.Name).StartsWith(o, StringComparison.Ordinal)));
    private static readonly string[] opening = ["SHOpenFolderAndSelectItems", "ShellExecute", "SHOpenWithDialog"];

    public static List<string> Uses(Assembly assembly, string method) => From(assembly, to => to.Name == method);
}
