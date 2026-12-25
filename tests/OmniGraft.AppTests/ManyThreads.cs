using System.Runtime.CompilerServices;

namespace OmniGraft.AppTests;

internal static class ManyThreads
{
    /// Many test classes run side by side, and some hold a thread of the shared pool on purpose until something has happened. The pool begins with
    /// one thread for each core and adds others only slowly, so on a PC with two cores the rest would wait seconds for one, past limits of the app itself.
    [ModuleInitializer]
    internal static void Start()
    {
        ThreadPool.GetMinThreads(out var threads, out var ports);
        ThreadPool.SetMinThreads(Math.Max(threads, 64), ports);
    }
}
