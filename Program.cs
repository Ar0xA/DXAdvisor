using System.Text.RegularExpressions;

record BandRank(string Band, double Score, string? Mode, int Nearby, int Beacons, int Personal, int? Far, DateTimeOffset? Last);
record Scan(IEnumerable<BandRank> Ranking, IEnumerable<PathReport> Alerts, IEnumerable<PathReport> Heard,
    IEnumerable<PathReport> Receivers, List<Feed> Sources, double? Kp, DateTimeOffset Now);

record Selection(string Grid, string Call, string[] Bands, string[] Modes, string[] Watch, int Dx, bool Demo)
{
    public bool Valid() => Grid is { Length: 4 or 6 } && Radio.Position(Grid) != null &&
        (Call == "" || Call != null && Regex.IsMatch(Call, @"\A[A-Z0-9/]{3,18}\z") && Call.Any(char.IsDigit) && Call.Any(char.IsLetter)) &&
        Bands is { Length: > 0 and <= 17 } && Bands.All(Radio.Bands.ContainsKey) &&
        Modes is { Length: > 0 and <= 20 } && Modes.All(Radio.Modes.Contains) &&
        Watch is { Length: <= 30 } && Watch.All(w => Regex.IsMatch(w ?? "", @"\A[A-Z0-9/]{2,18}\*?\z")) &&
        Dx is >= 0 and <= 20000;
}

record Spot(DateTimeOffset Time, double MHz, string Mode, string Tx, string Rx,
            string TxGrid = "", string RxGrid = "", int? Snr = null, string Source = "PSK Reporter");
record PathReport(Spot Spot, string Band, string Station, string Direction, int? Km, bool Watch, bool Dx, bool VhfDistance,
    string? RareLabel, string? Destination, bool SpecialEvent, int MinimumKm, int? PathKm)
{
    public bool Rare => RareLabel != null;
    public bool Expedition => Destination != null;
    public bool Target => Watch || Rare || Expedition || SpecialEvent;
    public string AlertCall => Target ? Spot.Tx : Station;
    public string Tag => Rare ? "RARE" : Expedition ? "DXPED" : SpecialEvent ? "1×1" : Watch ? "WATCH" : VhfDistance ? "DIST" : "DX";
    public string Caption => string.Join(" · ", new[] { RareLabel, Destination, SpecialEvent ? "US special event" : null }
        .Where(x => !string.IsNullOrWhiteSpace(x)));
    public string Message => !Target && AlertCall == Spot.Rx
        ? $"{Spot.Tx} heard by {Spot.Rx} on {Band} {Spot.Mode}" : $"{AlertCall} active on {Band} {Spot.Mode}";
    public string DistanceReason => $"{(VhfDistance ? "Distance" : "DX")} · {PathKm:N0} km ≥ {MinimumKm:N0} km";
    public string Observer
    {
        get
        {
            if (Spot.Source == "WSJT-X") return "Your WSJT-X log";
            var receiver = Spot.Rx.Length == 0 ? "Unknown receiver" : Spot.Rx;
            var grid = Radio.Position(Spot.RxGrid) == null ? "grid unknown" : Spot.RxGrid;
            return $"RX {receiver} · {grid} · {Spot.Source}";
        }
    }
}

static class Radio
{
    public static readonly Dictionary<string, (double Low, double High)> Bands = new()
    {
        ["160m"] = (1.8,2), ["80m"] = (3.5,4), ["60m"] = (5.25,5.45), ["40m"] = (7,7.3),
        ["30m"] = (10.1,10.15), ["20m"] = (14,14.35), ["17m"] = (18.068,18.168),
        ["15m"] = (21,21.45), ["12m"] = (24.89,24.99), ["10m"] = (28,29.7),
        ["6m"] = (50,54), ["5m"] = (54.001,69.9), ["4m"] = (70,71), ["2m"] = (144,148), ["1.25m"] = (219,225),
        ["70cm"] = (420,450), ["23cm"] = (1240,1300)
    };
    public static readonly string[] Modes = ["FT8","FT4","CW","SSB","FM","RTTY","MSK144","Q65","JT65","JT9","JS8","PSK31","WSPR"];
    public static (double Lat,double Lon)? Position(string grid)
    {
        if (grid is { Length: 8 } && Regex.IsMatch(grid, @"\A[A-R]{2}[0-9]{2}[A-X]{2}[0-9]{2}\z")) grid = grid[..6];
        if (!Regex.IsMatch(grid ?? "", @"\A[A-R]{2}[0-9]{2}([A-X]{2})?\z")) return null;
        var lat = (grid![1]-'A')*10 + grid[3]-'0'-90;
        var lon = (grid[0]-'A')*20 + (grid[2]-'0')*2-180;
        return grid.Length == 4 ? (lat+.5,lon+1) : (lat+(grid[5]-'A'+.5)/24,lon+(grid[4]-'A'+.5)/12);
    }

    public static int? Distance(string from, string to)
    {
        if (Position(from) is not {} a || Position(to) is not {} b) return null;
        const double rad = Math.PI/180;
        var h = Math.Pow(Math.Sin((a.Lat-b.Lat)*rad/2),2) +
                Math.Cos(a.Lat*rad)*Math.Cos(b.Lat*rad)*Math.Pow(Math.Sin((a.Lon-b.Lon)*rad/2),2);
        return (int)Math.Round(12742*Math.Asin(Math.Sqrt(Math.Clamp(h,0,1))));
    }

