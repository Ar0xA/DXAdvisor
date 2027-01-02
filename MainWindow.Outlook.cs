using Avalonia.Controls;
using Avalonia.Media;

namespace DXAdvisor;

public partial class MainWindow
{
    readonly HfPanel pinned = new(compact:true);
    readonly Flyout outlookMenu = new();
    readonly Button pin = new();
    DateTimeOffset nextOutlook;
    CancellationTokenSource? activeOutlook;
    HfPanel? loadingPanel;

    void CancelOutlook()
    {
        if (loadingPanel==pinned) nextOutlook=default;
        activeOutlook?.Cancel();
    }

    readonly ForecastPanel forecasts=new();

    void ClearForecasts()
    {
        outlookMenu.Hide();
        forecasts.Clear();
    }

    void SetupOutlook()
    {
        InlineHf.Child = pinned;
        var panel = new HfPanel();
        var hint = new TextBlock { FontSize=12, Foreground=Brush.Parse("#506977") };
        var conditions=new TabItem { FontSize=16,FontWeight=FontWeight.SemiBold,Header="Conditions",Content=new StackPanel { Spacing=10,Children={panel,pin,hint} } };
        var path=new TabItem { FontSize=16,FontWeight=FontWeight.SemiBold,Header="What can I work?",Content=forecasts };
        var tabs=new TabControl { Background=Brushes.White,Items={conditions,path} };
        outlookMenu.Content=tabs;
        bool loaded=false,openPath=false;
        forecasts.SummaryChanged+=summary=>
        {
            PathSummary.Text=summary;
            PathSummary.IsVisible=summary.Length>0 && OpenForecast.IsVisible;
        };
        void LoadConditions()
        {
            if (loaded || tabs.SelectedItem!=conditions || !conditions.IsVisible) return;
            loaded=true;
            panel.Loading();
            _=LoadOutlook(panel);
        }
        tabs.SelectionChanged+=(_,_)=> { if (outlookMenu.IsOpen) LoadConditions(); };
        outlookMenu.Opening += (_,_) =>
        {
            if (current == null) return;
            loaded=false;
            forecasts.Prepare(current);
            conditions.IsVisible=current.Station.Demo || current.Options.Sources.Noaa;
            tabs.SelectedItem=openPath || !conditions.IsVisible ? path : conditions;
            pin.Content = saved.PinHf ? "Unpin HF outlook" : "Pin to dashboard";
            hint.Text = Bounds.Width < 1000 ? "Shows inline at 1000 px or wider.\nRefreshes while visible." :
                "Refreshes while visible.";
            LoadConditions();
        };
        outlookMenu.Closed += (_,_) => { if (loadingPanel==panel) CancelOutlook(); };
        pin.Click += (_,_) => TogglePin();
        HfOutlook.Click += (_,_) => { openPath=false; outlookMenu.ShowAt(HfOutlook); };
        OpenForecast.Click += (_,_) => { openPath=true; outlookMenu.ShowAt(OpenForecast); };
        SizeChanged += (_,_) => UpdateOutlook();
    }

    void TogglePin()
    {
        outlookMenu.Hide();
        var previous = saved;
        saved = saved with { PinHf=!saved.PinHf };
        if (!Persist()) { saved=previous; return; }
        nextOutlook = default;
        UpdateOutlook();
    }

    void UpdateOutlook()
    {
        if (current == null) return;
        forecasts.RefreshHour();
        bool conditions=current.Station.Demo || current.Options.Sources.Noaa;
        HfOutlook.IsVisible = conditions;
        OpenForecast.IsVisible = current.Options.Forecast.Source!=ForecastSource.Off;
        bool inline = saved.PinHf && conditions && Bounds.Width >= 1000;
        if (inline != InlineHf.IsVisible)
        {
            outlookMenu.Hide();
            InlineHf.IsVisible = inline;
            HfOutlook.Content = "HF outlook  ▾";
        }
        if (!Dashboard.IsVisible || WindowState==WindowState.Minimized || (!conditions && !OpenForecast.IsVisible))
        {
            outlookMenu.Hide();
            CancelOutlook();
            return;
        }
        if (!inline)
        {
            if (loadingPanel==pinned) CancelOutlook();
            return;
        }
        if (loadingPanel!=null || DateTimeOffset.UtcNow < nextOutlook) return;
        if (nextOutlook==default || pinned.Expired) pinned.Loading();
        nextOutlook = DateTimeOffset.MaxValue;
        _ = LoadOutlook(pinned);
    }

    async Task LoadOutlook(HfPanel panel)
    {
        activeOutlook?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(monitoring.Token);
        activeOutlook = request;
        loadingPanel = panel;
        var token = request.Token;
        try
        {
            var feed = current!.Station.Demo ? null : await feeds.ReadOutlook(token,current.Options.Sources.PublicDns);
            if (token.IsCancellationRequested) return;
            panel.ShowRatings(feed);
            if (panel!=pinned || feed==null) return;
            var now = DateTimeOffset.UtcNow;
            nextOutlook = feed.NextCheck > now ? feed.NextCheck.Value : now.AddMinutes(1);
            if (feed.HasOutlook(now) && feed.Observed?.AddHours(6) is {} expiry && expiry<nextOutlook)
                nextOutlook = expiry;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            AppLog.Current?.Error("HF outlook failed",e);
            if (token.IsCancellationRequested) return;
            if (panel==pinned) nextOutlook = DateTimeOffset.UtcNow.AddMinutes(1);
            panel.ShowRatings(new Feed("W5MMW",default,[],"Unavailable"));
        }
        finally
        {
            if (activeOutlook==request)
            {
                activeOutlook=null;
                loadingPanel=null;
            }
        }
    }
}
