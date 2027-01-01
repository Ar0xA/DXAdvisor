using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Text.RegularExpressions;

namespace DXAdvisor;

record WatchEntries(string[] Watch, RareStation[] Rare, bool KeepRareOnTop=false)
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

    public static WatchEntries From(Settings s) => new(s.Station.Watch,s.Options.Rare,s.Options.KeepRareOnTop);
    public Settings Apply(Settings s) => s with
    {
        Station=s.Station with { Watch=Watch },
        Options=s.Options with { Rare=Rare, KeepRareOnTop=KeepRareOnTop },
        WatchInitialized=true
    };

    public static string FormatRare(IEnumerable<RareStation> stations) =>
        string.Join("\n",stations.Select(r => r.Label == "" ? r.Call : $"{r.Call} | {r.Label}"));

    public static bool ParseWatch(string? text,out string[] calls,out string error)
    {
        calls = (text ?? "").ToUpperInvariant()
            .Split(new char[] {',',';',' ','\t','\r','\n'},StringSplitOptions.RemoveEmptyEntries)
            .Distinct().ToArray();
        var invalid = calls.FirstOrDefault(call => !Regex.IsMatch(call,@"\A[A-Z0-9/]{2,18}\*?\z"));
        if (invalid != null)
            error = $"Check “{invalid}”. Enter calls or prefixes here. Add labeled entries under Rare stations.";
        else if (calls.Length > 30) error = "The watchlist holds up to 30 entries.";
        else error = "";
        return error == "";
    }

    public static bool ParseRare(string? text,out RareStation[] stations,out string error)
    {
        var rare = new List<RareStation>();
        stations = [];
        var seen = new HashSet<string>();
        foreach (var line in (text ?? "").Split('\n',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split('|',2,StringSplitOptions.TrimEntries);
            var station = new RareStation(fields[0].ToUpperInvariant(),fields.Length == 2 ? fields[1] : "");
            if (!station.Valid() || !seen.Add(station.Call))
            {
                error = $"Check rare entry “{station.Call}”. Use a unique call or prefix and up to 48 label characters.";
                return false;
            }
            rare.Add(station);
        }
        if (rare.Count > 100)
        {
            error = "The rare list holds up to 100 entries.";
            return false;
        }
        stations = rare.ToArray();
        error = "";
        return true;
    }
}

sealed class WatchEditor : Window
{
    static TextBox Editor(string name,string text)
    {
        var editor = new TextBox
        {
            Name=name, Text=text, AcceptsReturn=true, Padding=new Thickness(12,10,26,10),
            VerticalContentAlignment=VerticalAlignment.Top, TextWrapping=TextWrapping.Wrap, LineHeight=23
        };
        ScrollViewer.SetVerticalScrollBarVisibility(editor,Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        return editor;
    }

    static TabItem ListTab(string title,string help,TextBox editor,Control? footer=null)
    {
        var panel = new Grid { RowDefinitions=new("Auto,*,Auto"),Margin=new Thickness(0,10,0,0) };
        panel.Children.Add(new TextBlock { Text=help, TextWrapping=TextWrapping.Wrap, LineHeight=20,
            Margin=new Thickness(0,0,0,10) });
        Grid.SetRow(editor,1);
        panel.Children.Add(editor);
        if (footer != null)
        {
            Grid.SetRow(footer,2);
            panel.Children.Add(footer);
        }
        return new TabItem { Header=title, Content=panel };
    }

    internal WatchEditor(WatchEntries entries)
    {
        Title="DX Advisor · Watchlist and rare stations";
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Width=560;
        Height=520;
        MinHeight=415;
        MinWidth=460;
        var watch = Editor("CallsEditor",string.Join("\n",entries.Watch));
        var rare = Editor("RareEditor",WatchEntries.FormatRare(entries.Rare));
        var keepRareOnTop = new ToggleSwitch
        {
            Content="Keep RARE stations at the top", IsChecked=entries.KeepRareOnTop
        };
        var examples = new Button { Content="Add rare examples" };
        var rareTools = new WrapPanel { Margin=new Thickness(0,10,0,0), Children={ keepRareOnTop,examples } };
        keepRareOnTop.Margin = new Thickness(0,0,14,0);
        var tabs = new TabControl();
        tabs.Items.Add(ListTab("Watchlist",
            "Enter up to 30 calls or prefixes, one per line or separated by commas. For example, K1ABC or JA1*.",watch));
        tabs.Items.Add(ListTab("Rare stations",
            "Enter up to 100 calls or prefixes, one per line. Labels are optional. For example, HV0A or 3Y0* | Bouvet Island.",rare,rareTools));
        var issue = new TextBlock { Foreground=Brush.Parse("#9E3216"), TextWrapping=TextWrapping.Wrap };
        var cancel = new Button { Content="Cancel" };
        var apply = new Button { Name="SaveCalls",Content="Save both lists",Background=Brush.Parse("#005D53"),Foreground=Brushes.White };

        WatchEntries? ReadLists()
        {
            if (!WatchEntries.ParseWatch(watch.Text,out var calls,out var error))
                tabs.SelectedIndex = 0;
            else if (!WatchEntries.ParseRare(rare.Text,out var stations,out error))
                tabs.SelectedIndex = 1;
            else
                return new WatchEntries(calls,stations,keepRareOnTop.IsChecked == true);
            issue.Text = error;
            return null;
        }

        examples.Click += (_,_) =>
        {
            if (ReadLists() is not {} current) return;
            var extra = WatchEntries.Examples.Where(r => !current.Watch.Contains(r.Call) &&
                !current.Rare.Any(x => x.Call==r.Call)).ToArray();
            if (current.Rare.Length+extra.Length > 100) { issue.Text="The rare list holds up to 100 entries."; return; }
            rare.Text = WatchEntries.FormatRare(current.Rare.Concat(extra));
            issue.Text = "";
        };
        DialogActions.Bind(this,apply,cancel,() =>
        {
            if (ReadLists() is {} value) Close(value);
        });
        var body = new Grid { Margin=new Thickness(22), RowDefinitions=new("*,Auto,Auto") };
        var buttons = new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,
            Spacing=10,Margin=new Thickness(0,14,0,0),Children={ cancel,apply } };
        Grid.SetRow(issue,1);
        Grid.SetRow(buttons,2);
        body.Children.Add(tabs);
        body.Children.Add(issue);
        body.Children.Add(buttons);
        Content=body;
        Opened += (_,_) => watch.Focus();
    }
}
