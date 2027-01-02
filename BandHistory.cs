// One latest dashboard observation per UTC minute. Missing samples stay empty.
sealed class BandHistory
{
    readonly Dictionary<string,Dictionary<long,double>> series=new();
    public void Clear() => series.Clear();
    public void Record(DateTimeOffset now,BandRank[] ranks)
    {
        long minute=now.ToUnixTimeSeconds()/60;
        foreach (var rank in ranks)
        {
            if (!series.TryGetValue(rank.Band,out var samples)) series[rank.Band]=samples=new();
            foreach (var key in samples.Keys)
                if (key<=minute-60 || key>minute) samples.Remove(key);
            if (rank.Last!=null) samples[minute]=rank.Score;
        }
    }

    public double?[] Read(string band,DateTimeOffset now)
    {
        var points=new double?[60];
        if (series.TryGetValue(band,out var samples))
            for (int i=0;i<60;i++)
                if (samples.TryGetValue(now.ToUnixTimeSeconds()/60-59+i,out var value)) points[i]=value;
        return points;
    }
}

static class Recommendation
{
    public static string Caution(BandRank rank,DateTimeOffset now,bool incomplete,bool outage)
    {
        if (rank.Last==null) return "No recent reports.";
        if (rank.Last<now.AddMinutes(-10)) return "The newest report is over 10 minutes old.";
        if (incomplete) return "Live history is incomplete.";
        if (outage) return "A regional feed is unavailable. Some reports may be missing.";
        if (rank.Reporters<2) return "Fewer than two distinct receivers reported this band.";
        if (rank.Breakdown.Located is >0 and <5 && rank.Breakdown.Reach>0)
            return "Fewer than five calls have known distances.";
        return "";
    }

    public static string Explain(BandRank rank)
    {
        var b=rank.Breakdown;
        (string Name,double Points)[] reasons=[("Regional activity",b.Activity),("DX reach",b.Reach),
            ("Geographic spread",b.Diversity),("Your station’s reports",b.Personal),
            ("WSPR beacons",b.Beacons),("The recent trend",b.Trend)];
        var top=reasons.MaxBy(x=>x.Points);
        return $"{top.Name} contributes the most ({top.Points:0.#} points before any Kp adjustment).";
    }
}
