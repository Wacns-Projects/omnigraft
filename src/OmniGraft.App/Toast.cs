using System.Runtime.InteropServices;
using System.Security;

namespace OmniGraft.App;

/// <summary>A notification of Windows with buttons, which the one of the icon by the clock can't have. Asked for directly, as the part of .NET for it would add 25 MB to every download.
/// Windows shows it only for a program it knows from the Start menu, so whoever uses this needs another way when it returns null.</summary>
internal sealed class Toast : IPopped
{
    private readonly string tag;
    private readonly IToastNotifier notifier;
    private readonly IToastNotification its;
    // Windows holds no more than a reference to it.
    private readonly Pressed pressed;
    private uint number;

    private Toast(IToastNotifier notifier, IToastNotification its, Pressed pressed, string tag) => (this.notifier, this.its, this.pressed, this.tag) = (notifier, its, pressed, tag);

    /// Pressed gets the argument of the button, or "" for the notification itself, on a thread of Windows.
    /// One with the same tag takes the place of the one before. Null when Windows can't show it for this program.
    public static Toast? Show(string program, string xml, Action<string> pressed, IReadOnlyDictionary<string, string>? values = null, string tag = "update")
    {
        try
        {
            if (!IsKnown(program)) { Problem = "Windows doesn't know " + program; return null; }
            var notifier = Factory<IToastNotificationManagerStatics>("Windows.UI.Notifications.ToastNotificationManager").CreateToastNotifierWithId(new Text(program));
            if (IsOff(notifier)) { Problem = "Turned off"; return null; }
            var page = New("Windows.Data.Xml.Dom.XmlDocument");
            ((IXmlDocumentIO)page).LoadXml(new Text(xml));
            var its = Factory<IToastNotificationFactory>("Windows.UI.Notifications.ToastNotification").CreateToastNotification((IXmlDocument)page);
            ((IToastNotification2)its).PutTag(new Text(tag));
            var toast = new Toast(notifier, its, new(pressed), tag);
            if (values is not null) ((IToastNotification4)its).PutData(toast.Data(values));
            its.AddActivated(toast.pressed);
            notifier.Show(its);
            return toast;
        }
        catch (Exception e) when (IsWindows(e)) { Problem = e.ToString(); return null; }
    }

    /// Why the last one couldn't be shown.
    internal static string Problem { get; private set; } = "";

