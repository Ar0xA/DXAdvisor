using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace DXAdvisor;

sealed class HfPanel : StackPanel
{
    readonly int labelSize;
    const string Ink="#102F40", Muted="#506977";

    public HfPanel(bool compact=false)
    {
        Spacing=compact ? 0 : 8;
        labelSize=compact ? 12 : 14;
        MinWidth=216;
        expiryTimer.Tick += (_,_) => CheckExpiry();
        AutomationProperties.SetLiveSetting(this,AutomationLiveSetting.Polite);
    }

    TextBlock Label(string text,string color=Ink,bool bold=false) => new()
    {
        Text=text, Foreground=Brush.Parse(color), FontSize=labelSize, TextWrapping=TextWrapping.Wrap,
        FontWeight=bold ? FontWeight.SemiBold : FontWeight.Normal
    };

    static string Tone(string rating) => rating switch
    {
        "Good" => "#006653", "Fair" => "#825400", "Poor" => "#A0412A", _ => Muted
    };

    void Row(string band,string day,string night,bool header=false)
    {
        var row=new Grid { ColumnDefinitions=new("1.45*,*,*") };
        row.Children.Add(Label(band,header ? Muted : Ink,true));
        void Cell(int column,string text)
        {
            var cell=Label(text,Tone(text),true);
            if (!header)
            {
                var range=band.Replace("m–"," to ").Replace("m"," metres");
                var period=column==1 ? "day" : "night";
                AutomationProperties.SetName(cell,$"{range}, {period}, {(text=="—" ? "unavailable" : text)}");
            }
            cell.HorizontalAlignment=HorizontalAlignment.Center;
            Grid.SetColumn(cell,column);
            row.Children.Add(cell);
        }
        Cell(1,day);
        Cell(2,night);
        Children.Add(row);
    }

    DateTimeOffset? expires;
    readonly Avalonia.Threading.DispatcherTimer expiryTimer = new();
    public bool Expired => expires<=DateTimeOffset.UtcNow;

    void CheckExpiry()
    {
        expiryTimer.Stop();
        if (expires==null) return;
        var remaining = expires.Value-DateTimeOffset.UtcNow;
        if (remaining<=TimeSpan.Zero)
        {
            Children.Clear();
            Children.Add(Label("HF ratings expired",Muted));
            return;
        }
        expiryTimer.Interval=remaining;
        expiryTimer.Start();
    }

    public void Loading()
    {
        expires=null;
        expiryTimer.Stop();
        Children.Clear();
        Children.Add(Label("Checking HF conditions…",Muted));
    }

    public void ShowRatings(Feed? feed)
    {
        expires=null;
        expiryTimer.Stop();
        Children.Clear();
        HfRating[] ratings;
        string caption;
        if (feed==null)
        {
            ratings=[new("80m–40m","Fair","Good"),new("30m–20m","Good","Fair"),
                new("17m–15m","Good","Poor"),new("12m–10m","Fair","Poor")];
            caption="Sample · Global estimates";
        }
        else
        {
            if (!feed.HasOutlook(DateTimeOffset.UtcNow))
            {
                Children.Add(Label("No recent HF ratings",Ink,true));
                Children.Add(Label(feed.NextCheck is {} due && due>DateTimeOffset.UtcNow
                    ? $"Next check after {due:HH:mm} UTC" : "Try again later",Muted));
                return;
            }
            ratings=feed.Hf;
            expires=feed.Observed?.AddHours(6);
            caption=$"{(feed.Status=="OK" ? "Global" : "Cached")} · {feed.Name} · {feed.Observed:HH:mm} UTC";
        }
        Row("HF bands","Day","Night",true);
        foreach (var rating in ratings) Row(rating.Band,rating.Day,rating.Night);
        var note=Label(caption,Muted);
        note.FontSize=Math.Min(labelSize,13);
        Children.Add(note);
        CheckExpiry();
    }
}
