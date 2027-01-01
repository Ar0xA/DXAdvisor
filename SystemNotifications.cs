using Avalonia.Controls;
using Avalonia.Platform;
using System.Runtime.InteropServices;
using Tmds.DBus.Protocol;

namespace DXAdvisor;

sealed class SystemNotifications
{
    nint iconOwner;

    public async Task<bool> TrySend(Window owner,string title,string body)
    {
        try
        {
            if (OperatingSystem.IsWindows() && owner.TryGetPlatformHandle() is { HandleDescriptor:"HWND" } handle)
                return SendWindows(handle.Handle,title,body);
            if (!OperatingSystem.IsLinux()) return false;
            var bus = Connection.Session;
            await bus.CallMethodAsync(NotifyMessage(bus,title,body)).WaitAsync(TimeSpan.FromSeconds(4));
            return true;
        }
        catch (Exception e) when (e is DBusException or ConnectException or DisconnectedException or ProtocolException
            or TimeoutException or IOException or ArgumentException or NotSupportedException or InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    static MessageBuffer NotifyMessage(Connection bus,string title,string body)
    {
        const string service = "org.freedesktop.Notifications";
        using var writer = bus.GetMessageWriter();
        writer.WriteMethodCallHeader(service,"/org/freedesktop/Notifications",service,"Notify","susssasa{sv}i");
        writer.WriteString("DX Advisor");
        writer.WriteUInt32(0);
        writer.WriteString("");
        writer.WriteString(title);
        writer.WriteString(System.Security.SecurityElement.Escape(body)!);
        writer.WriteArray(Array.Empty<string>());
        var hints = writer.WriteDictionaryStart();
        writer.WriteDictionaryEnd(hints);
        writer.WriteInt32(-1); // Let the notification server choose the display time.
        return writer.CreateMessage();
    }

    // Windows delivers Shell notifications through an icon associated with the sending window.
    bool SendWindows(nint handle,string title,string body)
    {
        const uint add=0, modify=1, icon=2, tip=4, info=16, information=1, respectQuietTime=128;
        var data = new NotifyIconData
        {
            Size=Marshal.SizeOf<NotifyIconData>(), Window=handle, Id=1, Flags=icon|tip|info,
            Icon=LoadIconW(0,32516), Tip="DX Advisor", InfoFlags=information|respectQuietTime,
            Title=title.Length<=63 ? title : title[..62]+"…",
            Body=body.Length<=255 ? body : body[..254]+"…"
        };
        if (iconOwner == handle && Shell_NotifyIconW(modify,ref data)) return true;
        if (!Shell_NotifyIconW(add,ref data)) return false;
        iconOwner = handle;
        return true;
    }

    public void RemoveIcon()
    {
        if (iconOwner == 0) return;
        const uint delete = 2;
        var data = new NotifyIconData { Size=Marshal.SizeOf<NotifyIconData>(), Window=iconOwner, Id=1 };
        Shell_NotifyIconW(delete,ref data);
        iconOwner = 0;
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct NotifyIconData
    {
        public int Size;
        public nint Window;
        public uint Id,Flags,CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Tip;
        public uint State,StateMask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string Body;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string Title;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll")] static extern bool Shell_NotifyIconW(uint action,ref NotifyIconData data);
    [DllImport("user32.dll")] static extern nint LoadIconW(nint instance,nint resource);
}
