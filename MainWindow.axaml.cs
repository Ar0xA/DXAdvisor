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
    public string? SkippedVersion { get; init; }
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
    string? availableVersion;
    readonly DispatcherTimer updateTimer = new() { Interval = TimeSpan.FromDays(1) };

    public MainWindow()
    {
        InitializeComponent();
        Title = "DX Advisor "+Updates.Installed;
        SetupCards();
        OpenOptions.Click += async (_,_) => await Options(false);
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
        Configure.Click += async (_,_) => await EditStation();
        GetStarted.Click += async (_,_) => await EditStation();
        ExitDemo.Click += async (_,_) =>
        {
            if (saved.Station.Valid()) Start(saved);
            else await EditStation();
        };
        Back.Click += (_,_) => Page(Dashboard);
        ShowFeeds.Click += (_,_) => Page(Info);
        Notify.IsCheckedChanged += (_,_) =>
        {
            if (current == null || current.Station.Demo || current.Notifications == Notify.IsChecked) return;
            current = saved = saved with { Notifications = Notify.IsChecked == true };
            if (!saved.Notifications) DismissToast();
            Persist();
        };
        timer.Tick += (_,_) => Refresh();
        SkipUpdate.Click += (_,_) =>
        {
            if (availableVersion == null) return;
            var previous = saved;
            saved = saved with { SkippedVersion=availableVersion };
            if (!Persist()) { saved=previous; return; }
            UpdateNotice.IsVisible = false;
            availableVersion = null;
        };
        OpenUpdate.Click += async (_,_) =>
        {
            if (availableVersion == null) return;
            var page = Updates.ReleasePage(availableVersion);
            try
            {
                if (await Launcher.LaunchUriAsync(page)) return;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
            UpdateStatus.Text = "Open this page in your browser: "+page;
        };
        updateTimer.Tick += async (_,_) => await CheckUpdates();
        Closed += (_,_) => { closed=true; updateTimer.Stop(); live?.Stop(); timer.Stop(); DismissToast(); };
        Opened += async (_,_) =>
        {
            try
            {
                if (File.Exists(FileName) && JsonSerializer.Deserialize<Settings>(File.ReadAllText(FileName)) is { Station: { Demo:false } s, Path: not null } config && config.Options?.Valid() == true && config.Layout?.Valid() == true)
                {
                    saved = config.WithExamples();
                    ArrangeCards(saved.Layout);
                    if (s.Valid()) { Start(saved); return; }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                ShowError("Saved settings could not be read.");
            }
            Page(Welcome);
            await EditStation();
        };
        Opened += async (_,_) =>
        {
            updateTimer.Start();
            await CheckUpdates();
        };
    }

    async Task CheckUpdates()
    {
        var tag = await Updates.Check(saved.SkippedVersion);
        if (closed || tag == null || tag == saved.SkippedVersion) return;
        availableVersion = tag;
        UpdateStatus.Text = $"DX Advisor {tag} is available. You’re running {Updates.Installed}.";
        UpdateNotice.IsVisible = true;
    }

    void Page(Control page)
    {
        Welcome.IsVisible = page == Welcome;
        Dashboard.IsVisible = page == Dashboard;
        Info.IsVisible = page == Info;
        StationInfo.IsVisible = current != null;
        ExitDemo.IsVisible = current?.Station.Demo == true;
    }

    async Task EditStation()
    {
        var dialog = new StationWindow(saved,current?.Station.Demo,SaveStation);
        dialog.BandLimits.Click += async (_,_) => await Options(true,dialog);
        var result = await dialog.ShowDialog<bool?>(this);
        if (closed || result == null) return;
        Start(result.Value ? saved : new Settings(Example,"",false) { Options=saved.Options });
    }

    bool SaveStation(Selection station,string path)
    {
        var previous = saved;
        saved = saved with { Station=station with { Watch=saved.Station.Watch }, Path=path };
        if (Persist()) return true;
        saved = previous;
        return false;
    }

    void ShowError(string value)
    {
        Error.Text = value;
        Error.IsVisible = true;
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
            return false;
        }
    }

    async Task Options(bool bands, Window? owner=null)
    {
        var dialog = new OptionsWindow(saved,cached,bands);
        var result = await dialog.ShowDialog<(Preferences Options,string[] Watch,bool Enabled,bool Reset)?>(owner ?? this);
        if (result is not {} changes || closed) return;
        var previous = saved;
        saved = saved with { Station=saved.Station with { Watch=changes.Watch }, WatchInitialized=true,
            Options=changes.Options, Notifications=changes.Enabled,
            Layout=changes.Reset ? new CardLayout() : saved.Layout };
        if (!Persist()) { saved=previous; return; }
        if (changes.Reset) ArrangeCards(saved.Layout);
        if (current?.Station.Demo == true)
        {
            current = current with { Options=saved.Options };
            ExpeditionAlerts.IsChecked = saved.Options.Popups.Expeditions;
        }
        if (current != null && !current.Station.Demo)
        {
            var page = Info.IsVisible ? Info : (Control)Dashboard;
            Start(saved);
            Page(page);
        }
        else if (current?.Station.Demo == true)
        {
            current = current with { Options=saved.Options };
            Render(Radio.Analyze(current.Station,cached,DateTimeOffset.UtcNow,saved.Options),current.Station);
        }
    }

    void Subscribe(Settings config, DateTimeOffset now, bool refreshFilters=false)
    {
        var targets = config.Options.Targets(config.Station,Expedition.ActiveCalls(cached,now));
        if (!refreshFilters && targets.SequenceEqual(subscriptions)) return;
        subscriptions = targets;
        if (config.Station.Demo || !config.Options.Sources.Live)
        {
            live?.Stop();
            live = null;
            return;
        }
        var session = live ?? new LiveWatch();
        session.Update(config.Station,targets,config.Options.Popups);
        if (live == null)
        {
            live = session;
            _ = Task.Run(session.Listen);
        }
    }

    void Start(Settings settings)
    {
        DismissToast();
        // Keep live history and the calendar when editing targets. Rebuild grid topics even if calls did not change.
        if (!settings.Options.Sources.Calendar || current?.Station.Demo != false || settings.Station.Demo) cached = [];
        else cached = cached.Where(f => f.Calendar != null).ToList();
        current = settings;
        scanError = null;
        nextScan = DateTimeOffset.MinValue;
        busy = false;
        generation++;
        Subscribe(settings,DateTimeOffset.UtcNow,true);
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
                var liveHealthy = live?.Healthy == true;
                var targets = subscriptions;
                var reports = await Task.Run(async () => s.Demo ? Samples.Create() :
                    await feeds.Read(s,config.Options.Sources.Log && config.Path.Length == 0 ? LogFile.Find() : config.Path,config.Options,liveHealthy,targets));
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

    void BandRow(StackPanel parent,BandRank rank,bool top)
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
            $"{rank.Evidence} · {rank.Last:HH:mm} UTC\nFarthest known path {saved.Options.Unit.Format(rank.Far)}");
        parent.Children.Add(row);
    }

    static string Details(PathReport report,bool notification=false)
    {
        var p = report.Spot;
        var distance = report.PathKm is int km && !report.Dx && !report.VhfDistance ? $"   {report.Unit.Format(km)}" : "";
        var context = notification ? "UTC" : "  "+p.Mode;
        return $"{p.Time:HH:mm} {context}   {p.MHz:0.000##} MHz{distance}";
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
                if (cause.Length > 0)
                {
                    var caption = Label(cause,0,false,"#006658");
                    ToolTip.SetTip(caption,cause);
                    title.Children.Add(caption);
                }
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
        StationLabel.Text = s.Demo ? "SAMPLE DATA" : "YOUR STATION";
        Station.Text = s.Call == "" ? s.Grid : $"{s.Call}  ·  {s.Grid}";
        ToolTip.SetTip(Station,Station.Text);
        var first = data.Ranking.FirstOrDefault();
        var health = data.Sources.Select(f => f.HealthAt(data.Now)).OrderByDescending(h => h.Warning).ToList();
        var areaFeeds = health.Where(f => f.Name is "PSK grid" or "PSK live" or "WSPR").ToArray();
        bool regional = areaFeeds.Any(f => f.Usable);
        Lead.Text = areaFeeds.Length == 0 ? "REGIONAL FEEDS OFF" :
            !regional && areaFeeds.All(f => f.Warning) ? "REGIONAL FEEDS UNAVAILABLE" :
            !regional ? "NO RECENT AREA REPORTS" : first?.Nearby > 0 ? "BEST BAND NOW" :
            first?.Mode == "WSPR" ? "BEACON ACTIVITY" : "LIMITED REPORTS";
        Best.Text = first?.Last == null ? "Waiting for activity" : $"{first.Band}   /   {first.Mode}";
        Reason.Text = first?.Last == null ? "No qualifying paths in the last 30 minutes." :
            $"{first.Nearby} area calls   ·   {first.Beacons} WSPR   ·   {first.Personal} personal   ·   latest {first.Last:HH:mm} UTC";
        Weather.Text = data.Kp is double k ? $"Kp {k:0.0}  ·  {(k >= 5 ? "Disturbed" : "Below storm level")}" : "Kp unavailable";
        var kpSource = data.Sources.FirstOrDefault(f => f.CurrentKp(data.Now) != null);
        ToolTip.SetTip(Weather,kpSource == null ? "See Sources & scoring for Kp status" :
            $"{kpSource.Name} · {kpSource.Observed ?? kpSource.Checked:dd MMM HH:mm} UTC\n{kpSource.Detail}".Trim());
        Ranking.Children.Clear();
        foreach (var band in data.Ranking) BandRow(Ranking,band,band == first && band.Last != null);
        AlertTitle.Text = $"Spot alerts   {data.Alerts.Count()}";
        Reports(Alerts,data.Alerts,"No recent matching spots. Change alert rules in Options.",true);
        Reports(Heard,data.Heard,"Waiting for local WSJT-X or PSK Reporter decodes.");
        Reports(Receivers,data.Receivers,s.Call == "" ? "Add your callsign in Station & Bands." : "Waiting for a report of your signal.");
        ShowHealth(data,s,health);
        Method.Text = """
            Scores compare recent evidence across your selected bands. They are relative indicators, not predicted contact percentages. The primary area is your four-character Maidenhead square. A nearby transmitter or receiver must be within 180 km of your grid center. Distances use locator centers.

            Each row ranks one band and mode. Each remote call contributes its strongest observation per group in that row. Regional WSPR counts apply to the whole band. Hover over a row for its sources and latest report. Weight halves every 12 minutes. Paths of 1,500 km or more (300 km on VHF/UHF) add 25%. Regional mode activity can earn 72 points, WSPR 20 and personal reports 8. Kp ≥ 5 reduces HF scores by 10%. WSPR alone shows beacon propagation. CW and voice need reports in those modes.

            PSK Reporter by Philip Gladstone provides snapshot data. DX Advisor sends at most one history query every five minutes, shared by your grid and station. When live reception is unavailable, exact calls share one additional turn in the rotation. Tom Fanning M0LTE provides the live PSK Reporter stream. WSPR reports from PSK Reporter count even when WSPR.live is offline. Reverse Beacon Network via Carrier Wave checks your call on HF and 6m every three minutes. Planetary Kp uses NOAA SWPC, with a one-minute estimate and W5MMW snapshot as backups. WSJT-X contributes local decodes. Report coverage depends on participating stations.

            DX Cluster reports come from G7VRD. Missing receiver grids can be matched to recent PSK Reporter receivers. A missing mode requires a mode in the comment or a matching POTA frequency.

            POTA lists active parks. Reception reports matching the activator, band and mode are tagged with the park reference. A POTA listing alone does not establish a receiver location or affect band scores.

            HamDXMap supplies scheduled DXpedition calls. Recent spots matching those calls are tagged DXPED. US 1×1 calls are recognized by format. Exact watchlist and rare calls use worldwide MQTT filters. DXpeditions use worldwide filters only for Anywhere or Always show. Prefixes and optional possible special events are matched locally.

            WSPR.live is checked every five minutes for the selected bands. NOAA is checked every ten minutes. The calendar refreshes daily. Retries honor longer service pauses.

            Choose kilometers or miles and set minimum path lengths by band in Options → Distances. A single 2m or 70cm spot can flag a distant path in either direction. Your distance settings affect alerts only. Coverage depends on reported receiver grids.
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
            if (!sources.Cluster) disabled.Add("DX Cluster");
            if (!sources.Pota) disabled.Add("POTA");
            if (!sources.Calendar) disabled.Add("DXpeditions");
            if (!sources.Rbn) disabled.Add("RBN");
            if (!sources.Log) disabled.Add("WSJT-X");
            if (!sources.Wspr) disabled.Add("WSPR.live");
            if (!sources.Noaa) disabled.Add("Planetary Kp");
            if (disabled.Count > 0)
                Sources.Children.Add(new TextBlock { Text="Off in Options: "+string.Join(", ",disabled), TextWrapping=TextWrapping.Wrap });
        }
    }

    void DismissToast()
    {
        popup?.Close();
        popup = null;
        InlineToast.IsVisible = false;
        InlineToast.Child = null;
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
        DismissToast();
        var title = Label(first.Message,0,true);
        title.FontSize = 15;
        var reason = Label(rules.Reason(first)!,0,true,"#007462");
        reason.TextWrapping = TextWrapping.Wrap;
        reason.MaxLines = 2;
        var more = fresh.Count > 1 ? $"   +{fresh.Count-1} more spots" : "";
        var details = Label($"{Details(first,true)}   ·   {first.Direction}{more}",0);
        details.TextWrapping = TextWrapping.Wrap;
        var content = new StackPanel { Margin=new Thickness(12,9),Spacing=3,Children =
        {
            title,
            details,
            reason,
            Label(first.Observer,0,false,"#526672")
        }};
        var toast = new Window
        {
            Title=first.Message,FontSize=13,ShowActivated=false,ShowInTaskbar=false,
            Focusable=false,IsHitTestVisible=false,SystemDecorations=SystemDecorations.None,
            Topmost=true,CanResize=false,WindowStartupLocation=WindowStartupLocation.Manual,
            Content=content
        };
        // Measure before mapping so the lower edge stays anchored even when a label wraps.
        content.Measure(new Size(380,double.PositiveInfinity));
        toast.Width = Math.Clamp(Math.Ceiling(content.DesiredSize.Width),300,380);
        toast.Height = Math.Ceiling(content.DesiredSize.Height);
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is {} screen)
            toast.Position = new PixelPoint(screen.WorkingArea.Right-(int)((toast.Width+16)*screen.Scaling),
                screen.WorkingArea.Bottom-(int)((toast.Height+16)*screen.Scaling));
        if (PassiveToast.Prepare(toast))
        {
            popup = toast;
            toast.Show();
        }
        else
        {
            toast.Content = null;
            toast.Close();
            InlineToast.Child = content;
            InlineToast.IsVisible = true;
        }
        DispatcherTimer.RunOnce(() =>
        {
            if (popup == toast || InlineToast.Child == content) DismissToast();
        },TimeSpan.FromSeconds(rules.DurationSeconds));
    }
}
