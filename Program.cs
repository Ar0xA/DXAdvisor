using System.Text.RegularExpressions;

enum ActivityLevel { None, Limited, Moderate, Strong }

record ModeActivity(int Calls,int Personal,DateTimeOffset Last,string Evidence)
{
    public ActivityLevel Level(int peak) => Calls switch
    {
        >= 5 when Calls >= peak*.7 => ActivityLevel.Strong,
        >= 2 when Calls >= peak*.35 => ActivityLevel.Moderate,
        _ => ActivityLevel.Limited
    };
}

record BandRank(string Band, BandScore Breakdown, int Nearby, int Beacons, int Personal, int? Far,
    DateTimeOffset? Last, Dictionary<string,ModeActivity> Modes)
{
    public int Reporters { get; init; }
    public double Score => Breakdown.Total;
    public const string Overall = "Overall", Distance = "DX distance";
    public int Calls(string mode) => Modes.GetValueOrDefault(mode)?.Calls ?? 0;
    public double RankValue(string by) => by switch
    {
        Overall => Score,
        Distance => Far ?? 0,
        _ => Calls(by)
    };

    public static BandRank[] Sort(IEnumerable<BandRank> bands,string by) => bands.OrderByDescending(b => b.RankValue(by))
        .ThenByDescending(b => b.Score).ThenByDescending(b => b.Last).ToArray();
}
record Scan(IEnumerable<BandRank> Ranking, IEnumerable<PathReport> Alerts, IEnumerable<PathReport> Heard,
    IEnumerable<PathReport> Receivers, List<Feed> Sources, double? Kp, DateTimeOffset Now)
{
    public PathReport[] Notifications { get; init; } = [];
}

record Selection(string Grid, string Call, string[] Bands, string[] Modes, string[] Watch, int Dx, bool Demo)
{
    public bool Valid() => Grid is { Length: 4 or 6 } && Radio.Position(Grid) != null &&
        (Call == "" || Call != null && Regex.IsMatch(Call, @"\A[A-Z0-9/]{3,18}\z") && Call.Any(char.IsDigit) && Call.Any(char.IsLetter)) &&
        Bands is { Length: > 0 and <= 17 } && Bands.All(b => b!=null && Radio.Bands.ContainsKey(b)) &&
        Modes is { Length: > 0 and <= 20 } && Modes.All(Radio.Modes.Contains) &&
        Watch is { Length: <= 30 } && Watch.All(w => Regex.IsMatch(w ?? "", @"\A[A-Z0-9/]{2,18}\*?\z")) &&
        Dx is >= 0 and <= 20000;
}

