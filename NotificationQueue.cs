// UI-thread owned. Reconcile pending items with every scan so stale or filtered calls disappear.
sealed class NotificationQueue
{
    readonly Dictionary<(string,string,string),DateTimeOffset> displayed = new();
    readonly Queue<(string,string,string)> pending = new();
    readonly Dictionary<(string,string,string),PathReport> latest = new();
    DateTimeOffset pausedThrough;
    static (string,string,string) Key(PathReport p) => (p.AlertCall,p.Band,p.Spot.Mode);

    public void Clear(bool resetHistory=false)
    {
        pending.Clear();
        latest.Clear();
        if (resetHistory)
        {
            displayed.Clear();
            pausedThrough = default;
        }
    }

    public void Pause(DateTimeOffset now)
    {
        Clear();
        pausedThrough = now;
    }

    // Build the per-scan lookup on the analysis worker. Only the UI owns
    // pending order and cooldowns, which may change while a scan runs.
    public static Dictionary<(string,string,string),PathReport> Prepare(Scan scan,PopupRules rules,string grid) =>
        scan.Notifications.Where(p => rules.AllowsReceiver(p,grid) && rules.Reason(p)!=null).ToDictionary(Key);

    public void Update(Scan scan,PopupRules rules,string grid) => Update(scan.Now,rules,Prepare(scan,rules,grid));

    public void Update(DateTimeOffset now,PopupRules rules,Dictionary<(string,string,string),PathReport> eligible)
    {
        foreach (var key in displayed.Where(x => x.Value <= now.AddMinutes(-rules.RepeatMinutes)).Select(x => x.Key).ToArray())
            displayed.Remove(key);
        var remaining = pending.Count;
        while (remaining-- > 0)
        {
            var key = pending.Dequeue();
            if (eligible.Remove(key,out var report) && report.Spot.Time > pausedThrough && !displayed.ContainsKey(key))
            {
                pending.Enqueue(key);
                latest[key]=report;
            }
            else latest.Remove(key);
        }
        foreach (var (key,report) in eligible)
        {
            if (report.Spot.Time <= pausedThrough || displayed.ContainsKey(key)) continue;
            latest[key]=report;
            pending.Enqueue(key);
        }
    }

    public PathReport? Next(DateTimeOffset now,PopupRules rules)
    {
        while (pending.TryPeek(out var key))
        {
            var report = latest[key];
            if (!displayed.ContainsKey(key) && report.Spot.Recent(now) &&
                report.Spot.Time >= now.AddMinutes(-rules.MaxAgeMinutes) && rules.Reason(report)!=null)
                return report;
            pending.Dequeue();
            latest.Remove(key);
        }
        return null;
    }

    public bool CanFallback(PathReport report,DateTimeOffset now,PopupRules rules) =>
        !rules.Quiet(now.LocalDateTime.TimeOfDay) && Next(now,rules) == report;

    public void Presented(PathReport report,DateTimeOffset now)
    {
        // A scan can withdraw or reorder the queue while the desktop is replying.
        // Leave any other head intact. Next skips a requeued copy of this key.
        var key = Key(report);
        if (pending.TryPeek(out var head) && head == key)
        {
            pending.Dequeue();
            latest.Remove(key);
        }
        displayed[key]=now;
    }
}
