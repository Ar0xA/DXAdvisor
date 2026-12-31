using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Text.RegularExpressions;

namespace DXAdvisor;

record WatchEntries(string[] Watch, RareStation[] Rare)
{
    // Calls are monitoring targets. Only a fresh report can generate an alert.
    public static readonly RareStation[] Examples =
    [
        new("4U1UN","United Nations HQ · New York"),
        new("HV0A","Vatican City"),
        new("DP0GVN","Antarctica · Neumayer III"),
        new("HV5PUL","Vatican · Lateran University"),
        new("8J1RL","Antarctica · Syowa Station"),
        new("4U1ITU","ITU · Geneva"),
        new("3Y0J","Bouvet Island"),
        new("VP8PJ","South Orkney Islands"),
        new("FT8WW","Crozet Islands")
    ];

    public static WatchEntries From(Settings s) => new(s.Station.Watch,s.Options.Rare);
    public Settings Apply(Settings s) => s with
    {
        Station=s.Station with { Watch=Watch },
        Options=s.Options with { Rare=Rare },
        WatchInitialized=true
    };

    public string Format() => string.Join("\n", Watch.Concat(Rare.Select(x => $"{x.Call} | {x.Label}")));

    public static bool Parse(string? text,out WatchEntries result,out string error)
    {
        var calls = new List<string>();
        var rare = new List<RareStation>();
        result = new([],[]);
        var seen = new HashSet<string>();
        foreach (var line in (text ?? "").Split('\n',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split('|',2,StringSplitOptions.TrimEntries);
            var call = fields[0].ToUpperInvariant();
            if (fields.Length == 2)
            {
                var station = new RareStation(call,fields[1]);
                if (!station.Valid() || !seen.Add(call))
                {
                    error = $"Check rare entry “{call}”. Use a unique call or prefix and up to 48 label characters.";
                    return false;
                }
                rare.Add(station);
            }
            else
            {
                foreach (var item in call.Split(new char[] {',',';',' ','\t'},StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!Regex.IsMatch(item,@"\A[A-Z0-9/]{2,18}\*?\z"))
                    {
                        error = $"Check “{item}”. Use an exact call or a prefix ending with *.";
                        return false;
                    }
                    if (!calls.Contains(item)) calls.Add(item);
                }
            }
        }
        if (calls.Count > 30 || rare.Count > 100)
        {
            error = "Use up to 30 regular entries and 100 labeled rare stations.";
            return false;
        }
        result = new(calls.ToArray(),rare.ToArray());
        error = "";
        return true;
    }
}

sealed class WatchEditor : Window
{
    internal WatchEditor(WatchEntries entries)
    {
        Title="DX Advisor · Watchlist";
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Width=540;
        Height=480;
        MinHeight=375;
        MinWidth=460;
        var editor = new TextBox
        {
            Name="CallsEditor", Text=entries.Format(), AcceptsReturn=true, Padding=new Thickness(12,10,26,10),
            VerticalContentAlignment=VerticalAlignment.Top, TextWrapping=TextWrapping.Wrap, LineHeight=23
        };
        ScrollViewer.SetVerticalScrollBarVisibility(editor,Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        var issue = new TextBlock { Foreground=Brush.Parse("#9E3216"), TextWrapping=TextWrapping.Wrap };
        var examples = new Button { Content="Add rare examples" };
        var cancel = new Button { Content="Cancel" };
        var apply = new Button { Name="SaveCalls",Content="Save watchlist", Background=Brush.Parse("#005D53"),Foreground=Brushes.White };
        examples.Click += (_,_) =>
        {
            if (!WatchEntries.Parse(editor.Text,out var current,out var error)) { issue.Text=error; return; }
            var extra = WatchEntries.Examples.Where(r => !current.Watch.Contains(r.Call) &&
                !current.Rare.Any(x => x.Call==r.Call)).ToArray();
            if (current.Rare.Length+extra.Length > 100) { issue.Text="The rare list holds up to 100 entries."; return; }
            editor.Text = (current with { Rare=[..current.Rare,..extra] }).Format();
            issue.Text = "";
        };
        cancel.Click += (_,_) => Close();
        apply.Click += (_,_) =>
        {
            if (!WatchEntries.Parse(editor.Text,out var value,out var error)) { issue.Text=error; return; }
            Close(value);
        };
        var body = new Grid { Margin=new Thickness(22), RowDefinitions=new("Auto,Auto,*,Auto,Auto") };
        var heading = new TextBlock { Text="Watch calls & prefixes",FontSize=21,FontWeight=FontWeight.Bold };
        var help = new TextBlock
        {
            Text="Enter calls like 4U1UN or prefixes like 3Y0*, one per line or comma-separated. Use CALL | label to mark a rare entry. Remove a line to stop watching it.",
            TextWrapping=TextWrapping.Wrap,LineHeight=20,Margin=new Thickness(0,8,0,14)
        };
        var buttons = new Grid { ColumnDefinitions=new("Auto,*,Auto,Auto"),Margin=new Thickness(0,14,0,0) };
        Grid.SetColumn(cancel,2);
        cancel.Margin=new Thickness(0,0,10,0);
        Grid.SetColumn(apply,3);
        buttons.Children.Add(examples);
        buttons.Children.Add(cancel);
        buttons.Children.Add(apply);
        foreach (var item in new Control[] { heading,help,editor,issue,buttons })
        {
            Grid.SetRow(item,body.Children.Count);
            body.Children.Add(item);
        }
        Content=body;
        Opened += (_,_) => editor.Focus();
    }
}
