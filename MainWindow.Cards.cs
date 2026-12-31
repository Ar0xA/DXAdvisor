using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace DXAdvisor;

record CardLayout(string Order = "012", double Left = 1.13/2.13, double Upper = 1.3/2.3)
{
    public bool Valid() => Order is { Length: 3 } && Order.Order().SequenceEqual("012") &&
        Left is > 0 and < 1 && Upper is > 0 and < 1;
}

public partial class MainWindow
{
    Border[] cards = [];
    readonly DispatcherTimer layoutTimer = new() { Interval=TimeSpan.FromMilliseconds(500) };

    void SetupCards()
    {
        cards = [BandsPanel,AlertsPanel,SignalPanel];
        DragCard(BandGrip,BandsPanel);
        DragCard(AlertGrip,AlertsPanel);
        DragCard(SignalGrip,SignalPanel);
        Across.DragCompleted += (_,_) => StoreDimensions();
        Down.DragCompleted += (_,_) => StoreDimensions();
        layoutTimer.Tick += (_,_) => SaveLayout();
        Closing += (_,_) => { if (layoutTimer.IsEnabled) SaveLayout(); };
    }

    void ArrangeCards(CardLayout layout)
    {
        layoutTimer.Stop();
        for (int slot=0; slot<3; slot++)
        {
            var card = cards[layout.Order[slot]-'0'];
            Grid.SetRow(card,slot == 2 ? 2 : 0);
            Grid.SetColumn(card,slot == 0 ? 0 : 2);
            Grid.SetRowSpan(card,slot == 0 ? 3 : 1);
        }
        Cards.ColumnDefinitions[0].Width = new GridLength(layout.Left,GridUnitType.Star);
        Cards.ColumnDefinitions[2].Width = new GridLength(1-layout.Left,GridUnitType.Star);
        Cards.RowDefinitions[0].Height = new GridLength(layout.Upper,GridUnitType.Star);
        Cards.RowDefinitions[2].Height = new GridLength(1-layout.Upper,GridUnitType.Star);
    }

    void StoreDimensions()
    {
        double left = Cards.ColumnDefinitions[0].ActualWidth;
        double upper = Cards.RowDefinitions[0].ActualHeight;
        var layout = saved.Layout with
        {
            Left=left/(left+Cards.ColumnDefinitions[2].ActualWidth),
            Upper=upper/(upper+Cards.RowDefinitions[2].ActualHeight)
        };
        if (layout.Valid()) Remember(layout);
    }

    void Remember(CardLayout layout)
    {
        saved = saved with { Layout=layout };
        layoutTimer.Stop();
        layoutTimer.Start();
    }

    void SaveLayout()
    {
        layoutTimer.Stop();
        Persist();
    }

    void DragCard(Border grip, Border source)
    {
        Border? target = null;
        void Highlight(Border? next)
        {
            if (next == target) return;
            if (target != null) target.Background = Brushes.White;
            target = next;
            if (target != null) target.Background = Brush.Parse("#C9F0E7");
        }
        grip.PointerPressed += (_,e) =>
        {
            if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;
            e.Pointer.Capture(grip);
            source.Opacity = .7;
            e.Handled = true;
        };
        grip.PointerMoved += (_,e) =>
        {
            if (e.Pointer.Captured != grip) return;
            Highlight(cards.FirstOrDefault(card => card != source && card.Bounds.Contains(e.GetPosition(Cards))));
        };
        grip.PointerCaptureLost += (_,_) => { source.Opacity=1; Highlight(null); };
        grip.PointerReleased += (_,e) =>
        {
            if (e.Pointer.Captured != grip) return;
            var destination = target;
            e.Pointer.Capture(null);
            if (destination == null) return;
            var order = saved.Layout.Order.ToCharArray();
            int a = Array.IndexOf(order,(char)('0'+Array.IndexOf(cards,source)));
            int b = Array.IndexOf(order,(char)('0'+Array.IndexOf(cards,destination)));
            (order[a],order[b]) = (order[b],order[a]);
            var layout = saved.Layout with { Order=new string(order) };
            ArrangeCards(layout);
            Remember(layout);
        };
    }
}
