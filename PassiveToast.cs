using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using System.Runtime.InteropServices;

namespace DXAdvisor;

sealed class PassiveToast
{
    Window? window;
    Grid? inline;
    Window? closeWindow;
    const int CloseSize=26, Inset=4;
    Action? complete;
    IDisposable? timeout;
    readonly SystemNotifications system = new();
    Task<bool>? pending;
    public bool IsVisible => pending != null || timeout != null;

    public async Task<bool> ShowNotification(Window owner,Grid fallback,PopupRules rules,string message,
        string details,string reason,string observer,Action? finished=null,bool preview=false,
        Action? presented=null,Func<bool>? allowFallback=null)
    {
        if (rules.UseSystemNotifications)
        {
            ClearPresentation();
            var request = pending = system.TrySend(owner,message,$"{details}\n{reason} · {observer}");
            var sent = await request;
            if (pending != request) return false;
            pending = null;
            if (sent)
            {
                presented?.Invoke();
                // Space queued alerts even though the desktop controls their lifetime.
                if (!preview && finished != null)
                    timeout = DispatcherTimer.RunOnce(() => { timeout = null; finished(); },TimeSpan.FromSeconds(10));
                return true;
            }
            if (allowFallback != null && !allowFallback()) return false;
        }
        Show(owner,fallback,rules.Position,rules.DurationSeconds,message,details,reason,observer,finished);
        presented?.Invoke();
        return false;
    }

    public void Dismiss()
    {
        ClearPresentation();
        system.RemoveIcon();
    }

    void ClearPresentation()
    {
        pending = null;
        complete = null;
        timeout?.Dispose();
        timeout = null;
        closeWindow?.Close();
        closeWindow = null;
        window?.Close();
        window = null;
        if (inline == null) return;
        inline.IsVisible = false;
        inline.Children.Clear();
        inline = null;
    }

