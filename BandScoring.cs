enum BandTrend { Unknown, Rising, Stable, Falling }

record BandScore(double Activity,double Reach,double Diversity,double Personal,double Beacons,double Trend,
    bool Disturbed,int DxCalls,int Located,int? ReachKm,int Continents,int Fields,int Directions,
    int Recent,int Previous,BandTrend Change)
{
    public const int ActivityLimit = 35, BeaconLimit = 5;
    public double Total => Math.Round((Activity+Reach+Diversity+Personal+Beacons+Trend)*(Disturbed ? .9 : 1),2);
    public string Arrow => Change switch
    {
        BandTrend.Rising => "↑", BandTrend.Stable => "→", BandTrend.Falling => "↓", _ => "—"
    };
}

// One input per band. Calls count once per group, even when heard on several modes.
sealed class BandEvidence
{
    public string Band { get; }
    public PathReport[] Reports { get; }
    public int Nearby { get; }
    public int Beacons { get; }
    public int Personal { get; }
    public double Activity { get; }
    readonly int previous;
    readonly int recent;
    readonly double beaconWeight, personalWeight;
    readonly PathReport[] located;
    readonly DateTimeOffset now;

    public BandEvidence(string band,IEnumerable<PathReport> reports,DateTimeOffset now)
    {
        Band = band;
        Reports = reports.ToArray(); // newest first
        this.now = now;
        var regional = Reports.Where(p => p.Direction.StartsWith("Nearby") && p.Station.Length > 0).ToArray();
        var area = regional.Where(p => p.Spot.Mode != "WSPR").ToArray();
        var calls = area.DistinctBy(p => p.Station).ToArray();
        Nearby = calls.Length;
        Activity = calls.Sum(Weight);
        var beacons = Reports.Where(p => p.Spot.Mode == "WSPR" && p.Station.Length > 0).DistinctBy(p => p.Station).ToArray();
        Beacons = beacons.Length;
        beaconWeight = beacons.Sum(Weight);
        var own = Reports.Where(p => p.Spot.Mode != "WSPR" && p.Station.Length > 0 && (p.Direction is "I heard" or "Heard me")).DistinctBy(p => p.Station).ToArray();
        Personal = own.Length;
        personalWeight = own.Sum(Weight);
        // Use the latest located report per call. Unknown paths are not short paths.
        located = Reports.Where(p => p.Spot.Mode != "WSPR" && p.Km.HasValue && p.Station.Length > 0)
            .DistinctBy(p => p.Station).OrderBy(p => p.Km).ToArray();
        var split = now.AddMinutes(-15);
        recent = calls.Count(p => p.Spot.Time >= split);
        previous = area.Where(p => p.Spot.Time < split).Select(p => p.Station).Distinct().Count();
    }

    double Weight(PathReport p) => Math.Pow(.5,Math.Max(0,(now-p.Spot.Time).TotalMinutes)/12);

    static int Sector((double Lat,double Lon) origin,(double Lat,double Lon) target)
    {
        const double rad = Math.PI/180;
        var delta = (target.Lon-origin.Lon)*rad;
        var y = Math.Sin(delta)*Math.Cos(target.Lat*rad);
        var x = Math.Cos(origin.Lat*rad)*Math.Sin(target.Lat*rad) -
            Math.Sin(origin.Lat*rad)*Math.Cos(target.Lat*rad)*Math.Cos(delta);
        return ((int)Math.Floor(Math.Atan2(y,x)/(45*rad)+.5)+8)%8;
    }

    public BandScore Score(string home,double peak,double? kp,bool completeWindow,bool truncated)
    {
        // A square-root ratio preserves differences between busy bands without letting
        // raw volume dominate DX. The floor limits the reward for a handful of calls.
        var activity = BandScore.ActivityLimit*Math.Sqrt(Activity/Math.Max(20,peak));
        var vhf = Radio.Bands[Band].Low >= 50;
        int threshold = vhf ? 300 : 1500;
        var dx = located.Where(p => p.Km >= threshold).ToArray();
        int? reach = located.Length == 0 ? null : located[(int)Math.Ceiling(.9*located.Length)-1].Km;
        // Dampen reach and diversity for small samples and old observations.
        var confidence = located.Sum(Weight)/Math.Max(5,located.Length);
        var distance = 10*(1-Math.Exp(-dx.Sum(Weight)/10)) + confidence*(
            8*Math.Min(1,(reach ?? 0)/(threshold*5.0)) + 7.0*dx.Length/Math.Max(1,located.Length));
        var continents = new HashSet<Continent>();
        var fields = new HashSet<string>();
        var directions = new HashSet<int>();
        var origin = Radio.Position(home);
        foreach (var report in located)
        {
            var grid = report.Station == report.Spot.Tx ? report.Spot.TxGrid : report.Spot.RxGrid;
            if (Radio.Position(grid) is not {} point) continue;
            var continent = Continents.Identify(report.Station,grid);
            if (continent != Continent.None) continents.Add(continent);
            fields.Add(grid[..2]);
            if (origin.HasValue && report.Km > 0) directions.Add(Sector(origin.Value,point));
        }
        var diversity = confidence*(7*Math.Min(1,continents.Count/5.0) +
            4*Math.Min(1,fields.Count/10.0) + 4*directions.Count/8.0);
        var change = BandTrend.Unknown;
        double trend = 0;
        // Do not mistake a newly connected feed with no prior data for an opening.
        if (!truncated && (previous > 0 || completeWindow) && Math.Max(recent,previous) >= 5)
        {
            var delta = (recent-previous)/(double)Math.Max(recent,previous);
            change = delta >= .2 ? BandTrend.Rising : delta <= -.2 ? BandTrend.Falling : BandTrend.Stable;
            trend = 5*(1+delta);
        }
        return new(activity,distance,diversity,10*(1-Math.Exp(-personalWeight/4)),BandScore.BeaconLimit*(1-Math.Exp(-beaconWeight/4)),
            trend,kp >= 5 && Radio.Bands[Band].Low < 30,dx.Length,located.Length,reach,continents.Count,fields.Count,
            directions.Count,recent,previous,change);
    }
}
