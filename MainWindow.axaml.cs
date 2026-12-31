using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System.Text.Json;

namespace DXAdvisor;

record Settings(Selection Station, string Path, bool Notifications)
{
    public Preferences Options { get; init; } = new();
    public bool WatchInitialized { get; init; }
    public Settings WithExamples()
    {
        if (WatchInitialized || Station.Watch.Length > 0 || Options.Rare.Length > 0)
            return this with { WatchInitialized=true };
        return new WatchEntries([],WatchEntries.Examples).Apply(this);
    }

    public CardLayout Layout { get; init; } = new();
}

public partial class MainWindow : Window
{
    static readonly string FileName = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData),"DXAdvisor","station.json");
    static readonly Selection Example = new("JO22","PA0EX",
        ["5m","80m","40m","20m","15m","10m","6m","2m","70cm"],["FT8","FT4","CW"],["4U1UN"],4000,true);
    readonly Feeds feeds = new(pskState:Path.ChangeExtension(FileName,"psk-next"));
    LiveWatch? live;
    string[] subscriptions = [];
    int generation;
    List<Feed> cached = [];
    DateTimeOffset nextScan;
    string? scanError;
    bool busy;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly Dictionary<string,DateTimeOffset> notified = new();
    Settings saved = new Settings(Example with { Grid="", Call="", Watch=[], Demo=false },"",true).WithExamples();
    Settings? current;

    Window? popup;
    bool closed;

    public MainWindow()
    {
        InitializeComponent();
        foreach (var band in Radio.Bands.Keys) BandOptions.Children.Add(new CheckBox { Content=band });
        foreach (var mode in Radio.Modes) ModeOptions.Children.Add(new CheckBox { Content=mode });
        SetupCards();
        OpenOptions.Click += async (_,_) => await Options(false);
        BandLimits.Click += async (_,_) => await Options(true);
        EditWatch.Click += async (_,_) =>
        {
            var dialog = new WatchEditor(WatchEntries.From(saved));
            var entries = await dialog.ShowDialog<WatchEntries?>(this);
            if (entries == null || closed) return;
            var previous = saved;
            saved = entries.Apply(saved);
            if (!Persist()) { saved=previous; return; }
            if (current?.Station.Demo != true) Start(saved);
        };
        ExpeditionAlerts.IsCheckedChanged += (_,_) =>
        {
            if (current == null || current.Options.Popups.Expeditions == ExpeditionAlerts.IsChecked) return;
            var rules = saved.Options.Popups with { Expeditions=ExpeditionAlerts.IsChecked == true };
            saved = saved with { Options=saved.Options with { Popups=rules } };
            current = current with { Options=saved.Options };
            Persist();
        };
        Configure.Click += (_,_) => Edit();
        Cancel.Click += (_,_) => Page(Dashboard);
        Demo.Click += (_,_) => Start(new Settings(Example,"",false) { Options=saved.Options });
        ExitDemo.Click += (_,_) =>
        {
            if (saved.Station.Valid()) Start(saved);
            else { current = null; timer.Stop(); Edit(); }
        };
        Apply.Click += (_,_) => Save();
        Back.Click += (_,_) => Page(Dashboard);
        ShowFeeds.Click += (_,_) => Page(Info);
        Notify.IsCheckedChanged += (_,_) =>
        {
            if (current == null || current.Station.Demo || current.Notifications == Notify.IsChecked) return;
            current = saved = saved with { Notifications = Notify.IsChecked == true };
            if (!saved.Notifications) popup?.Close();
            Persist();
        };
        Browse.Click += async (_,_) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new() { Title="Select WSJT-X ALL.TXT" });
            if (files.FirstOrDefault()?.TryGetLocalPath() is {} file) LogPath.Text = file;
        };
        timer.Tick += (_,_) => Refresh();
        Closed += (_,_) => { closed=true; live?.Stop(); timer.Stop(); popup?.Close(); };
        Opened += (_,_) =>
        {
            try
            {
                if (File.Exists(FileName) && JsonSerializer.Deserialize<Settings>(File.ReadAllText(FileName)) is { Station: { Demo:false } s, Path: not null } config && config.Options?.Valid() == true && config.Layout?.Valid() == true)
                {
                    saved = config.WithExamples();
                    ArrangeCards(saved.Layout);
                    if (s.Valid()) Start(saved);
                    else Edit();
                    return;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                ShowError("Saved settings could not be read.");
            }
            Edit();
        };
    }

    void Page(Control page)
    {
        Setup.IsVisible = page == Setup;
        Dashboard.IsVisible = page == Dashboard;
        Info.IsVisible = page == Info;
        Configure.IsVisible = page != Setup;
        ExitDemo.IsVisible = current?.Station.Demo == true && page != Setup;
    }

    static void SelectOptions(WrapPanel list, string[] chosen)
    {
        foreach (var item in list.Children.OfType<CheckBox>())
            item.IsChecked = chosen.Contains((string)item.Content!);
    }

    static string[] Selected(WrapPanel list) => list.Children.OfType<CheckBox>()
        .Where(c => c.IsChecked == true).Select(c => (string)c.Content!).ToArray();

    void Edit()
    {
        var s = saved.Station;
        Locator.Text = s.Grid;
        Callsign.Text = s.Call;

        Watchlist.Text = WatchEntries.From(saved).Format();
        LogPath.Text = saved.Path;
        SelectOptions(BandOptions,s.Bands);
        SelectOptions(ModeOptions,s.Modes);
        Station.Text = "Station settings";
        Cancel.IsVisible = current != null;
        Demo.IsVisible = current?.Station.Demo != true;
        Page(Setup);
    }

    void ShowError(string value)
    {
        Error.Text = value;
        Error.IsVisible = true;
    }

    void Save()
    {
        if (!WatchEntries.Parse(Watchlist.Text,out var entries,out var error))
        {
            ShowError(error);
            Watchlist.Focus();
            return;
        }
        var s = new Selection(Locator.Text?.Trim().ToUpperInvariant() ?? "", Callsign.Text?.Trim().ToUpperInvariant() ?? "",
            Selected(BandOptions),Selected(ModeOptions),entries.Watch,saved.Station.Dx,false);
        if (!s.Valid())
        {
            ShowError("Use a 4 or 6 character grid, valid calls or prefixes, up to 30 targets and at least one band and mode.");
            return;
        }
        saved = entries.Apply(saved) with { Station=s, Path=LogPath.Text?.Trim() ?? "" };
        if (Persist()) Start(saved);
    }

    bool Persist()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
            File.WriteAllText(FileName+".tmp",JsonSerializer.Serialize(saved));
            File.Move(FileName+".tmp",FileName,true);
            Error.IsVisible = false;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowError("Cannot write "+FileName);
            Edit();
            return false;
        }
    }

    async Task Options(bool bands)
    {
        var draft = saved;
        if (Setup.IsVisible && WatchEntries.Parse(Watchlist.Text,out var pending,out _))
            draft = pending.Apply(saved);
        var dialog = new OptionsWindow(draft,cached,bands);
        var result = await dialog.ShowDialog<(Preferences Options,bool Enabled,bool Reset)?>(this);
        if (result is not {} changes || closed) return;
        var previous = saved;
        saved = saved with { Options=changes.Options, Notifications=changes.Enabled,
            Layout=changes.Reset ? new CardLayout() : saved.Layout };
        if (!Persist()) { saved=previous; return; }
        if (changes.Reset) ArrangeCards(saved.Layout);
        if (Setup.IsVisible && !draft.Options.Rare.SequenceEqual(changes.Options.Rare))
            Watchlist.Text = new WatchEntries(draft.Station.Watch,changes.Options.Rare).Format();
        if (current?.Station.Demo == true)
        {
            current = current with { Options=saved.Options };
            ExpeditionAlerts.IsChecked = saved.Options.Popups.Expeditions;
        }
        if (current != null && !current.Station.Demo)
        {
            var page = Setup.IsVisible ? Setup : Info.IsVisible ? Info : (Control)Dashboard;
            Start(saved);
            Page(page);
        }
        else if (current?.Station.Demo == true)
        {
            current = current with { Options=saved.Options };
            Render(Radio.Analyze(current.Station,cached,DateTimeOffset.UtcNow,saved.Options),current.Station);
        }
    }

    void Subscribe(Settings config, DateTimeOffset now)
    {
        if (config.Station.Demo || !config.Options.Sources.Live) return;
        var targets = config.Options.Targets(config.Station,Expedition.ActiveCalls(cached,now));
        if (live != null && targets.SequenceEqual(subscriptions)) return;
        live?.Stop();
        subscriptions = targets;
        var session = live = new LiveWatch();
        _ = Task.Run(() => session.Listen(config.Station,targets,config.Options.Popups));
    }

    void Start(Settings settings)
    {
        live?.Stop();
        popup?.Close();
        live = null;
        current = settings;
        cached = [];
        scanError = null;
        nextScan = DateTimeOffset.MinValue;
        busy = false;
        generation++;
        Subscribe(settings,DateTimeOffset.UtcNow);
        if (settings.Station.Demo) notified.Clear();
        ExpeditionAlerts.IsChecked = settings.Options.Popups.Expeditions;
        Notify.IsChecked = settings.Notifications;
        Notify.IsEnabled = !settings.Station.Demo;
        Directions.SelectedIndex = 0;
        Page(Dashboard);
        Render(new Scan([],[],[],[],[],null,DateTimeOffset.UtcNow),settings.Station);
        Best.Text = "Checking reports…";
        Status.Text = "Connecting to sources…";
        timer.Stop();
        Refresh();
    }

    async void Refresh()
    {
        var run = generation;
        var config = current;
        if (config == null || busy || closed) return;
        busy = true;
        timer.Stop();
        try
        {
            var s = config.Station;
            if (DateTimeOffset.UtcNow >= nextScan)
            {
                var reports = await Task.Run(async () => s.Demo ? Samples.Create() :
                    await feeds.Read(s,config.Options.Sources.Log && config.Path.Length == 0 ? LogFile.Find() : config.Path,config.Options));
                if (closed || generation != run) return;
                cached = reports;
                nextScan = DateTimeOffset.UtcNow.AddMinutes(1);
            }
            Subscribe(config,DateTimeOffset.UtcNow);
            var input = live == null ? cached : [live.Snapshot(), ..cached];
            var data = await Task.Run(() => Radio.Analyze(s,input,DateTimeOffset.UtcNow,config.Options));
            if (closed || generation != run) return;
            scanError = null;
            Render(data,s);
            if (!s.Demo && IsEnabled) Alert(data);
        }
        catch (Exception e)
        {
            if (!closed && generation == run)
            {
                nextScan = DateTimeOffset.UtcNow.AddMinutes(1);
                scanError = "Scan failed · "+e.GetType().Name+". "+e.Message;
                Render(new Scan([],[],[],[],cached,null,DateTimeOffset.UtcNow),config.Station);
                Status.Text = "Scan failed. Retrying in one minute. "+e.Message;
            }
        }
        finally
        {
            if (!closed && generation == run && !config.Station.Demo)
            {
                busy = false;
                timer.Start();
            }
        }
    }

    static TextBlock Label(string text, int column, bool bold=false, string color="#233D4C")
    {
        var label = new TextBlock { Text=text, Foreground=Brush.Parse(color), VerticalAlignment=VerticalAlignment.Center,
            FontWeight=bold ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming=TextTrimming.CharacterEllipsis };
        Grid.SetColumn(label,column);
        return label;
    }

    static void BandRow(StackPanel parent,BandRank rank,bool top)
    {
        var row = new Grid { ColumnDefinitions=new("52,54,*,48,51,30"),Height=35 };
        row.Children.Add(Label(rank.Band,0,true,top ? "#007462" : "#233D4C"));
        row.Children.Add(Label(rank.Mode ?? "—",1));
        var track = new Grid { ColumnDefinitions=new("*,34") };
        Grid.SetColumn(track,2);
        track.Children.Add(new ProgressBar { Value=rank.Score, Height=7, VerticalAlignment=VerticalAlignment.Center,
            Background=Brush.Parse("#E5ECEF"),Foreground=Brush.Parse(top ? "#00987C" : "#5592AA") });
        track.Children.Add(Label(rank.Last == null ? "—" : $"{rank.Score:0}",1,true));
        track.Children[1].HorizontalAlignment=HorizontalAlignment.Right;
        row.Children.Add(track);
        var counts = new[] { rank.Nearby,rank.Beacons,rank.Personal };
        for (int i=0; i<counts.Length; i++)
        {
            var count = Label(counts[i]==0 ? "·" : counts[i].ToString(),i+3);
            count.HorizontalAlignment=HorizontalAlignment.Right;
            row.Children.Add(count);
        }
        ToolTip.SetTip(row,rank.Last == null ? "No recent evidence" :
            $"Latest {rank.Last:HH:mm} UTC   •   Farthest known path {rank.Far?.ToString("N0") ?? "?"} km");
        parent.Children.Add(row);
    }

    static string Details(PathReport report)
    {
        var p = report.Spot;
        var distance = report.PathKm is int km && !report.Dx && !report.VhfDistance ? $"   {km:N0} km" : "";
        return $"{p.Time:HH:mm}   {p.Mode}   {p.MHz:0.000##} MHz{distance}";
    }

    static void Reports(StackPanel panel,IEnumerable<PathReport> rows,string empty,bool alerts=false)
    {
        panel.Children.Clear();
        foreach (var p in rows.Take(100))
        {
            var row = new Grid { ColumnDefinitions=new("*,Auto"),Margin=new Thickness(0,6,0,6) };
            var title = new StackPanel { Spacing=2 };
            title.Children.Add(Label(p.Target ? p.Message : $"{p.Station}   ·   {p.Band}",0,true));
            title.Children.Add(Label(Details(p),0,false,"#526672"));
            row.Children.Add(title);
            if (alerts)
            {
                var cause = string.Join(" · ",new[] { p.Caption,p.Dx || p.VhfDistance ? p.DistanceReason : "" }.Where(x => x.Length>0));
                if (cause.Length > 0) title.Children.Add(Label(cause,0,false,"#006658"));
                title.Children.Add(Label(p.Observer,0,false,"#536877"));
            }
            var tag = alerts ? p.Tag : p.Spot.Source;
            row.Children.Add(Label(tag,1,true,alerts ? "#AC490E" : "#007462"));
            var spot = p.Spot;
            ToolTip.SetTip(row,$"{spot.Tx} → {spot.Rx}   /   {p.Direction}   /   {spot.Source}   {spot.Snr:+0;-0;0} dB");
            panel.Children.Add(row);
        }
        if (panel.Children.Count == 0)
            panel.Children.Add(new TextBlock { Text=empty,TextWrapping=TextWrapping.Wrap,Margin=new(0,12),Foreground=Brush.Parse("#536877") });
    }

    void Render(Scan data,Selection s)
    {
        Station.Text = (s.Demo ? "SAMPLE DATA     " : "") + s.Grid + "    "+s.Call;
        var first = data.Ranking.FirstOrDefault();
        var health = data.Sources.Select(f => f.HealthAt(data.Now)).OrderByDescending(h => h.Warning).ToList();
        var areaFeeds = health.Where(f => f.Name is "PSK grid" or "PSK live" or "WSPR").ToArray();
        bool regional = areaFeeds.Any(f => f.Usable);
        Lead.Text = areaFeeds.Length == 0 ? "REGIONAL FEEDS OFF" :
            !regional && areaFeeds.All(f => f.Warning) ? "REGIONAL FEEDS UNAVAILABLE" :
            !regional ? "NO RECENT AREA REPORTS" : first?.Nearby > 0 ? "BEST BAND NOW" :
            first?.Beacons > 0 ? "BEACON ACTIVITY" : "LIMITED REPORTS";
        Best.Text = first?.Last == null ? "Waiting for activity" : $"{first.Band}   /   {first.Mode}";
        Reason.Text = first?.Last == null ? "No qualifying paths in the last 30 minutes." :
            $"{first.Nearby} area calls   ·   {first.Beacons} WSPR   ·   {first.Personal} personal   ·   latest {first.Last:HH:mm} UTC";
        Weather.Text = data.Kp is double k ? $"Kp {k:0.0}  ·  {(k >= 5 ? "Disturbed" : "Below storm level")}" : "Kp unavailable";
        Ranking.Children.Clear();
        foreach (var band in data.Ranking) BandRow(Ranking,band,band == first && band.Last != null);
        AlertTitle.Text = $"Spot alerts   {data.Alerts.Count()}";
        Reports(Alerts,data.Alerts,"No recent matching spots. Change alert rules in Options.",true);
        Reports(Heard,data.Heard,"Waiting for local WSJT-X or PSK Reporter decodes.");
        Reports(Receivers,data.Receivers,s.Call == "" ? "Add your callsign in station settings." : "Waiting for a report of your signal.");
        ShowHealth(data,s,health);
        Method.Text = """
            Scores compare recent evidence across your selected bands. They are relative indicators, not predicted contact percentages. The primary area is your four-character Maidenhead square. A nearby transmitter or receiver must be within 180 km of your grid center. Distances use locator centers.

            Each remote call contributes its strongest observation per group and band. Weight halves every 12 minutes. Paths of 1,500 km or more (300 km on VHF/UHF) add 25%. Regional mode activity can earn 72 points, WSPR 20 and personal reports 8. Kp ≥ 5 reduces HF scores by 10%. WSPR alone shows beacon propagation. CW and voice need reports in those modes.

            PSK Reporter by Philip Gladstone provides snapshot data. DX Advisor sends at most one history query every five minutes, shared across the grid, your call and up to three watchlist targets. Tom Fanning M0LTE provides the live PSK Reporter stream. WSPR reports from PSK Reporter count even when WSPR.live is offline. Reverse Beacon Network via Carrier Wave checks your call on HF and 6m every three minutes. NOAA SWPC supplies planetary Kp. WSJT-X contributes local decodes. Report coverage depends on participating stations.

            HamDXMap supplies scheduled DXpedition calls. Recent spots matching those calls are tagged DXPED. US 1×1 calls are recognized by format. Exact calls are monitored worldwide over live MQTT. PSK history rotates through the first three exact watched or rare calls after grid and station. With five lookups each is refreshed about every 25 minutes. Prefixes match incoming spots.

            WSPR.live is checked every five minutes for the selected bands. NOAA is checked every ten minutes. The calendar refreshes daily. Retries honor longer service pauses.

            Distance alerts use the reported path in km. Options controls minimums by band and pop-up rules. A single 2m or 70cm spot can flag a distant path in either direction. Your distance settings affect alerts only. Coverage depends on reported receiver grids.
            """;
    }

    void ShowHealth(Scan data,Selection station,List<Health> health)
    {
        var problems = health.Where(h => h.Warning).ToArray();
        bool warn = problems.Length > 0 || scanError != null;
        var summary = station.Demo ? "Sample data" : health.Count == 0 ? "No active sources" :
            $"{health.Count(h => h.Usable)} of {health.Count} sources with usable data";
        if (problems.Length > 0)
        {
            summary += "   ·   "+string.Join(", ",problems.Take(3).Select(h => h.Name+": "+h.State));
            if (problems.Length > 3) summary += $" +{problems.Length-3} more";
        }
        Status.Text = $"{data.Now:HH:mm} UTC   ·   "+(scanError ?? summary);
        Status.Foreground = Brush.Parse(warn ? "#9A3F0F" : "#526672");
        ShowFeeds.Content = warn ? "Check sources…" : "Sources & scoring";
        Sources.Children.Clear();
        if (scanError != null)
            Sources.Children.Add(new TextBlock { Text=scanError, TextWrapping=TextWrapping.Wrap, Foreground=Brushes.DarkRed });
        foreach (var item in health)
        {
            var color = item.Warning ? "#A33713" : item.Usable ? "#006650" : "#526672";
            var row = new StackPanel { Spacing=4, Margin=new Thickness(12,9) };
            var title = new Grid { ColumnDefinitions=new("*,Auto") };
            title.Children.Add(Label(item.Name,0,true));
            title.Children.Add(Label(item.State,1,true,color));
            row.Children.Add(title);
            row.Children.Add(new TextBlock { Text=item.Times(data.Now), FontSize=12,
                Foreground=Brush.Parse("#455F70"), TextWrapping=TextWrapping.Wrap });
            if (item.Description.Length > 0)
                row.Children.Add(new TextBlock { Text=item.Description,Foreground=Brush.Parse(color),TextWrapping=TextWrapping.Wrap });
            Sources.Children.Add(new Border { Background=Brushes.White, CornerRadius=new CornerRadius(7), Child=row });
        }
        if (current is {} settings && !station.Demo)
        {
            var sources = settings.Options.Sources;
            var disabled = new List<string>();
            if (!sources.Live) disabled.Add("PSK live");
            if (!sources.Psk) disabled.Add("PSK snapshots");
            if (!sources.Calendar) disabled.Add("DXpeditions");
            if (!sources.Rbn) disabled.Add("RBN");
            if (!sources.Log) disabled.Add("WSJT-X");
            if (!sources.Wspr) disabled.Add("WSPR.live");
            if (!sources.Noaa) disabled.Add("NOAA");
            if (disabled.Count > 0)
                Sources.Children.Add(new TextBlock { Text="Off in Options: "+string.Join(", ",disabled), TextWrapping=TextWrapping.Wrap });
        }
    }

    void Alert(Scan data)
    {
        var config = current!;
        var rules = config.Options.Popups;
        if (Notify.IsChecked != true || rules.Quiet(data.Now.LocalDateTime.TimeOfDay)) return;
        foreach (var key in notified.Where(x => x.Value <= data.Now.AddMinutes(-rules.RepeatMinutes)).Select(x => x.Key).ToArray())
            notified.Remove(key);
        var fresh = data.Alerts.Where(p => p.Spot.Time >= data.Now.AddMinutes(-rules.MaxAgeMinutes) &&
            rules.AllowsReceiver(p,config.Station.Grid) && rules.Reason(p) != null &&
            notified.TryAdd($"{p.AlertCall}:{p.Band}:{p.Spot.Mode}",data.Now)).ToList();
        if (fresh.Count == 0) return;
        var first = fresh[0];
        popup?.Close();
        var toast = new Window
        {
            Title=first.Message, Width=410,Height=164,ShowActivated=rules.TakeFocus,ShowInTaskbar=false,
            Topmost=true,CanResize=false,WindowStartupLocation=WindowStartupLocation.Manual,
            Content=new StackPanel { Margin=new Thickness(12),Spacing=3,Children =
            {
                Label(first.Message,0,true),
                Label(Details(first),0),
                Label(rules.Reason(first)!,0,true,"#007462"),
                Label(first.Observer,0),
                Label($"{first.Direction}   ·   {first.Spot.Time:HH:mm} UTC" + (fresh.Count>1 ? $"   +{fresh.Count-1} more spots" : ""),0)
            }}
        };
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is {} screen)
            toast.Position = new PixelPoint(screen.WorkingArea.Right-(int)(436*screen.Scaling),screen.WorkingArea.Bottom-(int)(222*screen.Scaling));
        popup = toast;
        toast.KeyDown += (_,args) => { if (args.Key == Avalonia.Input.Key.Escape) toast.Close(); };
        toast.Show();
        if (rules.TakeFocus)
        {
            toast.Activate();
            toast.Focus();
        }
        DispatcherTimer.RunOnce(() => { if (toast.IsVisible) toast.Close(); },TimeSpan.FromSeconds(rules.DurationSeconds));
    }
}
