using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Automation;
using Avalonia.Media;

namespace DXAdvisor;

public partial class MainWindow
{
    BandRank[] bandRanks = [];
    string[] modeColumns = [];
    string emptyBandLabel = "";
    bool checkingRegion;
    string[] renderedColumns = [];
    string? renderedOrder;
    Dictionary<string,int> renderedPeaks = [];
    record BandRow(BandRank Rank,bool Top,DistanceUnit Unit,ProgressBar? Bar,TextBlock? Score);

    void SetBandActivity(Scan data,Selection station,List<Health> health)
    {
        var rules = saved.Options.Popups;
        var (label,scope) = rules.Scope switch
        {
            ReceiverScope.MyGrid => ("Own", $"My own grid · {station.Grid[..4]}"),
            ReceiverScope.Nearby => ("Nearby", $"Nearby · {saved.Options.Unit.Format(rules.RadiusKm)}"),
            _ => ("Any", "Anywhere")
        };
        ReceiverScopeLabel.Text = $" [{label}]";
        ToolTip.SetTip(BandHeading,$"Who heard the station? {scope}\nChange under Options → Filters.\nBand scores use regional and personal reports.");
        bandRanks = data.Ranking.ToArray();
        rankedAt=data.Now;
        history.Record(rankedAt,bandRanks);
        partialHistory=data.Sources.Any(f=>f.Incomplete);
        var area = health.Where(f => f.Name is "PSK grid" or "PSK live" or "WSPR" or "RBN sample"
            or "HamQTH RBN" or "HamQTH Cluster" or "DX Cluster").ToArray();
        regionalOutage=area.Any(f=>f.Warning && (f.Name is "PSK grid" or "PSK live" ||
            f.Name=="WSPR" && station.Modes.Contains("WSPR") ||
            f.Name.Contains("RBN") && station.Modes.Contains("CW") ||
            f.Name.Contains("Cluster") && station.Modes.Contains("SSB")));
        checkingRegion = area.Any(f => f.State is "Checking" or "Connecting");
        emptyBandLabel = area.Length == 0 ? "REGIONAL FEEDS OFF" :
            checkingRegion ? "CHECKING REGIONAL FEEDS" :
            area.All(f => f.Warning) ? "REGIONAL FEEDS UNAVAILABLE" : "NO RECENT AREA REPORTS";
        var columns = station.Modes.Distinct().ToArray();
        if (!modeColumns.SequenceEqual(columns))
        {
            var previous = RankBy.SelectedItem as string;
            modeColumns = columns;
            string[] choices = [BandRank.Overall,..columns,BandRank.Distance];
            RankBy.ItemsSource = choices;
            RankBy.SelectedItem = choices.Contains(previous) ? previous : BandRank.Overall;
        }
        RenderBands();
    }

    string ScoreDetails(BandRank rank)
    {
        var b = rank.Breakdown;
        var weights=saved.Options.Scoring.Effective().Points();
        var unit = saved.Options.Unit;
        var trend = b.Change == BandTrend.Unknown ? "insufficient history" : b.Change.ToString();
        var penalty = b.Disturbed ? " · Kp adjustment −10%" : "";
        return $"{rank.Band} · Overall {rank.Score:0.0}/100{penalty}\n"+
            $"Regional activity   {b.Activity:0.0}/{weights[0]:0.#} · {rank.Nearby} unique calls\n"+
            $"DX reach   {b.Reach:0.0}/{weights[1]:0.#} · {b.DxCalls} DX of {b.Located} located calls\n"+
            $"Spread   {b.Diversity:0.0}/{weights[2]:0.#} · Continents: {b.Continents} · Fields: {b.Fields} · Sectors: {b.Directions}\n"+
            $"Personal   {b.Personal:0.0}/{weights[3]:0.#} · Calls: {rank.Personal}\n"+
            $"WSPR   {b.Beacons:0.0}/{weights[4]:0.#} · Beacon calls: {rank.Beacons}\n"+
            $"Trend   {b.Trend:0.0}/{weights[5]:0.#} · {trend} · {b.Previous} → {b.Recent} calls per 15 min\n"+
            $"Reach (90th): {unit.Format(b.ReachKm)} · Farthest: {unit.Format(rank.Far)}\nLatest report: {rank.Last:HH:mm} UTC";
    }

