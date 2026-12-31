using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using System.Text.Json;

namespace DXAdvisor;

record WindowPlacement(int X,int Y,double Width,double Height,bool Maximized)
{
    public WindowPlacement Fit(PixelRect area,double scale,Size minimum)
    {
        var width = Math.Clamp(Width,minimum.Width,Math.Max(minimum.Width,area.Width/scale));
        var height = Math.Clamp(Height,minimum.Height,Math.Max(minimum.Height,area.Height/scale));
        return this with
        {
            Width=width, Height=height,
            X=Math.Clamp(X,area.X,Math.Max(area.X,area.Right-(int)Math.Ceiling(width*scale))),
            Y=Math.Clamp(Y,area.Y,Math.Max(area.Y,area.Bottom-(int)Math.Ceiling(height*scale)))
        };
    }
}

public partial class MainWindow
{
    void SetupWindowPlacement()
    {
        // Keep window geometry independent of station settings, even before first setup.
        var path = Path.ChangeExtension(FileName,"window.json");
        WindowPlacement? normal = null;
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<WindowPlacement>(File.ReadAllText(path)) is
                { Width: > 0, Height: > 0 } placement &&
                (Screens.ScreenFromPoint(new PixelPoint(placement.X,placement.Y)) ?? Screens.Primary ?? Screens.All.FirstOrDefault()) is {} screen)
            {
                normal = placement.Fit(screen.WorkingArea,screen.Scaling,new Size(MinWidth,MinHeight));
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = new PixelPoint(normal.X,normal.Y);
                Width = normal.Width;
                Height = normal.Height;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Fall back to the default size and system placement.
        }

        // A window manager may send moves/resizes just before a maximize or minimize event.
        var settle = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(150) };
        void Capture()
        {
            settle.Stop();
            if (WindowState == WindowState.Normal && ClientSize.Width >= MinWidth && ClientSize.Height >= MinHeight)
                normal = new(Position.X,Position.Y,ClientSize.Width,ClientSize.Height,false);
            else if (WindowState == WindowState.Maximized && normal != null)
                normal = normal with { Maximized=true };
        }
        void Changed()
        {
            settle.Stop();
            settle.Start();
        }
        settle.Tick += (_,_) => Capture();
        Opened += (_,_) =>
        {
            if (normal?.Maximized == true) WindowState = WindowState.Maximized;
            else Capture();
            PositionChanged += (_,_) => Changed();
            SizeChanged += (_,_) => Changed();
        };
        Closing += (_,_) =>
        {
            Capture();
            if (normal == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path+".tmp",JsonSerializer.Serialize(normal));
                File.Move(path+".tmp",path,true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A read-only profile must not prevent exiting.
            }
        };
    }
}