record Spot(DateTimeOffset Time, double MHz, string Mode, string Tx, string Rx,
            string TxGrid = "", string RxGrid = "", int? Snr = null, string Source = "PSK Reporter", string? Park = null,
            DateTimeOffset? Expires = null, bool CqPota = false, string ParkGrid = "", bool InferredMode = false)
{
    public (string Tx,string Rx,string Mode,long Second,double MHz) Key =>
        (Tx,Rx,Mode,Time.ToUnixTimeSeconds(),Math.Round(MHz,3));

    public Spot Merge(Spot other)
    {
        // Prefer direct observations, then local decodes and the more complete record.
        static int Quality(Spot p) => (p.InferredMode ? 0 : 8) + (p.Source == "WSJT-X" ? 4 : 0) +
            (Radio.Position(p.RxGrid) != null ? 2 : 0) + (Radio.Position(p.TxGrid) != null ? 1 : 0);
        static string Grid(string first,string second) => Radio.Position(first)==null ||
            (second.Length>first.Length && second.StartsWith(first,StringComparison.Ordinal) && Radio.Position(second)!=null)
            ? second : first;
        var (best,extra) = Quality(other)>Quality(this) ? (other,this) : (this,other);
        return best with { TxGrid=Grid(best.TxGrid,extra.TxGrid), RxGrid=Grid(best.RxGrid,extra.RxGrid),
            Snr=best.Snr ?? extra.Snr, Park=best.Park ?? extra.Park, CqPota=best.CqPota || extra.CqPota,
            ParkGrid=Grid(best.ParkGrid,extra.ParkGrid) };
    }

    public bool Recent(DateTimeOffset now) => Feed.Recent(Time,now) && (Expires == null || now < Expires);
}
record PathReport(Spot Spot, string Band, string Station, string Direction, int? Km, bool Watch, bool Dx, bool VhfDistance,
    string? RareLabel, string? Destination, bool SpecialEvent, int MinimumKm, int? PathKm, DistanceUnit Unit, string? Park)
{
    public bool Rare => RareLabel != null;
    public bool Expedition => Destination != null;
    public bool PossibleEvent { get; init; }
    public bool Target => Watch || Rare || Expedition || Park != null || SpecialEvent || PossibleEvent;
    public string AlertCall => Target ? Spot.Tx : Station;
    public string Tag => Rare ? "RARE" : Expedition ? "DXPED" : Park != null ? "POTA" : SpecialEvent ? "1×1" : Watch ? "WATCH" : PossibleEvent ? "EVENT?" : VhfDistance ? "DIST" : "DX";
    public string Caption => string.Join(" · ", new[] { RareLabel, Destination, Park == null ? null : "POTA · "+Park, SpecialEvent ? "US special event" : PossibleEvent ? "Possible special event" : null }
        .Where(x => !string.IsNullOrWhiteSpace(x)));
    public string Message => !Target && AlertCall == Spot.Rx
        ? $"{Spot.Tx} heard by {Spot.Rx} on {Band} {Spot.Mode}" : $"{AlertCall} active on {Band} {Spot.Mode}";
    public string DistanceReason => $"{(VhfDistance ? "Distance" : "DX")} · {Unit.Format(PathKm)} ≥ {Unit.Format(MinimumKm)}";
    public string Observer
    {
        get
        {
            if (Spot.Source == "POTA") return "POTA listing · receiver unknown";
            if (Spot.Source == "WSJT-X") return "Local WSJT-X decode";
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
    public static string NormalizeMode(string mode) => mode.Trim().ToUpperInvariant() switch
    {
        "USB" or "LSB" or "PHONE" => "SSB",
        "JS8CALL" => "JS8",
        "BPSK31" => "PSK31",
        var name => name
    };

    public static readonly string[] Modes = ["FT8","FT4","CW","SSB","FM","RTTY","MSK144","Q65","JT65","JT9","JS8","PSK31","WSPR"];
    public static (double Lat,double Lon)? Position(string grid)
    {
        // Hot path for every receiver and transmitter. Eight-character locators
        // use the six-character cell centre, just as they do in the station editor.
        if (grid is not { Length: 4 or 6 or 8 } || grid[0] is < 'A' or > 'R' || grid[1] is < 'A' or > 'R' ||
            !char.IsAsciiDigit(grid[2]) || !char.IsAsciiDigit(grid[3]) ||
            grid.Length >= 6 && (grid[4] is < 'A' or > 'X' || grid[5] is < 'A' or > 'X') ||
            grid.Length == 8 && (!char.IsAsciiDigit(grid[6]) || !char.IsAsciiDigit(grid[7]))) return null;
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

    // A scan sees the same receiving grids many times. Keep the cache local to
    // this station and snapshot so changing locator never reuses old distances.
    sealed class ScanDistances(string home)
    {
        readonly Dictionary<string,int?> distances = new(StringComparer.Ordinal);
        public int? FromHome(string grid)
        {
            if (!distances.TryGetValue(grid,out var km))
                distances[grid] = km = Distance(home,grid);
            return km;
        }
    }

    static PathReport? Classify(Selection s, Spot p, Interests interests, ScanDistances distances)
    {
        bool selected = s.Modes.Contains(p.Mode);
        if ((!selected && p.Mode != "WSPR") || p.Tx == "") return null;
        string? band = null;
        foreach (var b in s.Bands)
        {
            var range = Bands[b];
            if (p.MHz >= range.Low && p.MHz <= range.High) { band = b; break; }
        }
        if (band == null) return null;
        bool sent = s.Call != "" && p.Tx == s.Call;
        if (sent && p.Source == "POTA") return null;
        bool heard = p.Source == "WSJT-X" || (s.Call != "" && p.Rx == s.Call);
        var tx = distances.FromHome(p.TxGrid);
        var rx = distances.FromHome(p.RxGrid);
        var rules = interests.Options.Popups;
        var nearReceiver = rx <= 180;
        // The notification radius can admit extra paths without expanding the scoring region.
        var alertReceiver = nearReceiver || (rules.Scope == ReceiverScope.Nearby && rx <= rules.RadiusKm) ||
            (rules.Scope == ReceiverScope.MyGrid && p.RxGrid.StartsWith(s.Grid[..4],StringComparison.Ordinal) && rx != null);
        bool outward = sent || (!heard && tx <= 180 && !nearReceiver);
        var station = outward ? p.Rx : p.Tx;
        var km = outward ? rx : tx;
        bool watch = false;
        if (!sent)
            foreach (var w in s.Watch)
                if (w.EndsWith('*') ? p.Tx.AsSpan().StartsWith(w.AsSpan(0,w.Length-1),StringComparison.Ordinal) : p.Tx == w)
                { watch = true; break; }
        var direction = sent ? "Heard me" : heard ? "I heard" :
            nearReceiver ? "Nearby RX" : tx <= 180 ? "Nearby TX" : "Global";
        var rare = sent ? null : interests.RareLabel(p.Tx);
        var destination = sent ? null : interests.Destination(p.Tx);
        var park = sent ? null : interests.Park(p,band);
        var special = !sent && Interests.Special(p.Tx);
        var possible = (rules.PossibleEvents || interests.Options.SpotAlerts.PossibleEvents) && !sent &&
            Interests.PossibleEvent(p.Tx);
        if (direction == "Global" && !alertReceiver && !watch && rare == null && destination == null && park == null && !special && !possible) return null;
        var minimum = interests.Options.Minimum(band,s.Dx);
        var pathKm = sent || heard ? km : Distance(p.TxGrid,p.RxGrid);
        bool distant = selected && (direction != "Global" || alertReceiver) &&
            minimum > 0 && pathKm >= minimum;
        bool vhf = band is "2m" or "70cm";
        return new(p,band,station,direction,km,selected && watch,
            distant && !vhf && !outward, distant && vhf,
            rare, destination, special, minimum, pathKm, interests.Options.Unit, park) { PossibleEvent=possible };
    }

    // A cluster spot can lack a mode or locator. Use only recent, unambiguous evidence.
    static IEnumerable<Spot> ResolveCluster(List<Feed> feeds,DateTimeOffset now)
    {
        var reports = feeds.SelectMany(f => f.Spots).Where(p => p.Recent(now));
        if (!feeds.Any(f => f.Name is "DX Cluster" or "HamQTH Cluster")) return reports;
        var grids = reports.Where(p => p.Source == "PSK Reporter" && p.Rx != "" && p.RxGrid != "")
            .GroupBy(p => p.Rx).ToDictionary(g => g.Key,g => g.Select(p => p.RxGrid).Distinct().Take(2).ToArray());
        var listings = reports.Where(p => p.Source == "POTA").ToLookup(p => p.Tx);
        return reports.Select(p =>
        {
            if (p.Source is not ("DX Cluster" or "HamQTH Cluster")) return p;
            if (p.RxGrid == "" && grids.TryGetValue(p.Rx,out var locations) && locations.Length == 1 && Position(locations[0]) != null)
                p = p with { RxGrid=locations[0] };
            if (p.Mode == "")
            {
                var modes = listings[p.Tx].Where(a => Math.Abs(a.MHz-p.MHz) <= 0.001 &&
                    (p.Park == null || a.Park?.Split(' ')[0] == p.Park)).Select(a => a.Mode).Distinct().Take(2).ToArray();
                if (modes.Length == 1) p = p with { Mode=modes[0], InferredMode=true };
            }
            return p;
        });
    }

    static BandRank RankBand(BandEvidence evidence,BandScore score)
    {
        var band = evidence.Band;
        var reports = evidence.Reports;
        var modes = new Dictionary<string,ModeActivity>();
        foreach (var rows in reports.GroupBy(p => p.Spot.Mode))
        {
            var sources = string.Join(", ",rows.GroupBy(p => p.Spot.Source).Select(g => $"{g.Key}: {g.Count()}"));
            var latest = rows.First().Spot;
            var detail = $"{band} {rows.Key} reports · {sources}\nLatest: {latest.Tx} → {latest.Rx} · {latest.MHz:0.000##} MHz · {latest.Time:HH:mm} UTC";
            modes[rows.Key] = new(rows.Select(p => p.Station).Distinct().Count(),
                rows.Where(p => p.Direction is "I heard" or "Heard me").Select(p => p.Station).Distinct().Count(),latest.Time,detail);
        }
        return new(band,score,evidence.Nearby,evidence.Beacons,evidence.Personal,
            reports.Max(p => p.Km),reports.FirstOrDefault()?.Spot.Time,modes)
        {
            Reporters=reports.Select(p=>p.Direction=="I heard" ? "Local" : p.Spot.Rx)
                .Where(call=>call!="").Distinct().Count()
        };
    }

    public static Scan Analyze(Selection s, List<Feed> feeds, DateTimeOffset now, Preferences? preferences = null, CancellationToken token=default, bool notificationsOnly=false)
    {
        var interests = new Interests(preferences ?? new(),feeds,now);
        var distances = new ScanDistances(s.Grid);
        // Merge before classification so complementary grids still combine. Preserve
        // first-seen order for equal timestamps without a LINQ group per packet.
        var merged = new Dictionary<(string,string,string,long,double),Spot>();
        foreach (var spot in ResolveCluster(feeds,now))
        {
            token.ThrowIfCancellationRequested();
            var key = spot.Key;
            if (!merged.TryAdd(key,spot)) merged[key] = merged[key].Merge(spot);
        }
        var rules = interests.Options.Popups;
        var earliest = now.AddMinutes(-rules.MaxAgeMinutes);
        var reports = notificationsOnly ? merged.Values.Where(p => p.Time >= earliest) : merged.Values;
        var paths = reports.OrderByDescending(p => p.Time)
            .Select(p => { token.ThrowIfCancellationRequested(); return Classify(s,p,interests,distances); })
            .OfType<PathReport>().ToList();
        var visible = paths.Where(p => s.Modes.Contains(p.Spot.Mode)).ToList();
        var candidates = visible.Where(p => p.Target || p.Dx || p.VhfDistance).ToArray();
        // A direct, located report is stronger evidence than the park grid for the same transmission.
        // Suppress that listing before filtering so it cannot bypass a hidden transmitter location.
        if (interests.Options.HiddenContinents != Continent.None && candidates.Any(p => p.Spot.Source == "POTA"))
        {
            var located = candidates.Where(p => p.Spot.Source != "POTA" && p.Park != null && Position(p.Spot.TxGrid) != null)
                .Select(p => (p.Spot.Tx,p.Band,p.Spot.Mode,p.Spot.Time)).ToHashSet();
            candidates = candidates.Where(p => p.Spot.Source != "POTA" ||
                !located.Contains((p.Spot.Tx,p.Band,p.Spot.Mode,p.Spot.Time))).ToArray();
        }
        var notifications = candidates.Where(p => p.Spot.Time >= earliest &&
                rules.AllowsReceiver(p,s.Grid))
            .Select(rules.Filter).OfType<PathReport>()
            .Where(p => !Continents.Hidden(p,interests.Options.HiddenContinents))
            .DistinctBy(p => (p.AlertCall,p.Band,p.Spot.Mode))
            .OrderByDescending(p => p.Rare).ThenByDescending(p => p.Watch).ThenByDescending(p => p.Expedition).ToArray();
        if (notificationsOnly) return new Scan([],[],[],[],feeds,null,now) { Notifications=notifications };
        var kp = feeds.Select(f => f.CurrentKp(now)).FirstOrDefault(k => k.HasValue);
        var scoring = interests.Options.Scoring;
        // Apply the transmission filter only to Band Activity. Keep personal lists and alerts intact.
        var byBand = paths.Where(p => p.Direction != "Global" && !p.Spot.InferredMode &&
            (!scoring.ExcludeTx || p.Direction!="Heard me")).ToLookup(p => p.Band);
        var evidence = s.Bands.Distinct().Select(b => new BandEvidence(b,byBand[b],now)).ToArray();
        var peak = evidence.Select(b => b.Activity).DefaultIfEmpty().Max();
        var completeWindow = feeds.Any(f => f.Name=="PSK live" && f.Status=="OK" &&
            f.CoverageStart <= now.AddMinutes(-30) && f.LastSuccess >= now.AddMinutes(-3));
        var truncated = feeds.Any(f => f.Name=="PSK live" && f.Incomplete);
        var ranking = BandRank.Sort(evidence.Select(b => RankBand(b,scoring.Apply(b.Score(s.Grid,peak,kp,completeWindow,truncated)))),BandRank.Overall);
        var alerts = candidates.Select(interests.Options.SpotAlerts.Filter).OfType<PathReport>()
            .Where(p => p.Watch || p.Rare || p.SpecialEvent || p.Dx || p.VhfDistance ||
                rules.AllowsReceiver(p,s.Grid) ||
                (p.Expedition && interests.Options.AlwaysShowExpeditionSpots) ||
                (p.Park != null && interests.Options.AlwaysShowPotaSpots))
            .Where(p => !Continents.Hidden(p,interests.Options.HiddenContinents))
            .OrderByDescending(p => p.Spot.Time)
            .ThenByDescending(p => p.Spot.Source != "POTA")
            .ThenByDescending(p => rules.AllowsReceiver(p,s.Grid))
            .DistinctBy(p => (p.AlertCall,p.Band,p.Spot.Mode))
            .OrderByDescending(p => interests.Options.KeepRareOnTop && p.Rare)
            .ThenByDescending(p => p.Spot.Time)
            .ThenByDescending(p => p.Rare)
            .ThenByDescending(p => p.Watch).ThenByDescending(p => p.Expedition).ThenByDescending(p => p.SpecialEvent)
            .ThenByDescending(p => p.VhfDistance).ToArray();
        return new Scan(ranking, alerts, visible.Where(p => p.Direction == "I heard").DistinctBy(p => (p.Station,p.Band,p.Spot.Mode)),
            visible.Where(p => p.Direction == "Heard me").DistinctBy(p => (p.Station,p.Band,p.Spot.Mode)),
            feeds, kp, now) { Notifications=notifications };
    }
}
