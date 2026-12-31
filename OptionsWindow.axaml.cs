using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Globalization;

namespace DXAdvisor;

public partial class OptionsWindow : Window
{
    readonly Dictionary<string,(TextBox Box,TextBlock Label)> distances = new();
    readonly Dictionary<string,int> limits = new();
    DistanceUnit unit;
    readonly Dictionary<Continent,CheckBox> continentBoxes = new();
    readonly List<RareStation> stations = [];
    string[] watchCalls = [];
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
        PotaSource.IsChecked = sources.Pota;
        Cluster.IsChecked = sources.Cluster;
        PublicDns.IsChecked = sources.PublicDns;
        AlwaysShowPotaSpots.IsChecked = prefs.AlwaysShowPotaSpots;

        foreach (var area in Enum.GetValues<Continent>())
        {
            if (area is Continent.None or Continent.All) continue;
            var name = area switch
            {
                Continent.NorthAmerica => "North America",
                Continent.SouthAmerica => "South America",
                _ => area.ToString()
            };
            var box = new CheckBox { Content=name, IsChecked=prefs.HiddenContinents.HasFlag(area) };
            Grid.SetColumn(box,continentBoxes.Count%3);
            Grid.SetRow(box,continentBoxes.Count/3);
            ContinentFilters.Children.Add(box);
            continentBoxes[area] = box;
        }
        ShowAllContinents.Click += (_,_) =>
        {
            foreach (var box in continentBoxes.Values) box.IsChecked = false;
        };

        var rules = prefs.Popups;
        Master.IsChecked = settings.Notifications;
        Watch.IsChecked = rules.Watch;
        Rare.IsChecked = rules.Rare;
        Expeditions.IsChecked = rules.Expeditions;
        PotaAlerts.IsChecked = rules.Pota;
        AlwaysShowExpeditionSpots.IsChecked = prefs.AlwaysShowExpeditionSpots;
        Events.IsChecked = rules.Events;
        PossibleEvents.IsChecked = rules.PossibleEvents;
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
            var limit = new TextBox { MaxLength=5 };
            limits[band] = prefs.Minimum(band,settings.Station.Dx);
            var row = new Grid { ColumnDefinitions=new("64,*,38"), Margin=new Thickness(0,5,12,5) };
            var title = new TextBlock { Text=band, VerticalAlignment=VerticalAlignment.Center, FontWeight=FontWeight.SemiBold };
            var units = new TextBlock { VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(6,0) };
            distances[band] = (limit,units);
            Grid.SetColumn(limit,1);
            Grid.SetColumn(units,2);
            row.Children.Add(title);
            row.Children.Add(limit);
            row.Children.Add(units);
            Grid.SetColumn(row,(distances.Count-1)/6);
            Grid.SetRow(row,(distances.Count-1)%6);
            Limits.Children.Add(row);
        }
        unit = prefs.Unit;
        Units.SelectedIndex = (int)unit;
        ShowDistances();
        Units.SelectionChanged += (_,_) =>
        {
            if (Units.SelectedIndex == (int)unit) return;
            if (!ReadDistances()) { Units.SelectedIndex = (int)unit; return; }
            unit = (DistanceUnit)Units.SelectedIndex;
            ShowDistances();
        };
        ResetDistances.Click += (_,_) =>
        {
            var defaults = new Preferences();
            foreach (var band in distances.Keys) limits[band] = defaults.Minimum(band,4000);
            ShowDistances();
        };

        watchCalls = settings.Station.Watch;
        stations.AddRange(prefs.Rare);
        EditWatchlist.Click += async (_,_) =>
        {
            if (!CommitRareEdit()) return;
            var editor = new WatchEditor(new WatchEntries(watchCalls,stations.ToArray()));
            if (await editor.ShowDialog<WatchEntries?>(this) is not {} entries) return;
            watchCalls = entries.Watch;
            stations.Clear();
            stations.AddRange(entries.Rare);
            ListStations();
        };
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
        DialogActions.Bind(this,Commit,Dismiss,Save);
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

    bool CommitRareEdit() => (RareCall.Text == originalCall && RareNote.Text == originalLabel) || UpdateRare();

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

    void ShowDistances()
    {
        Problem.Text = "";
        foreach (var (band,field) in distances)
        {
            field.Box.Text = unit.FromKm(limits[band]).ToString();
            field.Label.Text = unit.Symbol();
        }
    }

    bool ReadDistances()
    {
        foreach (var (band,field) in distances)
        {
            if (!unit.TryRead(field.Box.Text,limits[band],out var km))
            {
                Invalid($"Enter 0–{unit.FromKm(20000)} {unit.Symbol()} for {band}.",1);
                field.Box.Focus();
                return false;
            }
            limits[band] = km;
        }
        return true;
    }

    void Save()
    {
        if (!ReadDistances()) return;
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
            scope == ReceiverScope.Nearby ? Number(Radius) : Math.Clamp(Number(Radius),1,500),PotaAlerts.IsChecked == true,
            PossibleEvents.IsChecked == true);
        if (!rules.Valid())
        {
            Invalid("Use 1–30 min age, 1–1440 min repeat, 3–60 sec display and 1–500 km nearby.",0);
            return;
        }
        if (!CommitRareEdit()) return;
        var sources = new Sources(Live.IsChecked == true,Psk.IsChecked == true,Wspr.IsChecked == true,Noaa.IsChecked == true,
            Rbn.IsChecked == true,Log.IsChecked == true,Calendar.IsChecked == true,PotaSource.IsChecked == true,Cluster.IsChecked == true,
            PublicDns.IsChecked == true);
        var hidden = Continent.None;
        foreach (var (area,box) in continentBoxes)
            if (box.IsChecked == true) hidden |= area;
        var prefs = new Preferences { HiddenContinents=hidden, Sources=sources, Popups=rules, Rare=stations.ToArray(), Distances=limits, Unit=unit,
            AlwaysShowPotaSpots=AlwaysShowPotaSpots.IsChecked == true,
            AlwaysShowExpeditionSpots=AlwaysShowExpeditionSpots.IsChecked == true };
        Close(((Preferences Options,string[] Watch,bool Enabled,bool Reset)?)(prefs,watchCalls,Master.IsChecked == true,reset));
    }
}
