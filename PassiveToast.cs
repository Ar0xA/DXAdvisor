using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using System.Runtime.InteropServices;

namespace DXAdvisor;

sealed class PassiveToast
{
    Window? window;
    Border? inline;
    IDisposable? timeout;
    public bool IsVisible => window != null || inline != null;

    public void Dismiss()
    {
        timeout?.Dispose();
        timeout = null;
        window?.Close();
        window = null;
        if (inline == null) return;
        inline.IsVisible = false;
        inline.Child = null;
        inline = null;
    }

    public void Show(Window owner,Border fallback,PopupPosition position,int seconds,string message,
        string details,string reason,string observer,Action? finished=null)
    {
        Dismiss();
        var content = new StackPanel
        {
            Margin=new Thickness(10,6), Spacing=1, Children =
            {
                new TextBlock { Text=message, FontSize=15, FontWeight=FontWeight.SemiBold,
                    Foreground=Brush.Parse("#233D4C"), TextTrimming=TextTrimming.CharacterEllipsis },
                new TextBlock { Text=details, Foreground=Brush.Parse("#233D4C"), TextWrapping=TextWrapping.Wrap },
                new TextBlock { Text=reason, Foreground=Brush.Parse("#007462"), FontWeight=FontWeight.SemiBold,
                    TextWrapping=TextWrapping.Wrap, MaxLines=2, TextTrimming=TextTrimming.CharacterEllipsis },
                new TextBlock { Text=observer, Foreground=Brush.Parse("#526672"), TextTrimming=TextTrimming.CharacterEllipsis }
            }
        };
        var toast = new Window
        {
            Title=message,FontSize=13,ShowActivated=false,ShowInTaskbar=false,
            Focusable=false,IsHitTestVisible=false,SystemDecorations=SystemDecorations.None,
            Topmost=true,CanResize=false,WindowStartupLocation=WindowStartupLocation.Manual,
            Content=content
        };
        var (horizontal,vertical) = position switch
        {
            PopupPosition.TopLeft => (HorizontalAlignment.Left,VerticalAlignment.Top),
            PopupPosition.TopRight => (HorizontalAlignment.Right,VerticalAlignment.Top),
            PopupPosition.BottomLeft => (HorizontalAlignment.Left,VerticalAlignment.Bottom),
            PopupPosition.Center => (HorizontalAlignment.Center,VerticalAlignment.Center),
            _ => (HorizontalAlignment.Right,VerticalAlignment.Bottom)
        };
        var screen = owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary;
        // Measure wrapped text at the final width before the first frame.
        content.Measure(new Size(380,double.PositiveInfinity));
        toast.Width = toast.MinWidth = toast.MaxWidth = Math.Clamp(Math.Ceiling(content.DesiredSize.Width),260,380);
        content.Measure(new Size(toast.Width,double.PositiveInfinity));
        toast.Height = Math.Ceiling(content.DesiredSize.Height);
        if (screen != null)
        {
            var area = screen.WorkingArea;
            var scale = screen.Scaling;
            var margin = (int)Math.Round(16*scale);
            var x = horizontal switch
            {
                HorizontalAlignment.Left => area.X + margin,
                HorizontalAlignment.Center => area.X + (int)Math.Round((area.Width-toast.Width*scale)/2),
                _ => area.Right - (int)Math.Round((toast.Width+16)*scale)
            };
            var y = vertical switch
            {
                VerticalAlignment.Top => area.Y + margin,
                VerticalAlignment.Center => area.Y + (int)Math.Round((area.Height-toast.Height*scale)/2),
                _ => area.Bottom - (int)Math.Round((toast.Height+16)*scale)
            };
            toast.Position = new PixelPoint(x,y);
        }
        if (screen != null && Prepare(toast))
        {
            window = toast;
            toast.Show();
        }
        else
        {
            toast.Content = null;
            toast.Close();
            inline = fallback;
            inline.HorizontalAlignment = horizontal;
            inline.VerticalAlignment = vertical;
            inline.Child = content;
            inline.IsVisible = true;
        }
        timeout = DispatcherTimer.RunOnce(() =>
        {
            Dismiss();
            finished?.Invoke();
        },TimeSpan.FromSeconds(seconds));
    }

    // Apply native input rules before mapping. Avalonia hit testing alone cannot
    // pass clicks to a different process or prevent a window manager activating us.
    static bool Prepare(Window toast)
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
            // Let compositors distinguish the toast from a regular application window.
            var type = XInternAtom(display,"_NET_WM_WINDOW_TYPE",0);
            var notification = XInternAtom(display,"_NET_WM_WINDOW_TYPE_NOTIFICATION",0);
            const int atom = 4, replace = 0;
            XChangeProperty(display,window,type,atom,32,replace,ref notification,1);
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
    [DllImport("libX11.so.6")] static extern nint XInternAtom(nint display,string name,int onlyIfExists);
    [DllImport("libX11.so.6")] static extern int XChangeProperty(nint display,nint window,nint property,nint type,int format,int mode,ref nint data,int count);
    [DllImport("libX11.so.6")] static extern int XChangeWindowAttributes(nint display,nint window,nuint mask,ref WindowAttributes attributes);
    [DllImport("libXext.so.6")] static extern int XShapeQueryVersion(nint display,out int major,out int minor);
    [DllImport("libXext.so.6")] static extern void XShapeCombineRectangles(nint display,nint window,int kind,int x,int y,nint rectangles,int count,int operation,int ordering);
    [DllImport("user32.dll")] static extern int GetWindowLongW(nint window,int index);
    [DllImport("user32.dll")] static extern int SetWindowLongW(nint window,int index,int value);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(nint window,uint color,byte alpha,uint flags);
}