    /// Whether it is among the programs of the Start menu. Otherwise Windows would take the notification and show nothing.
    private static bool IsKnown(string program)
    {
        var id = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"); // IShellItem
        if (SHCreateItemFromParsingName(@"shell:AppsFolder\" + program, 0, ref id, out var item) < 0) return false;
        Marshal.Release(item);
        return true;
    }

    /// By the person, or by their company. Windows has no answer before the first notification of a program.
    private static bool IsOff(IToastNotifier notifier)
    {
        try { return notifier.Setting() != 0; }
        catch (COMException e) when (e.HResult == unchecked((int)0x80070490)) { return false; }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string name, nint context, ref Guid id, out nint item);

    /// False once it isn't on screen any more.
    public bool Update(IReadOnlyDictionary<string, string> values)
    {
        try { return ((IToastNotifier2)notifier).UpdateWithTag(Data(values), new Text(tag)) == 0; }
        catch (Exception e) when (IsWindows(e)) { return false; }
    }

    /// Takes it away. Afterwards its buttons would do nothing.
    public void Dispose()
    {
        try { notifier.Hide(its); }
        catch (Exception e) when (IsWindows(e)) { }
        GC.KeepAlive(pressed);
    }

    /// Takes away what an OmniGraft left there that was ended from outside, as nobody hears its buttons any more. False when Windows can't.
    public static bool Clear(string program)
    {
        try { ((IToastNotificationManagerStatics2)Factory<IToastNotificationManagerStatics>("Windows.UI.Notifications.ToastNotificationManager")).History().ClearWithId(new Text(program)); return true; }
        catch (Exception e) when (IsWindows(e)) { return false; }
    }

    public static string Escape(string text) => SecurityElement.Escape(text);

    private INotificationData Data(IReadOnlyDictionary<string, string> values)
    {
        var data = (INotificationData)New("Windows.UI.Notifications.NotificationData");
        foreach (var (name, value) in values) data.Values().Insert(new Text(name), new Text(value));
        data.PutSequenceNumber(++number);
        return data;
    }

    private static bool IsWindows(Exception e) => e is COMException or InvalidCastException or DllNotFoundException or EntryPointNotFoundException or ArgumentException or UnauthorizedAccessException or NotImplementedException;

    private static T Factory<T>(string name) where T : class
    {
        var id = typeof(T).GUID;
        RoGetActivationFactory(new Text(name), ref id, out var made);
        return (T)made;
    }
    private static object New(string name) { RoActivateInstance(new Text(name), out var made); return made; }

    [DllImport("combase.dll", PreserveSig = false)] private static extern void RoGetActivationFactory(Text name, ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object made);
    [DllImport("combase.dll", PreserveSig = false)] private static extern void RoActivateInstance(Text name, [MarshalAs(UnmanagedType.IUnknown)] out object made);
    [DllImport("combase.dll", CharSet = CharSet.Unicode, PreserveSig = false)] private static extern void WindowsCreateString(string text, int length, out nint made);
    [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint text);
    [DllImport("combase.dll")] private static extern nint WindowsGetStringRawBuffer(nint text, out int length);

    /// A string as these parts of Windows take it.
    private sealed class Text : SafeHandle
    {
        public Text(string text) : base(0, true) { WindowsCreateString(text, text.Length, out var made); SetHandle(made); }
        // The empty one has no handle.
        public override bool IsInvalid => handle == 0;
        protected override bool ReleaseHandle() => WindowsDeleteString(handle) == 0;
    }

    private sealed class Pressed(Action<string> does) : IActivated
    {
        public int Invoke(nint sender, nint what)
        {
            // An error must not get to Windows, which would end the program.
            try
            {
                ((IToastActivatedEventArgs)Marshal.GetObjectForIUnknown(what)).Arguments(out var text);
                var its = Marshal.PtrToStringUni(WindowsGetStringRawBuffer(text, out var length), length);
                WindowsDeleteString(text);
                does(its);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { }
            return 0;
        }
    }

    /// Only for tests: calls the answer as Windows does.
    internal static int Answer(Action<string> does, string argument)
    {
        var (its, what) = (Marshal.GetComInterfaceForObject<Pressed, IActivated>(new(does)), Marshal.GetIUnknownForObject(new Argument(argument)));
        try { return Marshal.GetDelegateForFunctionPointer<Invoked>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(its), 3 * nint.Size))(its, 0, what); }
        finally { Marshal.Release(its); Marshal.Release(what); }
    }
    private delegate int Invoked(nint its, nint sender, nint what);
    private sealed class Argument(string text) : IToastActivatedEventArgs
    {
        public void I1() { }
        public void I2() { }
        public void I3() { }
        public void Arguments(out nint made) => WindowsCreateString(text, text.Length, out made);
    }

    // As in windows.ui.notifications.h and windows.data.xml.dom.h. Each has three functions of IInspectable first, and those that aren't used stand for their place only.
    [ComImport, Guid("50ac103f-d235-4598-bbef-98fe4d1a3ad4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotificationManagerStatics { void I1(); void I2(); void I3(); void CreateToastNotifier(); IToastNotifier CreateToastNotifierWithId(Text program); }
    [ComImport, Guid("7ab93c52-0e48-4750-ba9d-1a4113981847"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotificationManagerStatics2 { void I1(); void I2(); void I3(); IToastNotificationHistory History(); }
    [ComImport, Guid("5caddc63-01d3-4c97-986f-0533483fee14"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotificationHistory { void I1(); void I2(); void I3(); void RemoveGroup(); void RemoveGroupWithId(); void RemoveGroupedTagWithId(); void RemoveGroupedTag(); void Remove(); void Clear(); void ClearWithId(Text program); }
    [ComImport, Guid("75927b93-03f3-41ec-91d3-6e5bac1b38e7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotifier { void I1(); void I2(); void I3(); void Show(IToastNotification its); void Hide(IToastNotification its); int Setting(); }
    [ComImport, Guid("354389c6-7c01-4bd5-9c20-604340cd2b74"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotifier2 { void I1(); void I2(); void I3(); void UpdateWithTagAndGroup(); int UpdateWithTag(INotificationData data, Text tag); }
    [ComImport, Guid("04124b20-82c6-4229-b109-fd9ed4662b53"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotificationFactory { void I1(); void I2(); void I3(); IToastNotification CreateToastNotification([MarshalAs(UnmanagedType.Interface)] IXmlDocument page); }
    [ComImport, Guid("997e2675-059e-4e60-8b06-1760917c8b80"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotification { void I1(); void I2(); void I3(); void GetContent(); void PutExpirationTime(); void GetExpirationTime(); void AddDismissed(); void RemoveDismissed(); long AddActivated(IActivated pressed); }
    [ComImport, Guid("9dfb9fd1-143a-490e-90bf-b9fba7132de7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotification2 { void I1(); void I2(); void I3(); void PutTag(Text tag); }
    [ComImport, Guid("15154935-28ea-4727-88e9-c58680e2d118"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotification4 { void I1(); void I2(); void I3(); void GetData(); void PutData(INotificationData data); }
    [ComImport, Guid("9ffd2312-9d6a-4aaf-b6ac-ff17f0c1f280"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INotificationData { void I1(); void I2(); void I3(); IMap Values(); void GetSequenceNumber(); void PutSequenceNumber(uint number); }
    [ComImport, Guid("e3bf92f3-c197-436f-8265-0625824f8dac"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastActivatedEventArgs { void I1(); void I2(); void I3(); void Arguments(out nint text); }
    [ComImport, Guid("6cd0e74e-ee65-4489-9ebf-ca43e87ba637"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IXmlDocumentIO { void I1(); void I2(); void I3(); void LoadXml(Text xml); }
    [ComImport, Guid("f7f3a506-1e87-42d6-bcfb-b8c809fa5494"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface IXmlDocument;
    /// Of a text to a text.
    [ComImport, Guid("f6d1f700-49c2-52ae-8154-826f9908773c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMap { void I1(); void I2(); void I3(); void Lookup(); void Size(); void HasKey(); void GetView(); [return: MarshalAs(UnmanagedType.U1)] bool Insert(Text key, Text value); }
    /// ITypedEventHandler of a ToastNotification and an IInspectable, which has nothing before its function.
    [ComImport, Guid("ab54de2d-97d9-5528-b6ad-105afe156530"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivated { [PreserveSig] int Invoke(nint sender, nint what); }
}
