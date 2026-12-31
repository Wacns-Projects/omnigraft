using System.Runtime.InteropServices;

namespace OmniGraft.App;

/// <summary>Asks Windows who sits at the PC: with a fingerprint, the face or the PIN.</summary>
internal interface IHello
{
    Task<bool> IsThereAsync();
    /// Whether it was the person. Also false when they closed the question.
    Task<bool> AskAsync(nint window, string why);
}

/// <summary>https://learn.microsoft.com/windows/win32/api/userconsentverifierinterop. Called by its tables, as the app is built without the Windows SDK.</summary>
internal sealed class WindowsHello : IHello
{
    private const string Verifier = "Windows.Security.Credentials.UI.UserConsentVerifier";
    // Those of IAsyncOperation for the answer, as Windows makes them out of its name.
    private static readonly Guid Answer = new("fd596ffd-2318-558f-9dbe-d21df43764a5");

    [ComImport, Guid("AF4F3F91-564C-4DDC-B8B5-973447627C65"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStatics
    {
        void Iids(); void ClassName(); void Trust();
        void CheckAvailability(out nint operation);
    }

    [ComImport, Guid("39E050C3-4E74-441A-8DC0-B81104DF949C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IForWindow
    {
        void Iids(); void ClassName(); void Trust();
        void Request(nint window, nint message, in Guid kind, out nint operation);
    }

    [ComImport, Guid("00000036-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAsyncInfo
    {
        void Iids(); void ClassName(); void Trust();
        void Id(out uint id);
        void Status(out int status);
    }

    [DllImport("combase.dll", PreserveSig = false)] private static extern void RoGetActivationFactory(nint name, in Guid kind, [MarshalAs(UnmanagedType.IUnknown)] out object factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode, PreserveSig = false)] private static extern void WindowsCreateString(string text, int length, out nint made);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint text);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetResults(nint its, out int result);

    private static T With<T>(string text, Func<nint, T> action)
    {
        WindowsCreateString(text, text.Length, out var made);
        try { return action(made); }
        finally { _ = WindowsDeleteString(made); }
    }

    private static T Factory<T>() where T : class => With(Verifier, name => { RoGetActivationFactory(name, typeof(T).GUID, out var its); return (T)its; });

    public async Task<bool> IsThereAsync()
    {
        try
        {
            Factory<IStatics>().CheckAvailability(out var operation);
            return await ResultAsync(operation) == 0;
        }
        catch (Exception e) when (IsOfWindows(e)) { return false; }
    }

    public async Task<bool> AskAsync(nint window, string why)
    {
        try
        {
            var operation = With(why, text => { Factory<IForWindow>().Request(window, text, Answer, out var made); return made; });
            return await ResultAsync(operation) == 0;
        }
        catch (Exception e) when (IsOfWindows(e)) { return false; }
    }

    // An older Windows, or one without the part.
    private static bool IsOfWindows(Exception e) => e is COMException or InvalidCastException or DllNotFoundException or EntryPointNotFoundException or TypeLoadException or UnauthorizedAccessException or NotImplementedException;

    /// Null when it was cancelled or failed.
    private static async Task<int?> ResultAsync(nint operation)
    {
        try
        {
            var info = (IAsyncInfo)Marshal.GetObjectForIUnknown(operation);
            for (int status; ; await Task.Delay(50))
            {
                info.Status(out status);
                if (status == 0) continue;
                if (status != 1) return null;
                // Behind the three of IUnknown, the three of IInspectable and those of its event.
                var call = Marshal.GetDelegateForFunctionPointer<GetResults>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(operation), 8 * nint.Size));
                return call(operation, out var result) >= 0 ? result : null;
            }
        }
        finally { Marshal.Release(operation); }
    }
}
