using Avalonia;
using Avalonia.Automation;
using Avalonia.Layout;
using Avalonia.Controls;
using Avalonia.Media;

namespace DXAdvisor;

sealed class ForecastPanel : StackPanel
{
    readonly TextBlock origin=new() { VerticalAlignment=Avalonia.Layout.VerticalAlignment.Center };
    readonly ComboBox destination=new() { ItemsSource=new[]{"Tokyo · PM95","New York · FN30","San Francisco · CM87","São Paulo · GG66","Sydney · QF56","Cape Town · JF96","London · IO91","Other grid"} };
    readonly TextBox grid=new() { Width=72,MaxLength=4,Watermark="Grid" };
    readonly Button predict=new() { Content="Check", Background=Brush.Parse("#00594F"), Foreground=Brushes.White,
        CornerRadius=new(6), FontWeight=FontWeight.SemiBold, Padding=new(16,6) };
    readonly TextBlock kicker=new() { FontSize=11, LetterSpacing=1.1, FontWeight=FontWeight.Bold, Foreground=Brush.Parse("#97E4D1") };
    readonly TextBlock headline=new() { FontSize=20, FontWeight=FontWeight.Bold, Foreground=Brushes.White, TextWrapping=TextWrapping.Wrap };
    readonly TextBlock explanation=new() { FontSize=13, Foreground=Brush.Parse("#DAEDF2"), TextWrapping=TextWrapping.Wrap };
    readonly Border advice=new() { Background=Brush.Parse("#103749"),CornerRadius=new(9),Padding=new(14,10),IsVisible=false };
    readonly TextBlock status=new() { TextWrapping=TextWrapping.Wrap,FontWeight=FontWeight.SemiBold };
    readonly StackPanel rows=new() { Spacing=3 };
    readonly Dictionary<string,(DateTime Start,Forecast Result)> cache=new();
    readonly TextBlock note=new() { TextWrapping=TextWrapping.Wrap,FontSize=12 };
    readonly StackPanel controls=new() { Orientation=Avalonia.Layout.Orientation.Horizontal,Spacing=6 };
    Settings? config;
    CancellationTokenSource? active;
    DateTime displayedHour;
    string displayedGrid="";

    public event Action<string>? SummaryChanged;

    public ForecastPanel()
    {
        Width=350;
        Spacing=9;
        origin.FontWeight=FontWeight.SemiBold;
        origin.Foreground=Brush.Parse("#345462");
        note.Foreground=Brush.Parse("#506977");
        advice.Child=new StackPanel { Spacing=3,Children={kicker,headline,explanation} };
        AutomationProperties.SetLiveSetting(advice,AutomationLiveSetting.Polite);
        status.IsVisible=false;
        AutomationProperties.SetName(destination,"Forecast destination");
        AutomationProperties.SetName(grid,"Destination grid, four characters");
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        controls.Children.Add(origin);
        controls.Children.Add(destination);
        controls.Children.Add(grid);
        controls.Children.Add(predict);
        Children.Add(controls);
        Children.Add(advice);
        Children.Add(status);
        Children.Add(rows);
        Children.Add(note);
        destination.SelectionChanged+=(_,_) =>
        {
            if (destination.SelectedIndex<0) return;
            bool custom=destination.SelectedIndex==destination.ItemCount-1;
            grid.IsVisible=custom;
            destination.Width=custom ? 118 : 196;
            Reset();
            if (custom) grid.Focus();
        };
        grid.TextChanged+=(_,_) =>
        {
            if (Target!=displayedGrid && active==null) Reset();
        };
        destination.SelectedIndex=0;
        predict.Click+=async (_,_)=>await CheckPath();
    }

    string Target => grid.IsVisible ? grid.Text?.Trim().ToUpperInvariant() ?? "" :
        ((string)destination.SelectedItem!)[^4..];
    static DateTime Hour { get { var now=DateTime.UtcNow; return now.Date.AddHours(now.Hour); } }
    public void Clear()
    {
        active?.Cancel();
        config=null;
        cache.Clear();
        Reset();
    }

    void Reset()
    {
        rows.Children.Clear();
        advice.IsVisible=false;
        rows.IsVisible=false;
        status.IsVisible=false;
        status.Text="";
        displayedGrid="";
        SummaryChanged?.Invoke("");
    }

    public void Prepare(Settings settings)
    {
        config=settings;
        origin.Text=settings.Station.Grid[..4]+" →";
        var source=settings.Options.Forecast.Source;
        controls.IsVisible=source!=ForecastSource.Off && !(settings.Station.Demo && source==ForecastSource.Server);
        note.Text=source switch
        {
            ForecastSource.Off=>"Enable forecasts in Options → Forecasts to compare FT8, CW and SSB for a destination.",
            ForecastSource.Local=>"Monthly forecast · Live activity may differ.",
            _ when settings.Station.Demo=>"Server forecasts are disabled in sample mode.",
            _=>"Check sends both grid centres, power, antenna and mode to "+new Uri(settings.Options.Forecast.Server).Host+"."
        };
        RefreshHour();
    }

