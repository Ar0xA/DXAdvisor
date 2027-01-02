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
    readonly Dictionary<Continent,ToggleSwitch> continentBoxes = new();
    WatchEntries watchEntries = new([],[]);
    AlertRules spotAlerts = new();
    PopupRules popups = new();
    bool reset;

    public OptionsWindow() => InitializeComponent();

    internal OptionsWindow(Settings settings, List<Feed> reports, bool bands) : this()
    {
        var prefs = settings.Options;
        ForecastChoice.SelectionChanged += (_,_) =>
        {
            if (Tabs.SelectedItem==ForecastTab) Problem.Text="";
            LocalInfo.IsVisible=ForecastChoice.SelectedIndex==1;
            ServerInfo.IsVisible=ForecastChoice.SelectedIndex==2;
            ForecastPower.IsVisible=ForecastChoice.SelectedIndex>0;
        };
        void SetForecast(ForecastOptions f)
        {
            ForecastChoice.SelectedIndex=(int)f.Source;
            ForecastHost.Text=f.Server;
            ForecastAntenna.SelectedIndex=f.Antenna;
            ForecastWatts.Text=f.Watts.ToString();
        }
        SetForecast(prefs.Forecast);
        ResetForecast.Click += (_,_)=>SetForecast(new());
        Verbosity.SelectedIndex = (int)prefs.Logging;
        Retention.Text = prefs.LogMinutes.ToString();
        OpenLogs.Click += (_,_) =>
        {
            if (AppLog.Current is not {} log) return;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(log.Folder) { UseShellExecute=true });
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                Problem.Text = "Log folder: "+log.Folder;
            }
        };
        var sources = prefs.Sources;
        SetupScoring(prefs.Scoring);
        ResetLogs.Click += (_,_) => { Verbosity.SelectedIndex=0; Retention.Text="60"; };
        HamCluster.IsChecked=sources.HamCluster;
        HamRbn.IsChecked=sources.HamRbn;
        Udp.IsChecked=sources.Udp;
        UdpPort.Text=sources.UdpPort.ToString();
        ResetPort.Click += (_,_) => UdpPort.Text="2237";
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
            var box = new ToggleSwitch { Content=name, IsChecked=prefs.HiddenContinents.HasFlag(area) };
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
        AlwaysShowExpeditionSpots.IsChecked = prefs.AlwaysShowExpeditionSpots;
        spotAlerts = prefs.SpotAlerts;
        popups = rules;
        AddAlertRow("Watchlist", r => r.Watch, (r,on) => r with { Watch=on });
        AddAlertRow("Rare stations", r => r.Rare, (r,on) => r with { Rare=on });
        AddAlertRow("DXpeditions", r => r.Expeditions, (r,on) => r with { Expeditions=on });
        AddAlertRow("US 1×1 events", r => r.Events, (r,on) => r with { Events=on });
        AddAlertRow("DX distance", r => r.Dx, (r,on) => r with { Dx=on });
        AddAlertRow("2m distance", r => r.TwoMeters, (r,on) => r with { TwoMeters=on });
        AddAlertRow("70cm distance", r => r.SeventyCm, (r,on) => r with { SeventyCm=on });
        AddAlertRow("POTA", r => r.Pota, (r,on) => r with { Pota=on });
        AddAlertRow("Possible special events", r => r.PossibleEvents, (r,on) => r with { PossibleEvents=on },
            "Match anniversary-style calls such as PA100RADIO. Pattern matches are not verified events.");
        AddAlertRow("Include WSPR reports", r => r.Wspr, (r,on) => r with { Wspr=on },
            "Allow WSPR reports that match an enabled alert type.");
        Master.IsCheckedChanged += (_,_) => UpdateSwitches();
        UpdateSwitches();

        var preview = new PassiveToast();
        Closed += (_,_) => preview.Dismiss();
        NotificationStyle.SelectionChanged += (_,_) =>
        {
            preview.Dismiss();
            TestPopup.Content = "Test pop-up";
            CustomPlacement.IsVisible = NotificationStyle.SelectedIndex == 0;
            SystemHelp.IsVisible = !CustomPlacement.IsVisible;
        };
        bool mac = OperatingSystem.IsMacOS();
        NotificationStyle.SelectedIndex = !mac && rules.UseSystemNotifications ? 1 : 0;
        if (mac)
        {
            NotificationStyle.IsEnabled = false;
            PauseInFullscreen.IsVisible = false;
            SystemHelp.Text = "On macOS, alerts appear inside DX Advisor while its window is visible.";
            SystemHelp.IsVisible = true;
        }
        TestPopup.Click += async (_,_) =>
        {
            if (preview.IsVisible)
            {
                preview.Dismiss();
                TestPopup.Content = "Test pop-up";
                return;
            }
            if (!ReadDuration(out var seconds)) return;
            Problem.Text = "";
            TestPopup.Content = "Dismiss test";
            var selected = PopupSettings(seconds);
            if (await preview.ShowNotification(this,PreviewFallback,selected,
                "DX Advisor · Test pop-up",$"{DateTimeOffset.UtcNow:HH:mm} UTC   14.074 MHz   ·   FT8",
                "Watchlist",selected.UseSystemNotifications ? "Sample report" : $"Sample report · {seconds} seconds",
                () => TestPopup.Content = "Test pop-up",preview:true))
                TestPopup.Content = "Test pop-up";
        };
        MaxAge.Text = rules.MaxAgeMinutes.ToString();
        Repeat.Text = rules.RepeatMinutes.ToString();
        PopupLocation.SelectedIndex = (int)rules.Position;
        Duration.Text = rules.DurationSeconds.ToString();
        PauseInFullscreen.IsChecked = !mac && rules.PauseInFullscreen;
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

        watchEntries = WatchEntries.From(settings);
        EditWatchlist.Click += async (_,_) =>
        {
            var editor = new WatchEditor(watchEntries);
            if (await editor.ShowDialog<WatchEntries?>(this) is {} entries)
                watchEntries = entries;
        };
        var calendar = reports.FirstOrDefault(f => f.Name == "HamDXMap");
        var active = Expedition.ActiveCalls(reports,DateTimeOffset.UtcNow);
        void UpdateCalendar()
        {
            UpdateSwitches();
            CalendarEntries.IsVisible = Calendar.IsChecked == true;
            CalendarStatus.Text = Calendar.IsChecked != true ? "Calendar disabled in Sources" :
                !sources.Calendar ? "Save options to load the calendar" :
                calendar == null ? "Waiting for the calendar" :
                calendar.Status != "OK" ? $"HamDXMap · {calendar.Status}" :
                !calendar.CalendarValid(DateTimeOffset.UtcNow) ? "Calendar out of date" :
                $"{active.Length} scheduled calls today · UTC";
        }
        Calendar.IsCheckedChanged += (_,_) => UpdateCalendar();
        PotaSource.IsCheckedChanged += (_,_) => UpdateSwitches();
        UpdateCalendar();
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
        if (bands) Tabs.SelectedItem = DistancesTab;
    }

    void UpdateSwitches()
    {
        PopupHeading.Opacity = Master.IsChecked == true ? 1 : 0.55;
        AlwaysShowPotaSpots.IsEnabled = spotAlerts.Pota && PotaSource.IsChecked == true;
        AlwaysShowExpeditionSpots.IsEnabled = spotAlerts.Expeditions && Calendar.IsChecked == true;
    }

    void AddAlertRow(string title, Func<AlertRules,bool> read, Func<AlertRules,bool,AlertRules> update, string? tip=null)
    {
        int row = AlertGrid.RowDefinitions.Count;
        AlertGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var label = new TextBlock { Text=title, VerticalAlignment=VerticalAlignment.Center };
        if (tip != null) ToolTip.SetTip(label,tip);
        Grid.SetRow(label,row);
        AlertGrid.Children.Add(label);

        ToggleSwitch AddSwitch(int column,string channel,bool enabled)
        {
            var toggle = new ToggleSwitch { IsChecked=enabled, HorizontalAlignment=HorizontalAlignment.Center,
                Width=40, HorizontalContentAlignment=HorizontalAlignment.Center };
            Avalonia.Automation.AutomationProperties.SetName(toggle,title+" "+channel);
            Grid.SetRow(toggle,row);
            Grid.SetColumn(toggle,column);
            AlertGrid.Children.Add(toggle);
            return toggle;
        }
        var spot = AddSwitch(1,"spot alerts",read(spotAlerts));
        var popup = AddSwitch(2,"pop-ups",read(popups));
        popup.IsEnabled = Master.IsChecked == true;
        Master.IsCheckedChanged += (_,_) => popup.IsEnabled = Master.IsChecked == true;
        spot.IsCheckedChanged += (_,_) =>
        {
            spotAlerts = update(spotAlerts,spot.IsChecked == true);
            UpdateSwitches();
        };
        popup.IsCheckedChanged += (_,_) => popups = (PopupRules)update(popups,popup.IsChecked == true);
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

    void Invalid(string message, TabItem tab)
    {
        Tabs.SelectedItem = tab;
        Problem.Text = message;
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
                Invalid($"Enter 0–{unit.FromKm(20000)} {unit.Symbol()} for {band}.",DistancesTab);
                field.Box.Focus();
                return false;
            }
            limits[band] = km;
        }
        return true;
    }

    bool ReadDuration(out int seconds)
    {
        if (int.TryParse(Duration.Text,out seconds) && seconds is >= 3 and <= 60) return true;
        if (NotificationStyle.SelectedIndex == 1)
        {
            seconds = popups.DurationSeconds;
            return true;
        }
        Invalid("Enter a duration between 3 and 60 seconds.",PopupsTab);
        Duration.Focus();
        return false;
    }

    PopupRules PopupSettings(int seconds) => popups with
    {
        PauseInFullscreen=PauseInFullscreen.IsChecked == true,
        UseSystemNotifications=NotificationStyle.SelectedIndex == 1,
        Position=(PopupPosition)PopupLocation.SelectedIndex, DurationSeconds=seconds
    };

    void Save()
    {
        if (!ReadDistances() || !ReadDuration(out var seconds)) return;
        if (!int.TryParse(Retention.Text,out var minutes) || minutes is < 1 or > AppLog.MaxMinutes)
        {
            Invalid("Keep logs for 1 to 10,080 minutes.",LoggingTab);
            return;
        }
        var source=(ForecastSource)ForecastChoice.SelectedIndex;
        if (!int.TryParse(ForecastWatts.Text,out int watts) || watts is <1 or >1500)
        {
            if (source!=ForecastSource.Off) { Invalid("Use 1 to 1500 watts.",ForecastTab); return; }
            watts=100;
        }
        var forecast=new ForecastOptions(source,watts,ForecastHost.Text?.Trim() ?? "",ForecastAntenna.SelectedIndex);
        if (!forecast.Valid()) { Invalid("Enter the HTTPS server address without a path, or HTTP on localhost.",ForecastTab); return; }
        TimeSpan? start = null, end = null;
        if (Quiet.IsChecked == true)
        {
            if (!TimeSpan.TryParseExact(From.Text,@"hh\:mm",CultureInfo.InvariantCulture,out var a) ||
                !TimeSpan.TryParseExact(Until.Text,@"hh\:mm",CultureInfo.InvariantCulture,out var b) || a == b)
            {
                Invalid("Use two different local times in HH:mm format.",PopupsTab);
                return;
            }
            start = a;
            end = b;
        }
        int Number(TextBox field) => int.TryParse(field.Text,out var n) ? n : -1;
        var scope = (ReceiverScope)Area.SelectedIndex;
        var rules = PopupSettings(seconds) with
        {
            RepeatMinutes=Number(Repeat), MaxAgeMinutes=Number(MaxAge),
            QuietFrom=start, QuietUntil=end, Scope=scope,
            RadiusKm=scope == ReceiverScope.Nearby ? Number(Radius) : Math.Clamp(Number(Radius),1,500)
        };
        if (!rules.Valid())
        {
            if (rules.RadiusKm is < 1 or > 500)
                Invalid("Enter a nearby radius between 1 and 500 km.",FiltersTab);
            else
                Invalid("Use 1–30 minutes for spot age and 1–1440 minutes for repeats.",PopupsTab);
            return;
        }
        var scoring=ReadScoring();
        if (!scoring.Valid()) { Invalid("Give at least one component a positive weight.",ScoringTab); return; }
        var port=Number(UdpPort);
        if (port is <1024 or >65535)
        {
            if (Udp.IsChecked==true) { Invalid("Use a UDP port from 1024 to 65535.",SourcesTab); return; }
            port=2237;
        }
        var sources = new Sources(Live.IsChecked == true,Psk.IsChecked == true,Wspr.IsChecked == true,Noaa.IsChecked == true,
            Rbn.IsChecked == true,Log.IsChecked == true,Calendar.IsChecked == true,PotaSource.IsChecked == true,Cluster.IsChecked == true,
            PublicDns.IsChecked == true,HamCluster.IsChecked==true,HamRbn.IsChecked==true,Udp.IsChecked==true,port);
        var hidden = Continent.None;
        foreach (var (area,box) in continentBoxes)
            if (box.IsChecked == true) hidden |= area;
        var prefs = new Preferences { Forecast=forecast, Scoring=scoring, HiddenContinents=hidden, Sources=sources, Popups=rules, Rare=watchEntries.Rare, Distances=limits, Unit=unit,
            Logging=(LogLevel)Verbosity.SelectedIndex, LogMinutes=minutes, SpotAlerts=spotAlerts,
            KeepRareOnTop=watchEntries.KeepRareOnTop, AlwaysShowPotaSpots=AlwaysShowPotaSpots.IsChecked == true,
            AlwaysShowExpeditionSpots=AlwaysShowExpeditionSpots.IsChecked == true };
        Close(((Preferences Options,string[] Watch,bool Enabled,bool Reset)?)(prefs,watchEntries.Watch,Master.IsChecked == true,reset));
    }
}
