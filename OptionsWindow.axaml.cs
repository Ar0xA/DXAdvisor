using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Globalization;

namespace DXAdvisor;

public partial class OptionsWindow : Window
{
    readonly Dictionary<string,TextBox> distances = new();
    readonly List<RareStation> stations = [];
    bool reset;
    string originalCall = "", originalLabel = "";

    public OptionsWindow() => InitializeComponent();

    internal OptionsWindow(Settings settings, List<Feed> reports, bool bands) : this()
    {
        var prefs = settings.Options;
        var sources = prefs.Sources;
        Live.IsChecked = sources.Live;
        Psk.IsChecked = sources.Psk;
        Wspr.IsChecked = sources.Wspr;
        Noaa.IsChecked = sources.Noaa;
        Rbn.IsChecked = sources.Rbn;
        Log.IsChecked = sources.Log;
        Calendar.IsChecked = sources.Calendar;

        var rules = prefs.Popups;
        Master.IsChecked = settings.Notifications;
        FocusPopup.IsChecked = rules.TakeFocus;
        Watch.IsChecked = rules.Watch;
        Rare.IsChecked = rules.Rare;
        Expeditions.IsChecked = rules.Expeditions;
        Events.IsChecked = rules.Events;
        Distance.IsChecked = rules.Dx;
        Vhf.IsChecked = rules.TwoMeters;
        Uhf.IsChecked = rules.SeventyCm;
        MaxAge.Text = rules.MaxAgeMinutes.ToString();
        Repeat.Text = rules.RepeatMinutes.ToString();
        Duration.Text = rules.DurationSeconds.ToString();
        Quiet.IsChecked = rules.QuietFrom.HasValue;
        From.Text = (rules.QuietFrom ?? TimeSpan.FromHours(22)).ToString(@"hh\:mm");
        Until.Text = (rules.QuietUntil ?? TimeSpan.FromHours(7)).ToString(@"hh\:mm");
        Quiet.IsCheckedChanged += (_,_) => ToggleQuiet();
        ToggleQuiet();
        Radius.Text = rules.RadiusKm.ToString();
        Area.SelectionChanged += (_,_) => ExplainArea(settings.Station.Grid);
        Area.SelectedIndex = (int)rules.Scope;
        ExplainArea(settings.Station.Grid);

        foreach (var band in Radio.Bands.Keys)
        {
            var limit = new TextBox { MaxLength=5, Text=prefs.Minimum(band,settings.Station.Dx).ToString() };
            distances[band] = limit;
            var row = new Grid { ColumnDefinitions=new("64,*,38"), Margin=new Thickness(0,5,12,5) };
            var title = new TextBlock { Text=band, VerticalAlignment=VerticalAlignment.Center, FontWeight=FontWeight.SemiBold };
            var units = new TextBlock { Text="km", VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(6,0) };
            Grid.SetColumn(limit,1);
            Grid.SetColumn(units,2);
            row.Children.Add(title);
            row.Children.Add(limit);
            row.Children.Add(units);
            Grid.SetColumn(row,(distances.Count-1)/6);
            Grid.SetRow(row,(distances.Count-1)%6);
            Limits.Children.Add(row);
        }
        ResetDistances.Click += (_,_) =>
        {
            foreach (var (band,box) in distances) box.Text = new Preferences().Minimum(band,4000).ToString();
        };

        stations.AddRange(prefs.Rare);
        RareList.SelectionChanged += (_,_) => EditEntry(RareList.SelectedIndex);
        AddStation.Click += (_,_) => UpdateRare();
        NewEntry.Click += (_,_) => { RareList.SelectedIndex=-1; EditEntry(-1); };
        RemoveStation.Click += (_,_) =>
        {
            if (RareList.SelectedIndex < 0) return;
            stations.RemoveAt(RareList.SelectedIndex);
            ListStations();
        };
        ListStations();
        var calendar = reports.FirstOrDefault(f => f.Name == "HamDXMap");
        var active = Expedition.ActiveCalls(reports,DateTimeOffset.UtcNow);
        CalendarStatus.Text = !sources.Calendar ? "Calendar disabled" : calendar == null ? "Start monitoring to load the calendar" :
            calendar.Status != "OK" ? $"HamDXMap · {calendar.Status}" : $"{active.Length} scheduled calls today · UTC";
        foreach (var item in active)
        {
            var row = new Grid { ColumnDefinitions=new("155,*,180"), Margin=new Thickness(0,3) };
            var call = new TextBlock { Text=item.Call, FontWeight=FontWeight.Bold, Foreground=Brush.Parse("#006158") };
            var location = new TextBlock { Text=item.Location, TextWrapping=TextWrapping.Wrap };
            var dates = new TextBlock { Text=$"{item.Start:dd MMM} – {item.End.AddDays(-1):dd MMM yyyy}",HorizontalAlignment=HorizontalAlignment.Right };
            Grid.SetColumn(location,1);
            Grid.SetColumn(dates,2);
            row.Children.Add(call);
            row.Children.Add(location);
            row.Children.Add(dates);
            CalendarEntries.Children.Add(row);
        }
        ResetCards.Click += (_,_) =>
        {
            reset = true;
            ResetLabel.Text = "Save options to restore the original positions and sizes of all cards.";
            ResetCards.IsEnabled = false;
        };
        Commit.Click += (_,_) => Save();
        Dismiss.Click += (_,_) => Close();
        Tabs.SelectedIndex = bands ? 1 : 0;
    }