    public void RefreshHour()
    {
        var now=Hour;
        if (displayedGrid!="" && now!=displayedHour)
        {
            if (config?.Options.Forecast.Source==ForecastSource.Local && TryCached(displayedGrid,now,out var cached))
            {
                ShowForecast(cached,Forecast.Supported(config.Station.Bands),config.Options.Forecast,now,displayedGrid);
                return;
            }
            Reset();
            status.IsVisible=true;
            status.Text="New UTC hour · Check again for the latest estimate.";
        }
    }

    bool TryCached(string target,DateTime now,out Forecast result)
    {
        int duration=config?.Options.Forecast.Source==ForecastSource.Local ? 6 : 1;
        if (cache.TryGetValue(target,out var entry) && Forecast.Covers(entry.Start,now,duration))
        {
            result=entry.Result;
            return true;
        }
        result=null!;
        return false;
    }

    async Task CheckPath()
    {
        if (active!=null || config==null || !controls.IsVisible) return;
        Reset();
        status.IsVisible=true;
        var station=config.Station;
        var target=Target;
        var options=config.Options.Forecast;
        var bands=Forecast.Supported(station.Bands);
        if (target.Length!=4 || Radio.Position(target)==null || target==station.Grid[..4])
        {
            status.Text="Enter a different four-character grid, such as PM95.";
            return;
        }
        if (bands.Length==0) { status.Text="Select an HF band from 80m to 10m in Station & Bands."; return; }
        using var request=new CancellationTokenSource();
        active=request;
        controls.IsEnabled=false;
        try
        {
            var now=Hour;
            if (!TryCached(target,now,out var result))
            {
                status.Text=options.Source==ForecastSource.Local ? "Calculating… You can close this panel." : "Checking server…";
                result=await Forecast.Run(options,station.Grid,target,bands,now,request.Token);
                if (request.IsCancellationRequested) return;
                if (cache.Count>=12) cache.Remove(cache.Keys.First());
                cache[target]=(now,result);
            }
            ShowForecast(result,bands,options,now,target);
            RefreshHour();
        }
        catch (Exception e)
        {
            if (request.IsCancellationRequested) return;
            AppLog.Current?.Write("Forecast unavailable · "+e.GetType().Name);
            status.Text="Forecast unavailable. Try again later.";
        }
        finally { active=null; controls.IsEnabled=true; }
    }

    void ShowForecast(Forecast result,string[] bands,ForecastOptions options,DateTime now,string target)
    {
        Reset();
        displayedHour=now;
        displayedGrid=target;
        var current=result.Cells.Where(c=>c.Hour==now.Hour).ToList();
        var modes=config!.Station.Modes;
        var best=result.Suggestion(now.Hour,modes);
        if (current.Count==0)
        {
            status.IsVisible=true;
            status.Text="No estimate for this hour.";
            return;
        }
        var later=result.BetterHour(now,modes);
        ShowAdvice(target,now,best,later);
        rows.IsVisible=true;
        var ratings=new StackPanel { Spacing=4 };
        var detailRows=new StackPanel { Spacing=3 };
        var antenna=options.Source==ForecastSource.Server ? "Isotropic" : new[]{"Dipole","Vertical","Isotropic"}[options.Antenna];
        var muf=result.Muf is double m ? $" · MUF ≈ {m:F1} MHz" : "";
        foreach (var band in bands)
        {
            var cells=Forecast.Modes.Select(mode=>current.FirstOrDefault(c=>c.Band==band && c.Mode==mode)).ToArray();
            Line(ratings,band,cells.Select(c=>c?.Rating ?? "—").ToArray());
            Line(detailRows,band,cells.Select(c=>c==null ? "—" : $"{c.Score}%"+(c.Snr is double s ? $" / {s:F0}" : "")).ToArray());
        }
        if (bands.Any(b=>current.Count(c=>c.Band==b)<Forecast.Modes.Length))
            ratings.Children.Add(new TextBlock { Text="—  No estimate",FontSize=12 });
        var comparison=BandTable(ratings,144);
        Control overview;
        if (current.All(c=>c.Score<30))
            overview=Disclosure($"Compare bands now · {now:HH} UTC",comparison);
        else
        {
            comparison.Children.Insert(0,new TextBlock { Text=$"Now · {now:HH} UTC",Foreground=Brush.Parse("#476272"),FontWeight=FontWeight.SemiBold,FontSize=12 });
            overview=comparison;
        }
        var details=BandTable(detailRows,118);
        details.Children.Insert(0,new TextBlock { Text=$"{antenna} · {options.Watts} W · Short path{muf}\n"+result.Details.Trim(),FontSize=12,TextWrapping=TextWrapping.Wrap });
        details.Children.Insert(1,new TextBlock { Text=options.Source==ForecastSource.Local
            ? "Reliability (%) / SNR (dB-Hz)" : "Server ratings (%)", FontWeight=FontWeight.SemiBold });
        var technical=Disclosure("Technical details",details);
        // Keep one scrollable set of band rows in the flyout at a time.
        technical.Expanded+=(_,_)=>overview.IsVisible=false;
        technical.Collapsed+=(_,_)=>overview.IsVisible=true;
        rows.Children.Add(overview);
        rows.Children.Add(technical);
    }