    void RenderBands()
    {
        if (RankBy.SelectedItem is not string by) return;
        var ranks = BandRank.Sort(bandRanks,by);
        var first = ranks.FirstOrDefault();
        var overall = by == BandRank.Overall;
        var distance = by == BandRank.Distance;
        var active = first != null && first.RankValue(by) > 0;
        Lead.Text = !overall ? distance ? "LONGEST DX PATH" : $"MOST ACTIVE · {by}" :
            !active ? emptyBandLabel : first!.Nearby > 0 ? "BEST BAND NOW" :
            first.Beacons > 0 ? "BEACON ACTIVITY" : "LIMITED REPORTS";
        ModeSummary.IsVisible = active && modeColumns.Any(m => first!.Calls(m)>0);
        if (active && first != null)
        {
            var summary = overall ? first.Score switch { >=60 => "Strong activity", >=30 => "Moderate activity", _ => "Limited activity" } :
                distance ? saved.Options.Unit.Format(first.Far) : $"{first.Calls(by)} {by} {(first.Calls(by) == 1 ? "call" : "calls")}";
            var b = first.Breakdown;
            var arrow = overall && b.Change != BandTrend.Unknown ? "  "+b.Arrow : "";
            Best.Text = $"{first.Band}  ·  {summary}{arrow}";
            ModeSummary.Text = string.Join("   ·   ",modeColumns.Where(m => first.Calls(m)>0).Select(m => $"{m}: {first.Calls(m)}"));
            ToolTip.SetTip(ModeSummary,ModeSummary.Text);
            var last = overall || distance ? first.Last : first.Modes[by].Last;
            Reason.Text = overall && b.Located > 0
                ? $"{b.Continents} {(b.Continents==1 ? "continent" : "continents")}  ·  {b.DxCalls} DX {(b.DxCalls==1 ? "call" : "calls")}  ·  {saved.Options.Unit.Format(b.ReachKm)} reach"
                : overall || distance ? $"{first.Nearby} area calls   ·   {first.Personal} personal   ·   latest {last:HH:mm} UTC"
                : $"{first.Modes[by].Personal} personal   ·   latest {by} report {last:HH:mm} UTC";
        }
        else
        {
            Best.Text = overall ? "Waiting for activity" : distance ? "No known paths" : $"No {by} activity";
            Reason.Text = checkingRegion ? "Waiting for regional reports…" : "No qualifying paths in the last 30 minutes.";
        }

        leader=active ? first : null;
        WhyBand.IsVisible=active;
        var scoring=saved.Options.Scoring;
        if (active && overall && first!=null)
        {
            var caution=Recommendation.Caution(first,rankedAt,partialHistory,regionalOutage);
            if (caution!="") Lead.Text="LIMITED DATA";
            ToolTip.SetTip(Lead,caution=="" ? null : caution);
            if (scoring.Profile!=ScoreProfile.Balanced) Lead.Text+="  ·  "+Scoring.Label(scoring.Profile).ToUpperInvariant();
        }
        else ToolTip.SetTip(Lead,null);
        if (scoring.ExcludeTx && active) Lead.Text+="  ·  TX EXCLUDED";
        Lead.TextWrapping=TextWrapping.Wrap;
        ToolTip.SetTip(Best,active && first != null ? ScoreDetails(first) : null);
        var peaks = modeColumns.ToDictionary(m => m,m => ranks.Select(r => r.Calls(m)).DefaultIfEmpty().Max());
        var columnWidths = modeColumns.Select(m => m.Length > 4 ? 60 : 44).ToArray();
        BandTable.MinWidth = 46+78+26+columnWidths.Sum()+40+14;
        var widths = "46,*,26,"+string.Join(",",columnWidths)+",40";
        bool newHeader = renderedOrder != by || !renderedColumns.SequenceEqual(modeColumns);
        if (newHeader)
        {
            renderedOrder = by;
            renderedColumns = modeColumns;
            RenderBandHeaders(by,widths,distance);
        }
        bool newLevels = newHeader || !peaks.SequenceEqual(renderedPeaks);
        renderedPeaks = peaks;
        int index = 0;
        foreach (var rank in ranks)
        {
            bool top = active && rank == first;
            // Score decay alone does not require rebuilding every mode cell.
            if (!newLevels && index < Ranking.Children.Count && Ranking.Children[index] is Grid existing &&
                existing.Tag is BandRow old && old.Top == top && old.Unit == saved.Options.Unit &&
                old.Rank.Band == rank.Band && old.Rank.Far == rank.Far &&
                old.Rank.Breakdown.Change == rank.Breakdown.Change &&
                old.Rank.Breakdown.Continents == rank.Breakdown.Continents &&
                old.Rank.Modes.SequenceEqual(rank.Modes))
            {
                if (old.Bar != null) old.Bar.Value = rank.Score;
                if (old.Score != null) old.Score.Text = rank.Last == null ? "—" : $"{rank.Score:0}";
                ToolTip.SetTip(existing,rank.Last == null ? "No recent evidence" : ScoreDetails(rank));
                index++;
                continue;
            }
            ProgressBar? bar = null;
            TextBlock? score = null;
            var row = new Grid { ColumnDefinitions=new(widths), Height=35, Background=Brushes.Transparent };
            row.ColumnDefinitions[1].MinWidth = 78;
            if (rank.Last!=null)
            {
                var band=rank.Band;
                row.Focusable=true;
                row.Cursor=new Cursor(StandardCursorType.Hand);
                AutomationProperties.SetName(row,band+" · open band details");
                row.Tapped += (_,_)=>ShowRecommendation(band);
                row.KeyDown += (_,e)=>
                {
                    if (e.Key is not (Key.Enter or Key.Space)) return;
                    e.Handled=true;
                    ShowRecommendation(band);
                };
            }
            row.Children.Add(Label(rank.Band,0,true,top ? "#007462" : "#233D4C"));
            if (distance)
                row.Children.Add(Label(rank.Far == null ? "—" : saved.Options.Unit.Format(rank.Far),1,top));
            else
            {
                var track = new Grid { ColumnDefinitions=new("*,30"), Margin=new Thickness(0,0,6,0) };
                Grid.SetColumn(track,1);
                bar = new ProgressBar { Value=rank.Score, MinWidth=0, Height=7, VerticalAlignment=VerticalAlignment.Center,
                    Background=Brush.Parse("#E5ECEF"),Foreground=Brush.Parse(top && overall ? "#00987C" : "#5592AA") };
                track.Children.Add(bar);
                score = Label(rank.Last == null ? "—" : $"{rank.Score:0}",1,true);
                score.HorizontalAlignment=HorizontalAlignment.Right;
                track.Children.Add(score);
                row.Children.Add(track);
            }
            var trend = Label(rank.Breakdown.Arrow,2,true,rank.Breakdown.Change switch
            {
                BandTrend.Rising => "#007462", BandTrend.Falling => "#AC490E", _ => "#536877"
            });
            trend.HorizontalAlignment = HorizontalAlignment.Center;
            trend.FontSize = 16;
            row.Children.Add(trend);
            ToolTip.SetTip(row,rank.Last == null ? "No recent evidence" : ScoreDetails(rank));
            for (int i=0;i<modeColumns.Length;i++)
            {
                var mode = modeColumns[i];
                var activity = rank.Modes.GetValueOrDefault(mode);
                var level = activity?.Level(peaks[mode]) ?? ActivityLevel.None;
                var (background,foreground) = level switch
                {
                    ActivityLevel.Strong => ("#C6F1E0","#00594F"),
                    ActivityLevel.Moderate => ("#FFF1BD","#725100"),
                    ActivityLevel.Limited => ("#FFE5D2","#8D390B"),
                    _ => ("#F3F6F8","#637680")
                };
                var number = Label(activity?.Calls.ToString() ?? "—",0,mode == by || level == ActivityLevel.Strong,foreground);
                number.HorizontalAlignment=HorizontalAlignment.Center;
                var cell = new Border { Background=Brush.Parse(background),CornerRadius=new CornerRadius(5),
                    Margin=new Thickness(2,4), Child=number };
                Grid.SetColumn(cell,i+3);
                ToolTip.SetTip(cell,activity == null ? $"No recent {mode} reports on {rank.Band}" :
                    $"{level} · {activity.Calls} unique calls ({activity.Personal} personal) · peak {peaks[mode]}\n{activity.Evidence}");
                row.Children.Add(cell);
            }
            var count = Label(rank.Breakdown.Continents == 0 ? "—" : rank.Breakdown.Continents.ToString(),modeColumns.Length+3);
            count.HorizontalAlignment = HorizontalAlignment.Center;
            row.Children.Add(count);
            row.Tag = new BandRow(rank,top,saved.Options.Unit,bar,score);
            if (index == Ranking.Children.Count) Ranking.Children.Add(row);
            else Ranking.Children[index] = row;
            index++;
        }
        while (Ranking.Children.Count > index) Ranking.Children.RemoveAt(Ranking.Children.Count-1);
    }

