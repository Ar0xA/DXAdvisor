static class StabilityChecks
{
    sealed class DelayedHandler : HttpMessageHandler
    {
        public int RbnRequests;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if (request.RequestUri!.Host=="activities.carrierwave.app")
            {
                Interlocked.Increment(ref RbnRequests);
                await Task.Delay(Timeout.Infinite,token);
            }
            return new(System.Net.HttpStatusCode.OK) { Content=new StringContent("""{"spots":[]}""") };
        }
    }

    static async Task CheckCancellation(Selection station,Action<bool,string> check)
    {
        using var handler = new DelayedHandler();
        using var stop = new CancellationTokenSource();
        var feeds = new Feeds(handler);
        var prefs = new Preferences { Sources=new(false,false,false,false,true,false,false,false,true) };
        var ready = new TaskCompletionSource<Feed>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = feeds.Read(station,null,prefs,token:stop.Token,publish:f=>ready.TrySetResult(f));
        var fast = await ready.Task.WaitAsync(TimeSpan.FromSeconds(2));
        check(fast.Name=="DX Cluster" && !pending.IsCompleted,"a healthy feed publishes while RBN is stalled");
        stop.Cancel();
        try { await pending.WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (OperationCanceledException) { }
        var next = await feeds.Read(station,null,prefs with { Sources=prefs.Sources with { Rbn=false } })
            .WaitAsync(TimeSpan.FromSeconds(2));
        check(pending.IsCanceled && handler.RbnRequests==1 && next.Single().Name=="DX Cluster",
            "cancelling a session stops the HTTP request and prevents queued station lookups");
    }

    public static void Run(Action<bool,string> check)
    {
        var now = DateTimeOffset.Parse("2026-12-31T14:30:00Z");
        var station = new Selection("JO32AA","PD3AN",["40m","20m"],["FT4","FT8","JS8","PSK31"],[],4000,false);
        var spot = new Spot(now,7.0475,"FT4","K1ABC","PA1RX","FN42","JO32AA");
        Scan Analyze(params Spot[] spots) => Radio.Analyze(station,[new("test",now,[..spots])],now);
        var txOnly = spot with { RxGrid="",Snr=-9 };
        var rxOnly = spot with { TxGrid="",Source="RBN" };
        foreach (var scan in new[]{Analyze(txOnly,rxOnly),Analyze(rxOnly,txOnly)})
            check(scan.Ranking.First().Calls("FT4")==1 && scan.Alerts.Single().Spot is { Snr:-9,TxGrid:"FN42",RxGrid:"JO32AA" },
                "complementary duplicate reports retain both grids and SNR regardless of order");
        var watched = station with { Watch=[spot.Tx] };
        var old = spot with { Time=now.AddMinutes(-18),Rx="PA2RX" };
        var fresh = spot with { TxGrid="JO22" };
        var listing = spot with { Source="POTA",Park="US-1234",Rx="",RxGrid="",TxGrid="" };
        var parkScan = Radio.Analyze(station,[new("POTA",now,[listing]),new("test",now,[old])],now);
        check(parkScan.Notifications.Single().Spot==listing &&
            Radio.Analyze(watched,[new("test",now,[old,fresh])],now).Notifications.Single().Spot==fresh,
            "older DX and receiver reports cannot suppress fresh watch and POTA popups");
        var localOnly = new Preferences { Popups=new(Scope:ReceiverScope.MyGrid) };
        var outside = spot with { RxGrid="FN31",Park="US-1234" };
        var overlap = Radio.Analyze(watched,[new("test",now,[outside])],now,localOnly);
        check(overlap.Alerts.Single().Watch && overlap.Notifications.Length==0 &&
            !Radio.Analyze(station,[new("test",now,[outside])],now,localOnly).Alerts.Any(),
            "an additional park label does not hide watched calls or bypass popup receiver limits");
        var packet = System.Text.Encoding.UTF8.GetBytes("""{"t":1700000000,"f":7078000,"sc":"K1ABC","md":"js8call"}""");
        check(LiveWatch.Parse(packet).Mode=="JS8" && Radio.NormalizeMode(" bpsk31 ")=="PSK31" &&
            Radio.NormalizeMode("QPSK31")=="QPSK31" && Radio.NormalizeMode("usb")=="SSB" &&
            LogFile.Parse("261231_011515 14.074 Rx JS8CALL -12 0.1 412 CQ JA1ABC PM95")?.Mode=="JS8",
            "shared mode aliases across live and local reports");
        var history = new SpotHistory(4);
        history.Add(txOnly,now);
        history.Add(rxOnly,now);
        for (int i=0;i<10;i++) history.Add(spot with { Mode="FT8",Tx="W"+i+"ABC",Time=now.AddMinutes(-i) },now);
        var retained = history.Snapshot(now);
        check(retained.Count==4 && history.Merged==1 && history.Dropped==7 && history.Incomplete(now) &&
            retained.Single(p => p.Mode=="FT4").RxGrid==spot.RxGrid && retained.Any(p => p.Tx=="W0ABC"),
            "bounded live history merges duplicates and protects quiet modes under load");
        check(history.Snapshot(now.AddMinutes(31)).Count==0 && !history.Incomplete(now.AddMinutes(31)),
            "out-of-order live reports expire and history warning clears");
        CheckCancellation(station,check).GetAwaiter().GetResult();
        var queue = new NotificationQueue();
        var batch = Analyze(spot,spot with { Tx="K2ABC" });
        var rules = new PopupRules();
        queue.Update(batch,rules,station.Grid);
        var first = queue.Next(now,rules)!;
        queue.Presented(now);
        queue.Update(batch,rules,station.Grid);
        check(queue.Next(now,rules) is {} second && first.AlertCall!=second.AlertCall,
            "only the displayed call enters notification cooldown");
        check(queue.Next(now.AddMinutes(11),rules)==null,"queued spots expire before presentation");
        queue.Update(batch,rules,station.Grid);
        queue.Update(Analyze(),rules,station.Grid);
        check(queue.Next(now,rules)==null,"withdrawn notifications leave the queue");
        var partial = DXAdvisor.SettingsStore.Parse("""{"Station":{"Grid":"JO32","Demo":false},"Path":""}""",station);
        check(partial?.Station.Valid()==true && partial.Station.Watch.Length==0 && partial.Station.Call=="",
            "partial settings recover missing selections without inventing a callsign");
        var dir = Directory.CreateTempSubdirectory("DXAdvisor-check-");
        try
        {
            var path = Path.Combine(dir.FullName,"station.json");
            DXAdvisor.SettingsStore.Save(path,partial!);
            DXAdvisor.SettingsStore.Save(path,partial! with { Notifications=true });
            File.WriteAllText(path,"{invalid");
            var restored = DXAdvisor.SettingsStore.Load(path,station,out var recovered);
            check(recovered && restored?.Station.Grid=="JO32","corrupt primary settings recover from last valid backup");
            DXAdvisor.SettingsStore.Save(path,restored!);
            check(DXAdvisor.SettingsStore.Load(path,station,out recovered)!=null && !recovered &&
                File.ReadAllText(path+".bak").Contains("JO32"),"saving after recovery preserves valid backup");
        }
        finally { dir.Delete(true); }
        var live = new Feed("PSK live",now,Enumerable.Range(0,8).Select(i => spot with { Tx="F"+i+"DX" }).ToList())
            { CoverageStart=now.AddMinutes(-31),LastSuccess=now };
        BandTrend Trend(Feed feed) => Radio.Analyze(station,[feed],now).Ranking.First().Breakdown.Change;
        check(Trend(live)==BandTrend.Rising && Trend(live with { CoverageStart=now.AddMinutes(-5) })==BandTrend.Unknown &&
            Trend(live with { Incomplete=true })==BandTrend.Unknown && Trend(live with { Status="Reconnecting" })==BandTrend.Unknown,
            "zero-to-active trend requires continuous untruncated coverage, not a cold start");
        // Next check
    }
}
