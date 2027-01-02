using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace DXAdvisor;

public partial class MainWindow
{
    readonly BandHistory history=new();
    DateTimeOffset rankedAt;
    bool partialHistory,regionalOutage;
    BandRank? leader;

    readonly Flyout whyMenu=new();
    void ShowRecommendation(string? band=null)
    {
        var rank=band==null ? leader : bandRanks.FirstOrDefault(b=>b.Band==band);
        if (rank?.Last==null || RankBy.SelectedItem is not string by) return;
        if (band!=null) by=BandRank.Overall;
        whyMenu.Hide();
        var panel=new StackPanel { Width=354, Spacing=8 };
        void Add(string text,bool bold=false) => panel.Children.Add(new TextBlock {
            Text=text, TextWrapping=TextWrapping.Wrap, FontSize=bold ? 15 : 13,
            FontWeight=bold ? FontWeight.SemiBold : FontWeight.Normal });
        Add($"{rank.Band}  ·  {Scoring.Label(saved.Options.Scoring.Profile)} scoring",true);
        Add(by switch {
            BandRank.Overall => Recommendation.Explain(rank),
            BandRank.Distance => $"Longest known path across selected bands ({saved.Options.Unit.Format(rank.Far)}).",
            _ => $"Most distinct {by} calls across selected bands ({rank.Calls(by)})."
        });
        if (saved.Options.Scoring.ExcludeTx) Add("Reports of your transmissions are excluded.");
        var caution=Recommendation.Caution(rank,rankedAt,partialHistory,regionalOutage);
        Add($"{rank.Reporters} {(rank.Reporters==1 ? "receiver" : "receivers")}  ·  Latest report {rank.Last:HH:mm} UTC");
        if (caution!="") Add(caution);
        var points=history.Read(rank.Band,rankedAt);
        var count=points.Count(v=>v!=null);
        if (count>=2)
        {
            Add("Overall score · last hour",true);
            var chart=new StackPanel { Orientation=Orientation.Horizontal, Height=50,
                Background=Brush.Parse("#E5ECEF"), Spacing=1, HorizontalAlignment=HorizontalAlignment.Center };
            for (int i=0;i<points.Length;i++)
            {
                var bar=new Border { Width=4, VerticalAlignment=VerticalAlignment.Bottom,
                    Height=points[i] is {} value ? Math.Max(2,value/2) : 0, Background=Brush.Parse("#007462") };
                if (points[i]!=null) ToolTip.SetTip(bar,$"{rankedAt.AddMinutes(i-59):HH:mm} UTC · {points[i]:0.#}/100");
                chart.Children.Add(bar);
            }
            panel.Children.Add(chart);
            Add($"Latest at right · {count} of 60 minutes recorded. Gaps mean no sample.");
        }
        panel.Children.Add(new Expander { Header=$"Overall score · {rank.Score:0.#}/100", HorizontalAlignment=HorizontalAlignment.Stretch,
            Content=new TextBlock { Text=ScoreDetails(rank), TextWrapping=TextWrapping.Wrap,FontSize=12 } });
        whyMenu.Content=new ScrollViewer { Content=panel,MaxHeight=Math.Min(460,Bounds.Height-120) };
        whyMenu.ShowAt(WhyBand.IsVisible ? WhyBand : RankBy);
    }
}
