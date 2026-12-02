using System.Runtime.InteropServices;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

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

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int DeleteObject(nint handle);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowRgn(nint window, nint region);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int SetWindowRgn(nint window, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    internal static bool AlignWithOwner(Window window, Window owner)
    {
        const uint noZOrderOrActivation = 0x0004 | 0x0010;
        var target = new WindowInteropHelper(window).Handle;
        var source = new WindowInteropHelper(owner).Handle;
        if (target == 0 || source == 0 || !GetWindowRect(source, out var area)) return false;
        SetWindowPos(target, 0, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, noZOrderOrActivation);

        var region = CreateRectRgn(0, 0, 0, 0);
        if (region == 0) return false;
        if (GetWindowRgn(source, region) != 0 && SetWindowRgn(target, region, true) != 0)
            return true; // Windows owns the region after SetWindowRgn succeeds.
        DeleteObject(region);
        SetWindowRgn(target, 0, true);
        return false;
    }

    internal static void ClipSurface(FrameworkElement surface, Window window)
    {
        while (window is FormWindow overlay && overlay.Owner is { } owner)
            window = owner;
        var radius = window.WindowState == WindowState.Maximized ? 0 : 8;
        if (surface is Border border) border.CornerRadius = new CornerRadius(radius);
        if (radius == 0 || surface.ActualWidth <= 0 || surface.ActualHeight <= 0)
        {
            surface.Clip = null;
            return;
        }
        surface.Clip = new RectangleGeometry(new Rect(0, 0, surface.ActualWidth, surface.ActualHeight), radius, radius);
    }

    internal static void OpenBrowser(Uri url)
    {
        if (url.Scheme is not ("http" or "https")) throw new ArgumentException(nameof(url));
        ShellOpen(url.AbsoluteUri);
    }

    internal static string PhysicalDirectory(string path)
    {
        var directory = Environment.ExpandEnvironmentVariables(path);
        if (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory))
            throw new DirectoryNotFoundException(Lang.T("A pasta física não está disponível."));
        return Path.GetFullPath(directory);
    }

    internal static void OpenDirectory(string directory) => ShellOpen(directory);

    private static void ShellOpen(string destination)
    {
        var type = Type.GetTypeFromProgID("Shell.Application", throwOnError: true)!;
        dynamic shell = Activator.CreateInstance(type)!;
        object location = 0;
        object root = Type.Missing;
        int handle;
        const int desktopWindow = 8, needDispatch = 1;
        dynamic? desktop = shell.Windows().FindWindowSW(ref location, ref root, desktopWindow, out handle, needDispatch);
        if (desktop is null) throw new InvalidOperationException(Lang.T("O ambiente de trabalho do Windows não está disponível."));
        desktop.Document.Application.ShellExecute(destination, "", "", "open", 1);
    }
}
