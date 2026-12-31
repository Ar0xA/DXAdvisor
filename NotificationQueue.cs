// UI-thread owned. Reconcile pending items with every scan so stale or filtered calls disappear.
sealed class NotificationQueue
{
    readonly Dictionary<(string,string,string),DateTimeOffset> displayed = new();
    readonly Queue<(string,string,string)> pending = new();
    readonly Dictionary<(string,string,string),PathReport> latest = new();
    static (string,string,string) Key(PathReport p) => (p.AlertCall,p.Band,p.Spot.Mode);

    public void Clear(bool resetHistory=false)
    {
        pending.Clear();
        latest.Clear();
        if (resetHistory) displayed.Clear();
    }

    public void Update(Scan scan,PopupRules rules,string grid)
    {
        foreach (var key in displayed.Where(x => x.Value <= scan.Now.AddMinutes(-rules.RepeatMinutes)).Select(x => x.Key).ToArray())
            displayed.Remove(key);
        var eligible = scan.Notifications.Where(p => !displayed.ContainsKey(Key(p)) &&
            rules.AllowsReceiver(p,grid) && rules.Reason(p)!=null).ToDictionary(Key);
        var remaining = pending.Count;
        while (remaining-- > 0)
        {
            var key = pending.Dequeue();
            if (eligible.Remove(key,out var report))
            {
                pending.Enqueue(key);
                latest[key]=report;
            }
            else latest.Remove(key);
        }
        foreach (var (key,report) in eligible)
        {
            latest[key]=report;
            pending.Enqueue(key);
        }
    }

    public PathReport? Next(DateTimeOffset now,PopupRules rules)
    {
        while (pending.TryPeek(out var key))
        {
            var report = latest[key];
            if (report.Spot.Recent(now) && report.Spot.Time >= now.AddMinutes(-rules.MaxAgeMinutes) && rules.Reason(report)!=null)
                return report;
            pending.Dequeue();
            latest.Remove(key);
        }
        return null;
    }

    public void Presented(DateTimeOffset now)
    {
        var key = pending.Dequeue();
        latest.Remove(key);
        displayed[key]=now;
    }
}
