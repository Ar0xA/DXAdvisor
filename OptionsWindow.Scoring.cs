using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace DXAdvisor;

public partial class OptionsWindow
{
    readonly List<Slider> sliders=[];
    readonly List<TextBlock> shares=[];

    Weights ReadWeights()
    {
        var v=sliders.Select(s=>(int)Math.Round(s.Value)).ToArray();
        return new(v[0],v[1],v[2],v[3],v[4],v[5]);
    }

    Scoring ReadScoring()
    {
        var profile=(ScoreProfile)Profile.SelectedIndex;
        var weights=ReadWeights();
        return new() { Profile=profile, ExcludeTx=ExcludeTx.IsChecked==true,
            Custom=profile!=ScoreProfile.Custom && !weights.Valid() ? new() : weights };
    }

    void ShowShares()
    {
        ScoringNotice.Text="";
        var weights=ReadWeights();
        var points=weights.Valid() ? weights.Points() : new double[6];
        for (int i=0;i<shares.Count;i++) shares[i].Text=$"{points[i]:0.#}%";
    }

    void SetupScoring(Scoring settings)
    {
        Profile.ItemsSource=Enum.GetValues<ScoreProfile>().Select(Scoring.Label).ToArray();
        string[] labels=["Regional activity","DX reach","Spread","Personal","WSPR","Trend"];
        var values=settings.Custom.Values();
        for (int i=0;i<labels.Length;i++)
        {
            var row=new Grid { ColumnDefinitions=new("135,*,64"), ColumnSpacing=8 };
            var slider=new Slider { Margin=new Thickness(0,-9), Minimum=0, Maximum=100, TickFrequency=1, IsSnapToTickEnabled=true,
                Value=values[i], SmallChange=1, LargeChange=5 };
            AutomationProperties.SetName(slider,labels[i]+" weight");
            var share=new TextBlock { VerticalAlignment=VerticalAlignment.Center, HorizontalAlignment=HorizontalAlignment.Right };
            Grid.SetColumn(slider,1);
            Grid.SetColumn(share,2);
            row.Children.Add(new TextBlock { Text=labels[i], VerticalAlignment=VerticalAlignment.Center });
            row.Children.Add(slider);
            row.Children.Add(share);
            WeightEditor.Children.Add(row);
            sliders.Add(slider);
            shares.Add(share);
            slider.ValueChanged += (_,_)=>ShowShares();
        }
        ShowShares();
        ExcludeTx.IsCheckedChanged += (_,_)=>ScoringNotice.Text="";
        Profile.SelectionChanged += (_,_) =>
        {
            ScoringNotice.Text="";
            var profile=(ScoreProfile)Profile.SelectedIndex;
            WeightEditor.IsVisible=profile==ScoreProfile.Custom;
            ProfileHelp.Text=profile switch
            {
                ScoreProfile.DxHunter => "Favour distant stations and a wider geographic spread.",
                ScoreProfile.Activity => "Favour busy bands and rising activity.",
                ScoreProfile.MyStation => "Give more weight to stations you hear and those that hear you.",
                ScoreProfile.Regional => "Use only nearby activity and its trend.",
                ScoreProfile.Custom => "Move a slider to change its share. All six shares total 100%.",
                _ => "Combine regional activity, DX reach, spread, personal reports, WSPR and trend."
            };
        };
        Profile.SelectedIndex=(int)settings.Profile;
        ExcludeTx.IsChecked=settings.ExcludeTx;
        ResetScoring.Click += (_,_) =>
        {
            var defaults=new Weights().Values();
            for(int i=0;i<sliders.Count;i++) sliders[i].Value=defaults[i];
            Profile.SelectedIndex=(int)ScoreProfile.Balanced;
            ExcludeTx.IsChecked=false;
            ScoringNotice.Text="Balanced defaults selected. Save options to apply or cancel to undo.";
            Problem.Text="";
        };
    }
}
