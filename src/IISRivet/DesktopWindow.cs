using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace IISRivet;

internal static class DesktopWindow
{
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out WindowRect rectangle);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    internal static void AlignWithOwner(Window window, Window owner)
    {
        const uint noZOrderOrActivation = 0x0004 | 0x0010;
        var target = new WindowInteropHelper(window).Handle;
        var source = new WindowInteropHelper(owner).Handle;
        if (target != 0 && source != 0 && GetWindowRect(source, out var area))
            SetWindowPos(target, 0, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, noZOrderOrActivation);
    }

    internal static void OpenBrowser(Uri url)
    {
        if (url.Scheme is not ("http" or "https")) throw new ArgumentException(nameof(url));
        var type = Type.GetTypeFromProgID("Shell.Application", throwOnError: true)!;
        dynamic shell = Activator.CreateInstance(type)!;
        object location = 0;
        object root = Type.Missing;
        int handle;
        const int desktopWindow = 8, needDispatch = 1;
        dynamic? desktop = shell.Windows().FindWindowSW(ref location, ref root, desktopWindow, out handle, needDispatch);
        if (desktop is null) throw new InvalidOperationException(Lang.T("O ambiente de trabalho do Windows não está disponível."));
        desktop.Document.Application.ShellExecute(url.AbsoluteUri, "", "", "open", 1);
    }
}
