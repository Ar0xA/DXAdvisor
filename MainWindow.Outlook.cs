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

    void SetupOutlook()
    {
        InlineHf.Child = pinned;
        var panel = new HfPanel();
        var hint = new TextBlock { FontSize=12, Foreground=Brush.Parse("#506977") };
        outlookMenu.Content = new StackPanel { Spacing=10, Children={panel,pin,hint} };
        outlookMenu.Opening += async (_,_) =>
        {
            if (current == null) return;
            pin.Content = saved.PinHf ? "Unpin HF outlook" : "Pin to dashboard";
            hint.Text = Bounds.Width < 1000 ? "Shows inline at 1000 px or wider.\nRefreshes while visible." :
                "Refreshes while visible.";
            panel.Loading();
            await LoadOutlook(panel);
        };
        outlookMenu.Closed += (_,_) => { if (loadingPanel==panel) CancelOutlook(); };
        pin.Click += (_,_) => TogglePin();
        HfOutlook.Click += (_,_) =>
        {
            if (InlineHf.IsVisible) TogglePin();
            else outlookMenu.ShowAt(HfOutlook);
        };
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
        HfOutlook.IsVisible = current.Station.Demo || current.Options.Sources.Noaa;
        bool inline = saved.PinHf && HfOutlook.IsVisible && Bounds.Width >= 1000;
        if (inline != InlineHf.IsVisible)
        {
            outlookMenu.Hide();
            InlineHf.IsVisible = inline;
            HfOutlook.Content = inline ? "Unpin HF" : "HF outlook  ▾";
        }
        if (!Dashboard.IsVisible || WindowState==WindowState.Minimized || !HfOutlook.IsVisible)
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
        if (DateTimeOffset.UtcNow < nextOutlook) return;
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
