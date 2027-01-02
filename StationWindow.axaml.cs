using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace DXAdvisor;

public partial class StationWindow : Window
{
    public StationWindow() => InitializeComponent();

    internal StationWindow(Settings settings,bool? sample,Func<Selection,string,bool?,bool> save) : this()
    {
        var station = settings.Station;
        ForecastSetup.IsVisible = string.IsNullOrEmpty(station.Grid) && settings.Options.Forecast.Source==ForecastSource.Off;
        CalculateHere.IsChecked=false;
        Locator.Text = station.Grid;
        Callsign.Text = station.Call;
        LogPath.Text = settings.Path;
        foreach (var band in Radio.Bands.Keys) BandOptions.Children.Add(new ToggleSwitch { Content=band });
        foreach (var mode in Radio.Modes) ModeOptions.Children.Add(new ToggleSwitch { Content=mode });
        SelectOptions(BandOptions,station.Bands);
        SelectOptions(ModeOptions,station.Modes);
        Demo.IsVisible = sample != true;
        if (sample == false) Apply.Content = "Save changes";
        Demo.Click += (_,_) => Close((bool?)false);
        Browse.Click += async (_,_) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title="Select WSJT-X ALL.TXT" });
            if (files.FirstOrDefault()?.TryGetLocalPath() is {} file) LogPath.Text = file;
        };
        DialogActions.Bind(this,Apply,Dismiss,() =>
        {
            var selection = station with
            {
                Grid=Locator.Text?.Trim().ToUpperInvariant() ?? "", Call=Callsign.Text?.Trim().ToUpperInvariant() ?? "",
                Bands=Selected(BandOptions), Modes=Selected(ModeOptions), Demo=false
            };
            if (!selection.Valid())
            {
                Problem.Text = "Use a 4 or 6 character grid, a valid callsign or blank, and at least one band and mode.";
                return;
            }
            if (!save(selection,LogPath.Text?.Trim() ?? "",ForecastSetup.IsVisible ? CalculateHere.IsChecked : null))
            {
                Problem.Text = "Cannot save station settings. Check file permissions.";
                return;
            }
            Close((bool?)true);
        });
    }

    static void SelectOptions(WrapPanel list, string[] chosen)
    {
        foreach (var item in list.Children.OfType<ToggleSwitch>())
            item.IsChecked = chosen.Contains((string)item.Content!);
    }

    static string[] Selected(WrapPanel list) => list.Children.OfType<ToggleSwitch>()
        .Where(c => c.IsChecked == true).Select(c => (string)c.Content!).ToArray();
}
