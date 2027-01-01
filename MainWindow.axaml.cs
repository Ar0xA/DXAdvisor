using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace DXAdvisor;

record Settings(Selection Station, string Path, bool Notifications)
{
    public Preferences Options { get; init; } = new();
    public string? SkippedVersion { get; init; }
    public bool WatchInitialized { get; init; }
    public Settings WithExamples()
    {
        if (WatchInitialized || Station.Watch is { Length:>0 } || Options.Rare.Length > 0)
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
    CancellationTokenSource monitoring = new();
    List<Feed> cached = [];
    DateTimeOffset nextScan;
    string? scanError;
    bool busy, collecting;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly NotificationQueue notifications = new();
    Settings saved = new Settings(Example with { Grid="", Call="", Watch=[], Demo=false },"",true).WithExamples();
    Settings? current;

    readonly PassiveToast popup = new();
    bool closed;
    string? availableVersion;
    readonly DispatcherTimer updateTimer = new() { Interval = TimeSpan.FromDays(1) };

    public MainWindow()
    {
        InitializeComponent();
        Title = "DX Advisor "+Updates.Installed;
        Alerts.ItemTemplate = new FuncDataTemplate<AlertRow>((item,_) =>
            item == null ? null : ReportRow(item.Report,item.Minutes));
        SetupCards();
        SetupWindowPlacement();
        RankBy.SelectionChanged += (_,_) => RenderBands();
        OpenOptions.Click += async (_,_) => await Options(false);
        EditWatch.Click += async (_,_) =>
        {
            var dialog = new WatchEditor(WatchEntries.From(saved));
            var entries = await dialog.ShowDialog<WatchEntries?>(this);
            if (entries == null || closed) return;
            var previous = saved;
            saved = entries.Apply(saved);
            if (!Persist()) { saved=previous; return; }
            ApplyMonitoringOptions();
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
            if (!saved.Notifications) { notifications.Clear(); popup.Dismiss(); }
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
        Closed += (_,_) => { closed=true; monitoring.Cancel(); updateTimer.Stop(); live?.Stop(); timer.Stop(); popup.Dismiss(); };
        Opened += async (_,_) =>
        {
            if (SettingsStore.Load(FileName,Example,out var recovered) is {} config)
            {
                saved = config;
                ArrangeCards(saved.Layout);
                if (recovered) ShowError("Restored settings from the previous backup.");
                if (saved.Station.Valid()) { Start(saved); return; }
            }
            else if (File.Exists(FileName)) ShowError("Saved settings could not be read.");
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
        var tag = await Updates.Check(saved.SkippedVersion,saved.Options.Sources.PublicDns);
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
            SettingsStore.Save(FileName,saved);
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
        ApplyMonitoringOptions();
    }

    void ApplyMonitoringOptions()
    {
        if (current == null) return;
        if (current.Station.Demo)
        {
            current = current with { Options=saved.Options };
            Render(Radio.Analyze(current.Station,cached,DateTimeOffset.UtcNow,saved.Options),current.Station);
            return;
        }
        if (current.Options.Sources != saved.Options.Sources)
        {
            var page = Info.IsVisible ? Info : (Control)Dashboard;
            Start(saved);
            Page(page);
        }
        else
        {
            if (current.Options.Popups.UseSystemNotifications != saved.Options.Popups.UseSystemNotifications) popup.Dismiss();
            current = saved;
            Notify.IsChecked = saved.Notifications;
            notifications.Clear();
            if (!saved.Notifications || saved.Options.Popups.Quiet(DateTime.Now.TimeOfDay)) popup.Dismiss();
            Subscribe(saved,DateTimeOffset.UtcNow,true);
            Refresh();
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
        session.Update(config.Station,targets,config.Options.Popups,config.Options.Sources.PublicDns);
        if (live == null)
        {
            live = session;
            _ = Task.Run(session.Listen);
        }
    }

    void Start(Settings settings)
    {
        monitoring.Cancel();
        monitoring = new();
        popup.Dismiss();
        // Keep live history and the calendar when editing targets. Rebuild grid topics even if calls did not change.
        if (!settings.Options.Sources.Calendar || current?.Station.Demo != false || settings.Station.Demo) cached = [];
        else cached = cached.Where(f => f.Calendar != null).ToList();
        current = settings;
        scanError = null;
        nextScan = DateTimeOffset.MinValue;
        busy = collecting = false;
        generation++;
        Subscribe(settings,DateTimeOffset.UtcNow,true);
        notifications.Clear(settings.Station.Demo);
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

    // Publish immutable snapshots on the UI thread. A slow endpoint must not pause MQTT analysis.
    async Task Collect(Settings config,int run,CancellationToken token)
    {
        collecting = true;
        var liveHealthy = live?.Healthy == true;
        var targets = subscriptions;
        void Publish(Feed feed) => Dispatcher.UIThread.Post(() =>
        {
            if (closed || run!=generation || !collecting) return;
            // The Kp provider can change names during failover, but occupies one slot.
            static bool WeatherFeed(string name) => name is "NOAA" or "NOAA 1-minute estimate" or "W5MMW";
            cached = [..cached.Where(f => f.Name!=feed.Name && !(WeatherFeed(feed.Name) && WeatherFeed(f.Name))),feed];
        });
        try
        {
            var reports = await Task.Run(() => feeds.Read(config.Station,
                config.Options.Sources.Log && config.Path.Length==0 ? LogFile.Find() : config.Path,
                config.Options,liveHealthy,targets,token,Publish),token);
            if (closed || run!=generation) return;
            cached = reports;
            scanError = null;
            nextScan = DateTimeOffset.UtcNow.AddMinutes(1);
            foreach (var report in reports)
                if (report.RetryKind != null && report.NextCheck is {} retry && retry < nextScan) nextScan=retry;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (closed || run!=generation) return;
            nextScan = DateTimeOffset.UtcNow.AddMinutes(1);
            scanError = "Collection failed · "+e.Message;
        }
        finally
        {
            if (!closed && run==generation)
            {
                collecting = false;
                Refresh();
            }
        }
    }

    async void Refresh()
    {
        var run = generation;
        var token = monitoring.Token;
        var config = current;
        if (config == null || busy || closed) return;
        busy = true;
        timer.Stop();
        try
        {
            var s = config.Station;
            if (s.Demo) cached = Samples.Create();
            else if (!collecting && DateTimeOffset.UtcNow >= nextScan)
                _ = Collect(config,run,token);
            Subscribe(config,DateTimeOffset.UtcNow);
            var input = live == null ? cached : [live.Snapshot(), ..cached];
            var data = await Task.Run(() => Radio.Analyze(s,input,DateTimeOffset.UtcNow,config.Options,token),token);
            if (closed || generation != run || config != current) return;
            Render(data,s);
            if (!s.Demo && IsEnabled) Alert(data);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (!closed && generation == run && config == current)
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
                if (config != current) Refresh();
                else timer.Start();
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

    static string Details(PathReport report,bool notification=false)
    {
        var p = report.Spot;
        var distance = report.PathKm is int km && !report.Dx && !report.VhfDistance ? $"   {report.Unit.Format(km)}" : "";
        var context = notification ? "UTC" : "  "+p.Mode;
        return $"{p.Time:HH:mm} {context}   {p.MHz:0.000##} MHz{distance}";
    }

    record AlertRow(PathReport Report,int Minutes);

    static Control ReportRow(PathReport p,int? minutes=null)
    {
        var row = new Grid { ColumnDefinitions=new("*,Auto"),Margin=new Thickness(0,6),ColumnSpacing=6 };
        var title = new StackPanel { Spacing=2 };
        title.Children.Add(Label(p.Target ? p.Message : $"{p.Station}   ·   {p.Band}",0,true));
        var details = Label(Details(p),0,false,"#526672");
        ToolTip.SetTip(details,details.Text);
        title.Children.Add(details);
        row.Children.Add(title);
        if (minutes is int age)
        {
            var cause = string.Join(" · ",new[] { p.Caption,p.Dx || p.VhfDistance ? p.DistanceReason : "" }.Where(x => x.Length>0));
            if (cause.Length > 0)
            {
                var caption = Label(cause,0,false,"#006658");
                ToolTip.SetTip(caption,cause);
                title.Children.Add(caption);
            }
            title.Children.Add(Label(p.Observer,0,false,"#536877"));
            var color = p.Tag switch
            {
                "RARE" => "#7642AC",
                "WATCH" => "#235DB0",
                "DXPED" => "#B04B0B",
                "POTA" => "#237538",
                "DX" or "DIST" => "#007462",
                _ => "#946200"
            };
            var status = new StackPanel { Spacing=3 };
            Grid.SetColumn(status,1);
            var tag = Label(p.Tag,0,true,color);
            tag.HorizontalAlignment = HorizontalAlignment.Right;
            var elapsed = Label(age == 0 ? "Just now" : $"{age} min ago",0,false,"#536877");
            elapsed.HorizontalAlignment = HorizontalAlignment.Right;
            elapsed.FontSize = 11;
            status.Children.Add(tag);
            status.Children.Add(elapsed);
            row.Children.Add(status);
        }
        else row.Children.Add(Label(p.Spot.Source,1,true,"#007462"));
        var spot = p.Spot;
        ToolTip.SetTip(row,$"{spot.Tx} → {spot.Rx}   /   {p.Direction}   /   {spot.Source}   {spot.Snr:+0;-0;0} dB");
        return row;
    }

    void RenderAlerts(Scan data)
    {
        // Keep the virtualized list and its scroll position across refreshes.
        var items = Alerts.Items;
        int index = 0;
        foreach (var report in data.Alerts)
        {
            var row = new AlertRow(report,Math.Max(0,(int)(data.Now-report.Spot.Time).TotalMinutes));
            if (index == items.Count) items.Add(row);
            else if (!row.Equals(items[index])) items[index] = row;
            index++;
        }
        while (items.Count > index) items.RemoveAt(items.Count-1);
        AlertTitle.Text = $"Spot alerts   {index}";
        NoAlerts.IsVisible = index == 0;
    }

    static void Reports(StackPanel panel,IEnumerable<PathReport> rows,string empty)
    {
        panel.Children.Clear();
        foreach (var p in rows.Take(100)) panel.Children.Add(ReportRow(p));
        if (panel.Children.Count == 0)
            panel.Children.Add(new TextBlock { Text=empty,TextWrapping=TextWrapping.Wrap,Margin=new(0,12),Foreground=Brush.Parse("#536877") });
    }

    void Render(Scan data,Selection s)
    {
        StationLabel.Text = s.Demo ? "SAMPLE DATA" : "YOUR STATION";
        Station.Text = s.Call == "" ? s.Grid : $"{s.Call}  ·  {s.Grid}";
        ToolTip.SetTip(Station,Station.Text);
        var health = data.Sources.Select(f => f.HealthAt(data.Now)).OrderByDescending(h => h.Warning).ToList();
        SetBandActivity(data,s,health);
        Weather.Text = data.Kp is double k ? $"Kp {k:0.0}  ·  {(k >= 5 ? "Disturbed" : "Below storm level")}" : "Kp unavailable";
        var kpSource = data.Sources.FirstOrDefault(f => f.CurrentKp(data.Now) != null);
        ToolTip.SetTip(Weather,kpSource == null ? "See Sources & scoring for Kp status" :
            $"{kpSource.Name} · {kpSource.Observed ?? kpSource.Checked:dd MMM HH:mm} UTC\n{kpSource.Detail}".Trim());
        RenderAlerts(data);
        Reports(Heard,data.Heard,"Waiting for local WSJT-X or PSK Reporter decodes.");
        Reports(Receivers,data.Receivers,s.Call == "" ? "Add your callsign in Station & Bands." : "Waiting for a report of your signal.");
        ShowHealth(data,s,health);
        Method.Text = """
            Scores compare recent evidence across your selected bands. They are relative indicators, not predicted contact percentages. The primary area is your four-character Maidenhead square. A nearby transmitter or receiver must be within 180 km of your grid center. Distances use locator centers.

            Overall scores combine modes, counting each remote call once per group per band. Mode cells count distinct regional and personal calls. Colours compare each mode with its own busiest band. Hover over a cell for sources and the latest report. Rank by a mode to sort by its call count, or by DX distance for the farthest known path. Hover over the score for the breakdown.

            Regional calls contribute up to 35 points on a square-root scale relative to the busiest selected band. DX reach adds up to 25 using the number and share of distant calls plus the 90th percentile distance. DX starts at 1,500 km on HF or 300 km at 50 MHz and above, independent of your alert settings. Geographic spread adds up to 15 for continents, Maidenhead fields and directions. Personal non-beacon reports and the 15-minute trend each add up to 10 points. WSPR contributes up to 5 points. Report weight halves every 12 minutes. Kp ≥ 5 reduces HF scores by 10%. WSPR alone shows beacon propagation. CW and voice need reports in those modes.

            PSK Reporter by Philip Gladstone provides snapshot data. DX Advisor sends at most one history query every five minutes, shared by your grid and station. When live reception is unavailable, exact calls share one additional turn in the rotation. Tom Fanning M0LTE provides the live PSK Reporter stream. WSPR reports from PSK Reporter count even when WSPR.live is offline. Reverse Beacon Network via Carrier Wave checks your call on HF and 6m every three minutes. Planetary Kp uses NOAA SWPC, with a one-minute estimate and W5MMW snapshot as backups. WSJT-X contributes local decodes. Report coverage depends on participating stations.

            DX Cluster reports come from G7VRD. Missing receiver grids can be matched to recent PSK Reporter receivers. A missing mode requires a mode in the comment or a matching POTA frequency.

            POTA lists active parks. Reception reports matching the activator, band and mode are tagged with the park reference. A POTA listing alone does not establish a receiver location or affect band scores.

            HamDXMap supplies scheduled DXpedition calls. Recent spots matching those calls are tagged DXPED. US 1×1 calls are recognized by format. Exact watchlist and rare calls use worldwide MQTT filters. DXpeditions use worldwide filters for Anywhere or Include worldwide DXpedition spots. Prefixes and optional possible special events are matched locally.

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

    void Alert(Scan data)
    {
        var config = current!;
        var rules = config.Options.Popups;
        if (Notify.IsChecked != true || rules.Quiet(data.Now.LocalDateTime.TimeOfDay))
        {
            notifications.Clear();
            return;
        }
        notifications.Update(data,rules,config.Station.Grid);
        ShowNextToast();
    }

    void ShowNextToast()
    {
        if (closed || !IsEnabled || current == null || current.Station.Demo || Notify.IsChecked != true ||
            popup.IsVisible) return;
        var rules = current.Options.Popups;
        var now = DateTimeOffset.UtcNow;
        if (rules.Quiet(now.LocalDateTime.TimeOfDay) || notifications.Next(now,rules) is not {} first) return;
        _ = popup.ShowNotification(this,InlineToast,rules,first.Message,
            $"{Details(first,true)}   ·   {first.Direction}",rules.Reason(first)!,first.Observer,ShowNextToast);
        notifications.Presented(now);
    }
}
