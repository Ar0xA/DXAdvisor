using Avalonia.Controls;
using System.Runtime.InteropServices;

namespace DXAdvisor;

static class PassiveToast
{
    // Apply native input rules before mapping. Avalonia hit testing alone cannot
    // pass clicks to a different process or prevent a window manager activating us.
    public static bool Prepare(Window toast)
    {
        var handle = toast.TryGetPlatformHandle();
        if (handle == null || handle.Handle == 0) return false;
        try
        {
            if (OperatingSystem.IsWindows() && handle.HandleDescriptor == "HWND")
            {
                const int extendedStyle = -20, noActivate = 0x08000000, transparent = 0x20, layered = 0x80000;
                var style = GetWindowLongW(handle.Handle,extendedStyle);
                var flags = noActivate | transparent | layered;
                SetWindowLongW(handle.Handle,extendedStyle,style | flags);
                return (GetWindowLongW(handle.Handle,extendedStyle) & flags) == flags &&
                    SetLayeredWindowAttributes(handle.Handle,0,255,2);
            }
            if (OperatingSystem.IsLinux() && handle.HandleDescriptor == "XID")
                return PrepareX11(handle.Handle);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
        return false;
    }

    static bool PrepareX11(nint window)
    {
        var display = XOpenDisplay(0);
        if (display == 0) return false;
        try
        {
            if (XShapeQueryVersion(display,out var major,out var minor) == 0 || (major == 1 && minor < 1)) return false;
            // Like a tooltip, bypass focus-on-map policies and give the window an empty input region.
            const nuint overrideRedirect = 1 << 9;
            var attributes = new WindowAttributes { OverrideRedirect=1 };
            XChangeWindowAttributes(display,window,overrideRedirect,ref attributes);
            const int shapeInput = 2, shapeSet = 0;
            XShapeCombineRectangles(display,window,shapeInput,0,0,0,0,shapeSet,0);
            return true;
        }
        finally { XCloseDisplay(display); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowAttributes
    {
        public nuint BackgroundPixmap, BackgroundPixel, BorderPixmap, BorderPixel;
        public int BitGravity, WinGravity, BackingStore;
        public nuint BackingPlanes, BackingPixel;
        public int SaveUnder;
        public nint EventMask, DoNotPropagateMask;
        public int OverrideRedirect;
        public nuint Colormap, Cursor;
    }

    [DllImport("libX11.so.6")] static extern nint XOpenDisplay(nint name);
    [DllImport("libX11.so.6")] static extern int XCloseDisplay(nint display);
    [DllImport("libX11.so.6")] static extern int XChangeWindowAttributes(nint display,nint window,nuint mask,ref WindowAttributes attributes);
    [DllImport("libXext.so.6")] static extern int XShapeQueryVersion(nint display,out int major,out int minor);
    [DllImport("libXext.so.6")] static extern void XShapeCombineRectangles(nint display,nint window,int kind,int x,int y,nint rectangles,int count,int operation,int ordering);
    [DllImport("user32.dll")] static extern int GetWindowLongW(nint window,int index);
    [DllImport("user32.dll")] static extern int SetWindowLongW(nint window,int index,int value);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(nint window,uint color,byte alpha,uint flags);
}