    public void Show(Window owner,Grid fallback,PopupPosition position,int seconds,string message,
        string details,string reason,string observer,Action? finished=null)
    {
        // Reuse the native surface when advancing the queue without a hide/show cycle.
        timeout?.Dispose();
        if (window == null) Dismiss();
        var toast = window ?? new Window
        {
            FontSize=13,ShowActivated=false,ShowInTaskbar=false,
            Focusable=false,SystemDecorations=SystemDecorations.None,
            Topmost=true,CanResize=false,WindowStartupLocation=WindowStartupLocation.Manual,
            SizeToContent=SizeToContent.Height
        };
        toast.Title = message;
        var content = toast.Content as Grid ?? new Grid();
        var text = content.Children.Count>0 ? (StackPanel)content.Children[0] : new StackPanel
        {
            Margin=new Thickness(10,6,Inset+CloseSize+4,6), Spacing=1, IsHitTestVisible=false, Children =
            {
                new TextBlock { FontSize=15, FontWeight=FontWeight.SemiBold,
                    Foreground=Brush.Parse("#233D4C"), TextTrimming=TextTrimming.CharacterEllipsis },
                new TextBlock { Foreground=Brush.Parse("#233D4C"), TextWrapping=TextWrapping.Wrap },
                new TextBlock { Foreground=Brush.Parse("#007462"), FontWeight=FontWeight.SemiBold,
                    TextWrapping=TextWrapping.Wrap, MaxLines=2, TextTrimming=TextTrimming.CharacterEllipsis },
                new TextBlock { Foreground=Brush.Parse("#526672"), TextTrimming=TextTrimming.CharacterEllipsis }
            }
        };
        ((TextBlock)text.Children[0]).Text = message;
        ((TextBlock)text.Children[1]).Text = details;
        ((TextBlock)text.Children[2]).Text = reason;
        ((TextBlock)text.Children[3]).Text = observer;
        if (window == null)
        {
            content.Children.Add(text);
            toast.Content = content;
        }
        var (horizontal,vertical) = position switch
        {
            PopupPosition.TopLeft => (HorizontalAlignment.Left,VerticalAlignment.Top),
            PopupPosition.TopRight => (HorizontalAlignment.Right,VerticalAlignment.Top),
            PopupPosition.BottomLeft => (HorizontalAlignment.Left,VerticalAlignment.Bottom),
            PopupPosition.Center => (HorizontalAlignment.Center,VerticalAlignment.Center),
            _ => (HorizontalAlignment.Right,VerticalAlignment.Bottom)
        };
        var screen = owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary;
        // Only constrain width. Final font metrics and DPI can change the number of wrapped lines.
        content.Measure(new Size(380,double.PositiveInfinity));
        toast.Width = toast.MinWidth = toast.MaxWidth = Math.Clamp(Math.Ceiling(content.DesiredSize.Width)+1,260,380);
        if (screen != null && Prepare(toast,screen.Scaling))
        {
            if (closeWindow==null && content.Children.Count==1) content.Children.Add(CloseButton());
            var area = screen.WorkingArea;
            var scale = screen.Scaling;
            var margin = (int)Math.Round(16*scale);
            var x = horizontal switch
            {
                HorizontalAlignment.Left => area.X + margin,
                HorizontalAlignment.Center => area.X + (int)Math.Round((area.Width-toast.Width*scale)/2),
                _ => area.Right - (int)Math.Round((toast.Width+16)*scale)
            };
            // Anchor from the content during initial layout, before the native window is mapped.
            void PositionToast(object? sender,EventArgs args)
            {
                var height = (int)Math.Round(content.DesiredSize.Height*scale);
                var y = vertical switch
                {
                    VerticalAlignment.Top => area.Y + margin,
                    VerticalAlignment.Center => area.Y + (area.Height-height)/2,
                    _ => area.Bottom - height - margin
                };
                var point = new PixelPoint(x,y);
                if (toast.Position != point) toast.Position = point;
            }
            content.Measure(new Size(toast.Width,double.PositiveInfinity));
            PositionToast(null,EventArgs.Empty);
            content.LayoutUpdated += PositionToast;
            window = toast;
            try
            {
                if (toast.IsVisible) toast.UpdateLayout();
                else toast.Show();
            }
            finally { content.LayoutUpdated -= PositionToast; }
            if (closeWindow!=null)
            {
                closeWindow.Position=new PixelPoint(toast.Position.X+(int)Math.Round((toast.Width-CloseSize-Inset)*scale),
                    toast.Position.Y+(int)Math.Round(Inset*scale));
                if (!closeWindow.IsVisible) closeWindow.Show(toast);
            }
        }
        else
        {
            closeWindow?.Close();
            closeWindow=null;
            toast.Content = null;
            content.Children.Clear();
            toast.Close();
            window = null;
            inline = fallback;
            inline.HorizontalAlignment = horizontal;
            inline.VerticalAlignment = vertical;
            // The grid has no background. Only the button participates in hit testing.
            inline.Children.Add(new Border
            {
                IsHitTestVisible=false, Background=Brushes.White, BorderBrush=Brush.Parse("#006158"),
                BorderThickness=new Thickness(2), CornerRadius=new CornerRadius(8), Child=text
            });
            inline.Children.Add(CloseButton());
            inline.IsVisible = true;
        }
        void Finish()
        {
            if (complete!=Finish) return;
            complete=null;
            timeout?.Dispose();
            timeout = null;
            // A synchronous successor installs its own timer or pending request.
            try { finished?.Invoke(); }
            finally
            {
                if (!IsVisible)
                {
                    closeWindow?.Hide();
                    if (window != null) window.Hide();
                    else Dismiss();
                }
            }
        }
        complete=Finish;
        timeout=DispatcherTimer.RunOnce(Finish,TimeSpan.FromSeconds(seconds));
    }

    Button CloseButton(bool separate=false)
    {
        var button=new Button
        {
            Content="×", FontSize=19, Focusable=false, Cursor=new Cursor(StandardCursorType.Hand),
            HorizontalAlignment=HorizontalAlignment.Right, VerticalAlignment=VerticalAlignment.Top,
            HorizontalContentAlignment=HorizontalAlignment.Center, VerticalContentAlignment=VerticalAlignment.Center,
            Margin=new Thickness(separate ? 0 : Inset), Padding=new Thickness(0), BorderThickness=new Thickness(0),
            MinWidth=0, MinHeight=0, Width=CloseSize, Height=CloseSize, CornerRadius=new CornerRadius(5),
            Background=Brushes.Transparent, Foreground=Brush.Parse("#526672")
        };
        AutomationProperties.SetName(button,"Dismiss notification");
        button.Click += (_,_)=>complete?.Invoke();
        return button;
    }

