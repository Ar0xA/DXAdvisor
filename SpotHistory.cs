// Access under LiveWatch's history lock. Time ordering is independent of packet arrival order.
sealed class SpotHistory(int capacity = 50000)
{
    readonly Dictionary<(string,string,string,long,double),Spot> reports = new();
    readonly Dictionary<string,PriorityQueue<Spot,long>> modes = new();
    DateTimeOffset truncatedUntil;
    public int Merged { get; private set; }
    public int Dropped { get; private set; }
    public bool Incomplete(DateTimeOffset now) => now <= truncatedUntil;

    public void Add(Spot spot,DateTimeOffset now)
    {
        if (!spot.Recent(now) || !Radio.Modes.Contains(spot.Mode)) return;
        if (reports.TryGetValue(spot.Key,out var previous))
        {
            if (previous != spot) reports[spot.Key] = previous.Merge(spot);
            Merged++;
            return;
        }
        if (!modes.TryGetValue(spot.Mode,out var queue)) modes[spot.Mode] = queue = new();
        queue.Enqueue(spot,spot.Time.UtcTicks);
        reports.Add(spot.Key,spot);
        if (reports.Count <= capacity) return;
        Expire(now);
        if (reports.Count <= capacity) return;
        // Keep the shared budget flexible, but shed the busiest mode first.
        var removed = modes.Values.MaxBy(q => q.Count)!.Dequeue();
        reports.Remove(removed.Key);
        var expiry = removed.Time.AddMinutes(30);
        if (expiry > truncatedUntil) truncatedUntil = expiry;
        Dropped++;
    }

    void Expire(DateTimeOffset now)
    {
        foreach (var queue in modes.Values)
            while (queue.TryPeek(out var first,out _) && first.Time < now.AddMinutes(-30))
                reports.Remove(queue.Dequeue().Key);
    }

    public List<Spot> Snapshot(DateTimeOffset now)
    {
        Expire(now);
        return reports.Values.ToList();
    }
}