    void RenderBandHeaders(string by,string widths,bool distance)
    {
        BandHeaders.Children.Clear();
        BandHeaders.ColumnDefinitions = new(widths);
        BandHeaders.ColumnDefinitions[1].MinWidth = 78;
        BandHeaders.Children.Add(Label("Band",0,true));
        BandHeaders.Children.Add(Label(distance ? "Farthest" : "Overall",1,true));
        var trendHeader = Label("Δ",2,true);
        trendHeader.HorizontalAlignment = HorizontalAlignment.Center;
        ToolTip.SetTip(trendHeader,"Activity trend · last 15 minutes vs previous 15 minutes");
        BandHeaders.Children.Add(trendHeader);
        for (int i=0;i<modeColumns.Length;i++)
        {
            var mode = modeColumns[i];
            var header = Label(mode,i+3,true,mode == by ? "#007462" : "#536877");
            header.HorizontalAlignment = HorizontalAlignment.Center;
            ToolTip.SetTip(header,$"{mode} · unique calls across area and personal reports");
            BandHeaders.Children.Add(header);
        }
        var continents = Label("Cont.",modeColumns.Length+3,true);
        continents.HorizontalAlignment = HorizontalAlignment.Center;
        ToolTip.SetTip(continents,"Continents represented by located non-beacon stations");
        BandHeaders.Children.Add(continents);
    }
}
