record HfRating(string Band,string Day,string Night);

record Feed(string Name, DateTimeOffset Checked, List<Spot> Spots, string Status = "OK", double? Kp = null,
    List<Expedition>? Calendar = null, List<Activation>? Schedule = null)
{
    public HfRating[] Hf { get; init; } = [];
    public bool HasOutlook(DateTimeOffset now) => Hf.Length>0 &&
        Observed>now.AddHours(-6) && Observed<=now.AddMinutes(1);
    public bool FullOutlook => Hf.Length==4 && Hf.All(r=>r.Day!="—" && r.Night!="—");
    public DateTimeOffset? LastSuccess { get; init; }
    public DateTimeOffset? Observed { get; init; }
    public DateTimeOffset? NextCheck { get; init; }
    public string? RetryKind { get; init; }
    public int ServerFailures { get; init; }
    public string Detail { get; init; } = "";
    public DateTimeOffset? CoverageStart { get; init; }
    public bool Incomplete { get; init; }
    public int Skipped { get; init; }

    // Wake at the earliest service deadline, including normal polls that would
    // otherwise slip a full minute when a sibling request takes longer.
    public static DateTimeOffset NextCollection(IEnumerable<Feed> reports,DateTimeOffset now)
    {
        var next = now.AddMinutes(1);
        foreach (var report in reports)
            if (report.NextCheck is {} due && due < next)
                next = due < now.AddSeconds(5) ? now.AddSeconds(5) : due;
        return next;
    }

    public static bool Recent(DateTimeOffset time, DateTimeOffset now) =>
        time >= now.AddMinutes(-30) && time <= now.AddMinutes(1);

    public bool CalendarValid(DateTimeOffset now) =>
        Calendar != null && (LastSuccess ?? Checked) >= now.AddHours(-36);

    public double? CurrentKp(DateTimeOffset now) =>
        Kp is >= 0 and <= 9 && (Observed ?? Checked) >= now.AddHours(-6) &&
        (Observed ?? Checked) <= now.AddMinutes(1) ? Kp : null;

    public Health HealthAt(DateTimeOffset now)
    {
        var success = LastSuccess ?? (Name != "PSK live" && Status == "OK" && Checked != default ? Checked : (DateTimeOffset?)null);
        var latest = Observed;
        int valid = 0, future = 0;
        foreach (var spot in Spots)
        {
            if (spot.Time > now.AddMinutes(1)) { future++; continue; }
            if (!latest.HasValue || spot.Time > latest) latest = spot.Time;
            if (spot.Recent(now)) valid++;
        }

        string state = Status;
        string message = Detail;
        bool warning = Status != "OK" && Status != "Connecting" && Status != "Queued";
        var usable = valid > 0;
        if (Schedule != null)
        {
            usable = success >= now.AddHours(-1);
            message += usable ? $"  {Schedule.Count} scheduled activations." : "  Schedule over an hour old.";
            if (!usable && !warning) state = "Stale";
        }
        else if (Calendar != null)
        {
            usable = CalendarValid(now);
            message += usable ? $"  {Expedition.ActiveCalls([this],now).Length} scheduled calls today." : "  Calendar over 36 h old. Matching paused.";
            if (!usable && !warning) state = "Stale";
        }
        else if (Kp != null)
        {
            usable = CurrentKp(now) != null;
            message += usable ? $"  Kp {Kp:0.0}" : "  Kp excluded from ranking.";
            if (!usable && !warning) state = "Stale";
        }
        else
        {
            if (Status == "OK" && valid == 0)
                state = latest != null ? "Stale" : future > 0 ? "Clock error" : "No reports";
            if (Name == "PSK live" && Status == "OK" && (success ?? Checked) < now.AddMinutes(-3))
                state = "Quiet";
            else if (Name == "PSK live" && state == "No reports") state = "Listening";
            if (valid > 0 || Status == "OK") message += $"  {valid:N0} recent reports.";
            if (future > 0) message += $"  {future} future timestamps excluded.";
        }
        if (Skipped > 0) message += $"  {Skipped} invalid records skipped.";
        if (warning && usable) message += "  Using cached data.";
        if (warning && !usable && success != null && latest < now.AddMinutes(-30) && Kp == null) message += "  Cached reports expired.";
        if (state == "Quiet") message += "  Connected, no recent packets.";
        if (state == "Stale" && Schedule == null && Calendar == null && Kp == null) message += "  No reports within 30 min.";
        if (state == "OK" && (Incomplete || Skipped > 0 || future > 0)) state = "Partial";
        if (state == "OK" && NextCheck != null && NextCheck < now.AddMinutes(-2)) state = "Overdue";
        warning |= state is "Stale" or "Quiet" or "Partial" or "Clock error" or "Overdue";
        if (state == "No reports") message = "No spots returned.";
        return new(Name,state,warning,usable,Checked,success,latest,NextCheck,message.Trim(),RetryKind);
    }
}

record Health(string Name,string State,bool Warning,bool Usable,DateTimeOffset Checked,DateTimeOffset? Success,
    DateTimeOffset? Latest,DateTimeOffset? Next,string Description,string? RetryKind=null)
{
    // Only add placeholders for sources that have no cached result yet.
    public static void AddPending(List<Health> health,Sources sources,Selection station)
    {
        void Pending(bool enabled,string name)
        {
            if (enabled && !health.Any(h => h.Name == name))
                health.Add(new Health(name,"Checking",false,false,default,null,null,null,""));
        }
        Pending(sources.Psk,"PSK grid");
        Pending(sources.Psk && station.Call!="","PSK station");
        Pending(sources.Wspr,"WSPR");
        Pending(sources.Rbn,"RBN sample");
        Pending(sources.Rbn && station.Call!="","RBN station");
        Pending(sources.Cluster,"DX Cluster");
        Pending(sources.HamCluster,"HamQTH Cluster");
        Pending(sources.HamRbn,"HamQTH RBN");
        Pending(sources.Pota,"POTA");
        Pending(sources.Pota,"POTA schedule");
        Pending(sources.Calendar,"HamDXMap");
        Pending(sources.Log,"WSJT-X");
        Pending(sources.Noaa && !health.Any(h => h.Name is "NOAA 1-minute estimate" or "W5MMW"),"NOAA");
    }

    public string Times(DateTimeOffset now)
    {
        if (State == "Checking") return "Waiting for a response…";
        string Stamp(DateTimeOffset? value) => value == null || value == default(DateTimeOffset) ? "—" :
            value.Value.UtcDateTime.Date == now.UtcDateTime.Date ? value.Value.UtcDateTime.ToString("HH:mm:ss") : value.Value.UtcDateTime.ToString("dd MMM HH:mm");
        var check = Name == "PSK live" ? "Connection" : "Checked";
        var ok = Name == "PSK live" ? "Last packet" : "Last success";
        var next = Next.HasValue ? "    ·    Next check "+Stamp(Next) : "";
        if (Next is {} due && (RetryKind != null || State is "Rate limited" or "Timeout" or "Reconnecting" || State.StartsWith("HTTP ")))
        {
            var seconds = Math.Max(0,(int)Math.Min(int.MaxValue,Math.Ceiling((due-now).TotalSeconds)));
            next = $"    ·    {RetryKind ?? State} retry in {seconds/60:00}:{seconds%60:00} ({Stamp(Next)} UTC)";
        }
        return $"{check} {Stamp(Checked)}    ·    {ok} {Stamp(Success)}    ·    Latest data {Stamp(Latest)}"+next;
    }
}