    // Apply native input rules before mapping. Avalonia hit testing alone cannot
    // pass clicks to a different process or prevent a window manager activating us.
    bool Prepare(Window toast,double scale)
    {
        var handle = toast.TryGetPlatformHandle();
        if (handle == null || handle.Handle == 0) return false;
        try
        {
            if (OperatingSystem.IsWindows() && handle.HandleDescriptor == "HWND")
            {
                const int extendedStyle = -20, noActivate = 0x08000000, transparent = 0x20, layered = 0x80000;
                if (window!=null) return true;
                // WS_EX_TRANSPARENT applies to the whole layered window. Place only
                // the button on a non-activating owned surface, leaving the body passive.
                closeWindow=new Window
                {
                    ShowActivated=false,ShowInTaskbar=false,Focusable=false,Topmost=true,CanResize=false,
                    SystemDecorations=SystemDecorations.None,WindowStartupLocation=WindowStartupLocation.Manual,
                    Width=CloseSize, Height=CloseSize,Content=CloseButton(separate:true)
                };
                var button=closeWindow.TryGetPlatformHandle()?.Handle ?? 0;
                if (button==0) return false;
                SetWindowLongW(button,extendedStyle,GetWindowLongW(button,extendedStyle) | noActivate);
                if ((GetWindowLongW(button,extendedStyle) & noActivate)==0) return false;
                var style = GetWindowLongW(handle.Handle,extendedStyle);
                var flags = noActivate | transparent | layered;
                SetWindowLongW(handle.Handle,extendedStyle,style | flags);
                return (GetWindowLongW(handle.Handle,extendedStyle) & flags) == flags &&
                    SetLayeredWindowAttributes(handle.Handle,0,255,2);
            }
            if (OperatingSystem.IsLinux() && handle.HandleDescriptor == "XID")
                return PrepareX11(handle.Handle,toast.Width,scale,window==null);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
        return false;
    }

    static bool PrepareX11(nint window,double width,double scale,bool initial)
    {
        var display = XOpenDisplay(0);
        if (display == 0) return false;
        try
        {
            if (XShapeQueryVersion(display,out var major,out var minor) == 0 || (major == 1 && minor < 1)) return false;
            if (initial)
            {
                // Bypass focus-on-map policies, including focus-follows-mouse.
                const nuint overrideRedirect = 1 << 9;
                var attributes = new WindowAttributes { OverrideRedirect=1 };
                XChangeWindowAttributes(display,window,overrideRedirect,ref attributes);
                // Let compositors distinguish the toast from a regular application window.
                var type = XInternAtom(display,"_NET_WM_WINDOW_TYPE",0);
                var notification = XInternAtom(display,"_NET_WM_WINDOW_TYPE_NOTIFICATION",0);
                const int atom = 4, replace = 0;
                XChangeProperty(display,window,type,atom,32,replace,ref notification,1);
            }
            // Only the close target receives input. Recalculate for every reused
            // toast because the width and monitor scale can change between alerts.
            var target=new XRectangle
            {
                X=(short)Math.Round((width-CloseSize-Inset)*scale), Y=(short)Math.Round(Inset*scale),
                Width=(ushort)Math.Round(CloseSize*scale), Height=(ushort)Math.Round(CloseSize*scale)
            };
            const int shapeInput = 2, shapeSet = 0;
            XShapeCombineRectangles(display,window,shapeInput,0,0,ref target,1,shapeSet,0);
            return true;
        }
        finally { XCloseDisplay(display); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct XRectangle
    {
        public short X,Y;
        public ushort Width,Height;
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
    [DllImport("libXext.so.6")] static extern void XShapeCombineRectangles(nint display,nint window,int kind,int x,int y,ref XRectangle rectangles,int count,int operation,int ordering);
    [DllImport("user32.dll")] static extern int GetWindowLongW(nint window,int index);
    [DllImport("user32.dll")] static extern int SetWindowLongW(nint window,int index,int value);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(nint window,uint color,byte alpha,uint flags);
}