    static StackPanel BandTable(StackPanel body,int height)
    {
        var panel=new StackPanel { Spacing=4 };
        Line(panel,"Band",Forecast.Modes);
        panel.Children[0].Margin=new(0,0,8,0);
        panel.Children.Add(new ScrollViewer { MaxHeight=height,Padding=new(0,0,8,0),Content=body });
        return panel;
    }

    static Expander Disclosure(string title,Control content) => new()
    {
        Header=title,Content=content,Padding=new(5),HorizontalAlignment=HorizontalAlignment.Stretch,
        HorizontalContentAlignment=HorizontalAlignment.Stretch
    };

    void ShowAdvice(string target,DateTime now,ForecastCell? best,ForecastCell? later)
    {
        string summary;
        if (best==null)
        {
            kicker.Text=$"COMPARISON  ·  {now:HH} UTC";
            headline.Text="No matching mode";
            explanation.Text="No estimate for your selected modes. Compare FT8, CW and SSB below.";
            summary="Comparison only";
        }
        else if (best.Score<30 && later!=null)
        {
            kicker.Text=$"BETTER LATER  ·  {later.Rating.ToUpperInvariant()}";
            headline.Text=$"Try {later.Band} {later.Mode} at {later.Hour:00} UTC";
            explanation.Text=later.Hour<now.Hour ? "Difficult now. Try again tomorrow (UTC)." :
                "Conditions look difficult right now.";
            summary=$"{later.Band} {later.Mode} at {later.Hour:00} UTC";
        }
        else if (best.Score<30)
        {
            kicker.Text=$"YOUR MODES  ·  {now:HH} UTC";
            headline.Text="Difficult right now";
            explanation.Text="Check live spots for activity on this path.";
            summary=$"Difficult · {now:HH} UTC";
        }
        else
        {
            kicker.Text=$"TRY NOW  ·  {best.Rating.ToUpperInvariant()}";
            headline.Text=$"{best.Band} {best.Mode}";
            explanation.Text=later==null ? "Best forecast for your selected modes." :
                $"Better at {later.Hour:00} UTC · {later.Band} {later.Mode} looks good.";
            summary=$"{best.Band} {best.Mode} · {best.Rating} now";
        }
        AutomationProperties.SetName(advice,$"{target}, {kicker.Text}, {headline.Text}. {explanation.Text}");
        advice.IsVisible=true;
        var place=grid.IsVisible ? target : ((string)destination.SelectedItem!).Split(" · ")[0];
        SummaryChanged?.Invoke($"To {place} · {summary}");
    }

    static void Line(StackPanel panel,string title,string[] values)
    {
        var row=new Grid { ColumnDefinitions=new("54,*,*,*"),ColumnSpacing=4 };
        bool header=title=="Band";
        row.Children.Add(new TextBlock { Text=title,VerticalAlignment=VerticalAlignment.Center,
            FontWeight=FontWeight.SemiBold,Foreground=Brush.Parse(header ? "#506977" : "#16394A") });
        for (int i=0;i<values.Length;i++)
        {
            string value=values[i];
            var (ink,fill)=value switch
            {
                "Good"=>("#00594F","#D7F3E9"),
                "Possible"=>("#794700","#FFF0D0"),
                "Difficult"=>("#526978","#F0F4F6"),
                _=>("#3E5969","#FFFFFF")
            };
            var cell=new TextBlock { Text=value,TextAlignment=TextAlignment.Center,Foreground=Brush.Parse(ink),
                FontSize=12,FontWeight=header || value is "Good" or "Possible" ? FontWeight.SemiBold : FontWeight.Normal };
            if (!header)
                AutomationProperties.SetName(cell,$"{title}, {Forecast.Modes[i]}, {(value=="—" ? "no estimate" : value)}");
            var box=new Border { Child=cell,Background=Brush.Parse(fill),CornerRadius=new(5),Padding=new(0,header ? 0 : 4) };
            Grid.SetColumn(box,i+1);
            row.Children.Add(box);
        }
        panel.Children.Add(row);
    }
}