    static PathReport? Classify(Selection s, Spot p, Interests interests)
    {
        var band = s.Bands.FirstOrDefault(b => p.MHz >= Bands[b].Low && p.MHz <= Bands[b].High);
        if (band == null || p.Tx == "") return null;
        bool sent = s.Call != "" && p.Tx == s.Call;
        bool heard = p.Source == "WSJT-X" || (s.Call != "" && p.Rx == s.Call);
        var tx = Distance(s.Grid,p.TxGrid);
        var rx = Distance(s.Grid,p.RxGrid);
        var rules = interests.Options.Popups;
        var nearReceiver = rx <= 180 || (rules.Scope == ReceiverScope.Nearby && rx <= rules.RadiusKm) ||
            (rules.Scope == ReceiverScope.MyGrid && p.RxGrid.StartsWith(s.Grid[..4],StringComparison.Ordinal) && rx != null);
        bool outward = sent || (!heard && tx <= 180 && !nearReceiver);
        var station = outward ? p.Rx : p.Tx;
        var km = outward ? rx : tx;
        bool watch = !sent && s.Watch.Any(w => w.EndsWith('*') ? p.Tx.StartsWith(w[..^1],StringComparison.Ordinal) : p.Tx == w);
        var direction = sent ? "Heard me" : heard ? "I heard" :
            nearReceiver ? "Nearby RX" : tx <= 180 ? "Nearby TX" : "Global";
        var rare = sent ? null : interests.RareLabel(p.Tx);
        var destination = sent ? null : interests.Destination(p.Tx);
        var special = !sent && Interests.Special(p.Tx);
        if (direction == "Global" && !watch && rare == null && destination == null && !special) return null;
        bool selected = s.Modes.Contains(p.Mode);
        if (!selected && p.Mode != "WSPR") return null;
        var minimum = interests.Options.Minimum(band,s.Dx);
        var pathKm = sent || heard ? km : Distance(p.TxGrid,p.RxGrid);
        bool distant = selected && direction != "Global" && minimum > 0 && pathKm >= minimum;
        bool vhf = band is "2m" or "70cm";
        return new(p,band,station,direction,km,selected && watch,
            distant && !vhf && !outward, distant && vhf,
            rare, destination, special, minimum, pathKm);
    }

    public static Scan Analyze(Selection s, List<Feed> feeds, DateTimeOffset now, Preferences? preferences = null)
    {
        var interests = new Interests(preferences ?? new(),feeds,now);
        var paths = feeds.SelectMany(f => f.Spots)
            .Where(p => Feed.Recent(p.Time,now))
            .OrderByDescending(p => p.Time)
            .DistinctBy(p => (p.Tx,p.Rx,p.Mode,p.Time.ToUnixTimeSeconds(),Math.Round(p.MHz,3)))
            .Select(p => Classify(s,p,interests)).OfType<PathReport>().ToList();
        var kp = feeds.Select(f => f.CurrentKp(now)).FirstOrDefault(k => k.HasValue);
        var ranking = s.Bands.Select(band =>
        {
            var rows = paths.Where(p => p.Band == band && p.Direction != "Global").ToList();
            var regional = rows.Where(p => p.Direction.StartsWith("Nearby")).ToList();
            var activity = regional.Where(p => p.Spot.Mode != "WSPR").ToList();
            var beacons = regional.Where(p => p.Spot.Mode == "WSPR").ToList();
            var own = rows.Where(p => p.Direction is "I heard" or "Heard me").ToList();
            double Weight(PathReport p) => Math.Pow(.5,(now-p.Spot.Time).TotalMinutes/12) *
                (p.Km >= (Bands[band].Low >= 50 ? 300 : 1500) ? 1.25 : 1);
            // Repeated decodes and large receiver networks count once per remote call.
            double Strength(List<PathReport> items) => items.GroupBy(p => p.Station)
                .Sum(g => g.Max(Weight));
            var score = 72*(1-Math.Exp(-Strength(activity)/10)) +
                        20*(1-Math.Exp(-Strength(beacons)/5)) +
                        8*(1-Math.Exp(-Strength(own)/4));
            if (kp >= 5 && Bands[band].Low < 30) score *= .9;
            var best = activity.GroupBy(p => p.Spot.Mode).OrderByDescending(g => Strength(g.ToList())).FirstOrDefault()?.Key;
            return new BandRank(band, Math.Round(score,2), best ?? (beacons.Count > 0 ? "WSPR" : own.FirstOrDefault()?.Spot.Mode),
                activity.Select(p => p.Station).Distinct().Count(),
                beacons.Select(p => p.Station).Distinct().Count(),
                own.Select(p => p.Station).Distinct().Count(), rows.Max(p => p.Km),
                rows.FirstOrDefault()?.Spot.Time);
        }).OrderByDescending(x => x.Score).ToArray();
        var visible = paths.Where(p => s.Modes.Contains(p.Spot.Mode)).ToList();
        var rules = interests.Options.Popups;
        var alerts = visible.Where(p => p.Target || p.Dx || p.VhfDistance)
            .OrderByDescending(p => rules.AllowsReceiver(p,s.Grid))
            .ThenByDescending(p => rules.Reason(p) != null)
            .ThenByDescending(p => p.Dx || p.VhfDistance)
            .DistinctBy(p => (p.AlertCall,p.Band,p.Spot.Mode)).OrderByDescending(p => p.Rare)
            .ThenByDescending(p => p.Watch).ThenByDescending(p => p.Expedition).ThenByDescending(p => p.SpecialEvent)
            .ThenByDescending(p => p.VhfDistance).ToArray();
        return new Scan(ranking, alerts, visible.Where(p => p.Direction == "I heard").DistinctBy(p => (p.Station,p.Band,p.Spot.Mode)),
            visible.Where(p => p.Direction == "Heard me").DistinctBy(p => (p.Station,p.Band,p.Spot.Mode)),
            feeds, kp, now);
    }
}