    void ToggleQuiet() => From.IsEnabled = Until.IsEnabled = Quiet.IsChecked == true;

    void ExplainArea(string grid)
    {
        var square = grid.Length >= 4 ? grid[..4] : "your four-character square";
        Radius.IsEnabled = Area.SelectedIndex == 2;
        AreaHelp.Text = Area.SelectedIndex switch
        {
            1 => $"Only receivers in {square}, plus your own decodes. Unknown receiver grids are excluded.",
            2 => "Measure from your grid center to the receiver’s locator. Live PSK adds surrounding squares, up to 32 total. Precision depends on the reported grid.",
            _ => "Watched calls and events can be spotted worldwide. Distance alerts still require a path involving you or a nearby station."
        };
    }

    void EditEntry(int index)
    {
        var entry = index >= 0 && index < stations.Count ? stations[index] : null;
        RareCall.Text = originalCall = entry?.Call ?? "";
        RareNote.Text = originalLabel = entry?.Label ?? "";
        AddStation.Content = entry == null ? "Add station" : "Update";
        RemoveStation.IsEnabled = entry != null;
        Problem.Text = "";
    }

    void ListStations()
    {
        RareList.SelectedIndex = -1;
        RareList.ItemsSource = stations.Select(x => x.Label == "" ? x.Call : $"{x.Call}    ·    {x.Label}").ToArray();
        RareCount.Text = $"{stations.Count} of 100 entries";
        EditEntry(-1);
    }

    bool UpdateRare()
    {
        int index = RareList.SelectedIndex;
        var entry = new RareStation(RareCall.Text?.Trim().ToUpperInvariant() ?? "", RareNote.Text?.Trim() ?? "");
        if (!entry.Valid()) return Invalid("Enter a call or prefix, for example 4U1UN or 3Y0*.",2);
        if (stations.Where((_,i) => i != index).Any(x => x.Call == entry.Call))
            return Invalid("This call is already listed. Select its row to edit it.",2);
        if (index >= 0) stations[index] = entry;
        else if (stations.Count == 100) return Invalid("The rare list holds up to 100 entries.",2);
        else stations.Add(entry);
        ListStations();
        RareCall.Focus();
        return true;
    }

    bool Invalid(string message, int tab)
    {
        Tabs.SelectedIndex = tab;
        Problem.Text = message;
        return false;
    }

    void Save()
    {
        var limits = new Dictionary<string,int>();
        foreach (var (band,box) in distances)
        {
            if (!int.TryParse(box.Text,out var km) || km is < 0 or > 20000)
            {
                Invalid($"Enter 0–20000 km for {band}.",1);
                box.Focus();
                return;
            }
            limits[band] = km;
        }
        TimeSpan? start = null, end = null;
        if (Quiet.IsChecked == true)
        {
            if (!TimeSpan.TryParseExact(From.Text,@"hh\:mm",CultureInfo.InvariantCulture,out var a) ||
                !TimeSpan.TryParseExact(Until.Text,@"hh\:mm",CultureInfo.InvariantCulture,out var b) || a == b)
            {
                Invalid("Use two different local times in HH:mm format.",0);
                return;
            }
            start = a;
            end = b;
        }
        int Number(TextBox field) => int.TryParse(field.Text,out var n) ? n : -1;
        var scope = (ReceiverScope)Area.SelectedIndex;
        var rules = new PopupRules(Watch.IsChecked == true, Rare.IsChecked == true, Expeditions.IsChecked == true,
            Events.IsChecked == true, Distance.IsChecked == true,Vhf.IsChecked == true,Uhf.IsChecked == true,
            Number(Repeat),Number(MaxAge),Number(Duration),start,end,scope,
            scope == ReceiverScope.Nearby ? Number(Radius) : Math.Clamp(Number(Radius),1,500),FocusPopup.IsChecked == true);
        if (!rules.Valid())
        {
            Invalid("Use 1–30 min age, 1–1440 min repeat, 3–60 sec display and 1–500 km nearby.",0);
            return;
        }
        if ((RareCall.Text != originalCall || RareNote.Text != originalLabel) && !UpdateRare()) return;
        var sources = new Sources(Live.IsChecked == true,Psk.IsChecked == true,Wspr.IsChecked == true,Noaa.IsChecked == true,
            Rbn.IsChecked == true,Log.IsChecked == true,Calendar.IsChecked == true);
        var prefs = new Preferences { Sources=sources, Popups=rules, Rare=stations.ToArray(), Distances=limits };
        Close(((Preferences Options,bool Enabled,bool Reset)?)(prefs,Master.IsChecked == true,reset));
    }
}
