internal static partial class Output
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern nint GetStdHandle(int which);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern int GetFileType(nint handle);
    public static bool IsFile => Console.IsOutputRedirected && GetFileType(GetStdHandle(-11)) == 1;
}
