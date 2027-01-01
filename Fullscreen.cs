using Avalonia.Controls;
using System.Runtime.InteropServices;
using System.Text;

namespace DXAdvisor;

static class Fullscreen
{
    public static bool Active(Window owner)
    {
        if (owner.IsActive) return false;
        try
        {
            if (OperatingSystem.IsLinux()) return X11Active();
            if (!OperatingSystem.IsWindows()) return false;
            var foreground = GetForegroundWindow();
            if (foreground == 0 || foreground == GetDesktopWindow() || foreground == GetShellWindow() ||
                !GetWindowRect(foreground,out var rect)) return false;
            var name = new StringBuilder(128);
            GetClassNameW(foreground,name,name.Capacity);
            if (name.ToString() is "WorkerW" or "Progman" or "Shell_TrayWnd") return false;
            return owner.Screens.All.Any(s => rect.Left <= s.Bounds.X && rect.Top <= s.Bounds.Y &&
                rect.Right >= s.Bounds.Right && rect.Bottom >= s.Bounds.Bottom);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern nint GetDesktopWindow();
    [DllImport("user32.dll")] static extern nint GetShellWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint window,out Rect bounds);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int GetClassNameW(nint window,StringBuilder name,int length);

    // Query only the foreground window's EWMH state. Checked XCB requests tolerate
    // a game exiting between the two reads. No hooks or polling thread.
    static bool X11Active()
    {
        var connection = xcb_connect(0,out var screen);
        if (connection == 0) return false;
        try
        {
            if (xcb_connection_has_error(connection) != 0) return false;
            var roots = xcb_setup_roots_iterator(xcb_get_setup(connection));
            while (screen-- > 0 && roots.Remaining > 0) xcb_screen_next(ref roots);
            if (roots.Remaining == 0) return false;
            var root = (uint)Marshal.ReadInt32(roots.Data);
            var active = Atom(connection,"_NET_ACTIVE_WINDOW");
            var state = Atom(connection,"_NET_WM_STATE");
            var fullscreen = Atom(connection,"_NET_WM_STATE_FULLSCREEN");
            if (active == 0 || state == 0 || fullscreen == 0) return false;
            const uint windowType=33, atomType=4;
            var window = Property(connection,root,active,windowType).FirstOrDefault();
            return window != 0 && Property(connection,window,state,atomType).Contains(fullscreen);
        }
        finally { xcb_disconnect(connection); }
    }

    static uint Atom(nint connection,string name)
    {
        var cookie = xcb_intern_atom(connection,1,(ushort)name.Length,name);
        var reply = xcb_intern_atom_reply(connection,cookie,0);
        if (reply == 0) return 0;
        try { return (uint)Marshal.ReadInt32(reply,8); } // xcb_intern_atom_reply_t.atom
        finally { free(reply); }
    }

    static uint[] Property(nint connection,uint window,uint property,uint type)
    {
        var cookie = xcb_get_property(connection,0,window,property,type,0,64);
        var reply = xcb_get_property_reply(connection,cookie,0);
        if (reply == 0) return [];
        try
        {
            if (Marshal.ReadByte(reply,1) != 32) return [];
            var data = xcb_get_property_value(reply);
            var result = new uint[xcb_get_property_value_length(reply)/4];
            for (int i=0;i<result.Length;i++) result[i] = (uint)Marshal.ReadInt32(data,i*4);
            return result;
        }
        finally { free(reply); }
    }

    const string Xcb = "libxcb.so.1";
    [StructLayout(LayoutKind.Sequential)]
    struct Roots { public nint Data; public int Remaining,Index; }
    [DllImport(Xcb)] static extern nint xcb_connect(nint display,out int screen);
    [DllImport(Xcb)] static extern int xcb_connection_has_error(nint connection);
    [DllImport(Xcb)] static extern void xcb_disconnect(nint connection);
    [DllImport(Xcb)] static extern nint xcb_get_setup(nint connection);
    [DllImport(Xcb)] static extern Roots xcb_setup_roots_iterator(nint setup);
    [DllImport(Xcb)] static extern void xcb_screen_next(ref Roots roots);
    [DllImport(Xcb)] static extern uint xcb_intern_atom(nint connection,byte onlyExisting,ushort length,string name);
    [DllImport(Xcb)] static extern nint xcb_intern_atom_reply(nint connection,uint cookie,nint error);
    [DllImport(Xcb)] static extern uint xcb_get_property(nint connection,byte delete,uint window,uint property,uint type,uint offset,uint length);
    [DllImport(Xcb)] static extern nint xcb_get_property_reply(nint connection,uint cookie,nint error);
    [DllImport(Xcb)] static extern nint xcb_get_property_value(nint reply);
    [DllImport(Xcb)] static extern int xcb_get_property_value_length(nint reply);
    [DllImport("libc")] static extern void free(nint memory);
}
