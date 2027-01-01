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

    static void CheckWatchAlerts(Selection station,Spot spot,Action<bool,string> check)
    {
        if (!DXAdvisor.WatchEntries.ParseWatch("K1ABC, JA1*",out var calls,out var error) ||
            !DXAdvisor.WatchEntries.ParseRare("HV0A\n3Y0* | Bouvet Island",out var rare,out error))
            throw new Exception(error);
        var saved = new DXAdvisor.WatchEntries(calls,rare,true).Apply(new(station,"",true));
        var restored = DXAdvisor.SettingsStore.Parse(System.Text.Json.JsonSerializer.Serialize(saved),station)!;
        var now = spot.Time;
        var reports = new Feed("test",now,new[]{"K1ABC","JA1XYZ","HV0A","3Y0ABC"}
            .Select(call => spot with { Tx=call, TxGrid="JO22" }).ToList());
        foreach (bool watch in new[]{false,true})
        foreach (bool rareStations in new[]{false,true})
        {
            var options = restored.Options with
            {
                SpotAlerts=new(Watch:watch,Rare:rareStations),
                Popups=new(Watch:!watch,Rare:!rareStations)
            };
            var scan = Radio.Analyze(restored.Station,[reports],now,options);
            var queue = new NotificationQueue();
            queue.Update(scan,options.Popups,station.Grid);
            var shown = new List<string>();
            while (queue.Next(now,options.Popups) is {} next)
            {
                shown.Add(options.Popups.Reason(next)!);
                queue.Presented(next,now);
            }
            check(scan.Alerts.Count(p => p.Tag=="WATCH")== (watch ? 2 : 0) &&
                scan.Alerts.Count(p => p.Tag=="RARE")== (rareStations ? 2 : 0) &&
                shown.Count(reason => reason=="Watchlist")== (watch ? 0 : 2) &&
                shown.Contains("Rare station")==!rareStations && shown.Contains("Rare · Bouvet Island")==!rareStations,
                $"saved calls and prefixes reach independent dashboard and popup lists (watch {watch}, rare {rareStations})");
        }
    }

    static void CheckDelivery(Selection station,Spot spot,Action<bool,string> check)
    {
        var now = spot.Time;
        var rules = new PopupRules(RepeatMinutes:1);
        var queue = new NotificationQueue();
        var batch = Radio.Analyze(station,[new("test",now,[spot,spot with { Tx="K2ABC" }])],now);
        queue.Update(batch,rules,station.Grid);
        var first = queue.Next(now,rules)!;
        var second = batch.Notifications.Single(p => p != first);
        queue.Clear();
        queue.Update(batch,rules,station.Grid);
        check(queue.CanFallback(first,now,rules),"cancelling an unconfirmed request leaves the call eligible");
        var local = now.LocalDateTime;
        var quiet = rules with { QuietFrom=local.TimeOfDay,QuietUntil=local.AddHours(1).TimeOfDay };
        check(!queue.CanFallback(first,now,quiet),"quiet hours beginning during delivery block a delayed fallback");
        queue.Update(batch with { Notifications=[second] },rules,station.Grid);
        check(!queue.CanFallback(first,now,rules),"a withdrawn report cannot trigger a delayed fallback");
        queue.Update(batch,rules,station.Grid);
        var accepted = now.AddSeconds(4);
        queue.Presented(first,accepted);
        check(queue.Next(accepted,rules)==second,"a late desktop reply leaves the new queue head intact");
        queue.Presented(second,accepted);
        check(queue.Next(accepted,rules)==null,"a requeued copy cannot duplicate a desktop notification");
        queue.Update(batch with { Now=now.AddMinutes(1) },rules,station.Grid);
        check(queue.Next(now.AddMinutes(1),rules)==null,"repeat interval starts at acceptance time");
        queue.Update(batch with { Now=accepted.AddMinutes(1) },rules,station.Grid);
        check(queue.Next(accepted.AddMinutes(1),rules)==first,"the call becomes eligible at the repeat boundary");
        var replacement = first with { Spot=first.Spot with { Rx="PA9RX" } };
        queue.Update(batch with { Notifications=[replacement] },rules,station.Grid);
        check(!queue.CanFallback(first,accepted.AddMinutes(1),rules) &&
            queue.CanFallback(replacement,accepted.AddMinutes(1),rules),"a changed receiver replaces stale fallback text");
        check(!queue.CanFallback(replacement,now.AddMinutes(11),rules),"a delayed fallback respects maximum spot age");
    }

    static void CheckBurst(Selection station,Spot spot,Action<bool,string> check)
    {
        var now = spot.Time;
        var watched = station with { Watch=["K1ABC"] };
        var reports = Enumerable.Range(0,120).Select(i => spot with { Tx=$"W{i%10}A{i/10}" }).ToList();
        reports.AddRange([spot,spot with { Mode="FT8" },spot with { MHz=14.080 },spot with { Tx="HV0A" }]);
        var prefs = new Preferences { Rare=[new("HV0A","Test")] };
        var rules = prefs.Popups;
        var queue = new NotificationQueue();
        var batch = Radio.Analyze(watched,[new("test",now,reports)],now,prefs);
        var background = Radio.Analyze(watched,[new("test",now,reports)],now,prefs,notificationsOnly:true);
        check(!background.Ranking.Any() && !background.Alerts.Any() &&
            background.Notifications.SequenceEqual(batch.Notifications),
            "minimized scans skip dashboard work and retain identical notification candidates");
        queue.Update(batch,rules,station.Grid);
        var rare = queue.Next(now,rules)!;
        check(rare.Rare && batch.Alerts.Count()==124,"a mixed burst keeps every dashboard spot with RARE queued first");
        queue.Presented(rare,now);
        reports.Add(spot with { Tx="JA1NEW",Time=now.AddSeconds(1) });
        foreach (var pinned in new[]{false,true})
        {
            batch = Radio.Analyze(watched,[new("test",now,reports)],now.AddSeconds(1),prefs with { KeepRareOnTop=pinned });
            check(batch.Alerts.Count()==125 && batch.Alerts.First().AlertCall==(pinned ? "HV0A" : "JA1NEW") &&
                batch.Alerts.Any(p => p.AlertCall=="JA1NEW"),$"fresh DX remains visible after RARE (pinning {pinned})");
        }
        var shown = new HashSet<(string,string,string)>();
        for (var i=1;i<=124;i++)
        {
            var time = now.AddSeconds(3*i);
            queue.Update(batch with { Now=time },rules,station.Grid);
            if (queue.Next(time,rules) is not {} next) break;
            shown.Add((next.AlertCall,next.Band,next.Spot.Mode));
            queue.Presented(next,time);
        }
        check(shown.Count==124 && shown.Count(k=>k.Item1=="K1ABC")==3 && shown.Any(k=>k.Item1=="JA1NEW") &&
            shown.All(k=>k.Item1!="HV0A") && queue.Next(now.AddMinutes(7),rules)==null,
            "repeated scans drain a mixed burst once per call, band and mode after RARE");
        queue.Clear(true);
        queue.Update(batch,rules,station.Grid);
        queue.Pause(now);
        queue.Update(batch,rules,station.Grid);
        var resumed = queue.Next(now.AddSeconds(1),rules)!;
        queue.Presented(resumed,now.AddSeconds(1));
        check(resumed.AlertCall=="JA1NEW" && queue.Next(now.AddSeconds(1),rules)==null &&
            batch.Alerts.Count()==125,"fullscreen pause drops the backlog but keeps dashboard spots and newer pop-ups");
    }

    static void CheckHistoryLoad(Selection station,Spot spot,Action<bool,string> check)
    {
        var now = spot.Time;
        var history = new SpotHistory();
        history.Add(spot,now);
        for (int i=0;i<52000;i++)
        {
            // Reverse the order within each minute and replay every tenth packet.
            var report = spot with { Mode="FT8",Tx=$"W{i%10}A{i/10}",Time=now.AddSeconds(-(i%60)) };
            history.Add(report,now);
            if (i%10==0) history.Add(report,now);
        }
        var retained = history.Snapshot(now);
        check(retained.Count==50000 && history.Merged==5200 && history.Dropped==2001 &&
            retained.Contains(spot) && history.Incomplete(now),"full live history preserves quiet modes and counts duplicate and evicted packets");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var scan = Radio.Analyze(station,[new("PSK live",now,retained) { Incomplete=true }],now);
        timer.Stop();
        check(scan.Notifications.Length==50000 && scan.Alerts.Count()==50000,
            $"full live history reaches both alert destinations (analysis {timer.ElapsedMilliseconds} ms)");
        check(history.Snapshot(now.AddMinutes(31)).Count==0 && !history.Incomplete(now.AddMinutes(31)),
            "a full live history and its truncation warning expire after silence");
    }

    static void CheckSources(Selection station,DateTimeOffset now,Action<bool,string> check)
    {
        var wspr = Feeds.ParseWspr($$"""
            {"data":[null,{"ts":-1},{"ts":{{now.ToUnixTimeSeconds()}},"frequency":"14095600",
            "tx_sign":"k1abc","rx_sign":"PA2RX","rx_loc":"JO32","snr":null}]}
            """);
        check(wspr.Spots.Single() is { Tx:"K1ABC",Snr:null } && wspr.Skipped==2 &&
            wspr.HealthAt(now) is { State:"Partial",Usable:true,Warning:true },
            "WSPR retains good reports alongside malformed packets and missing SNR");
        var rbn = Feeds.ParseRbn($$"""
            {"spots":[{},{"timestamp":"{{now:O}}","frequency":"NaN","mode":"CW","callsign":"W1A","spotter":"K1ABC"},
            {"timestamp":"{{now:O}}","frequency":"7012.6","mode":"cw","callsign":"K1ABC","spotter":"PA2RX","snr":"7"}]}
            """);
        check(rbn.Spots.Single() is { Mode:"CW",Snr:7,MHz:7.0126 } && rbn.Skipped==2 &&
            rbn.HealthAt(now).State=="Partial","RBN reports partial data without dropping usable spots");
        bool Invalid(Func<Feed> parse)
        {
            try { parse(); return false; }
            catch (FormatException) { return true; }
        }
        check(Invalid(()=>Feeds.ParseWspr("""{"data":[{}]}""")) && Invalid(()=>Feeds.ParseRbn("""{"spots":[null]}""")),
            "fully invalid responses still trigger cached-data recovery");
        var fast = new Feed("PSK grid",now,[]) { NextCheck=now.AddSeconds(35) };
        var slow = new Feed("RBN sample",now,[]) { NextCheck=now.AddMinutes(2) };
        check(Feed.NextCollection([slow,fast],now)==now.AddSeconds(35) &&
            Feed.NextCollection([slow],now)==now.AddMinutes(1) &&
            Feed.NextCollection([fast with { NextCheck=now.AddSeconds(-1) }],now)==now.AddSeconds(5),
            "earliest poll deadline wins without looping on overdue responses");
        var sources = new Sources(false,true,false,true,true,false,false,false,false);
        List<Health> health = [fast.HealthAt(now),new Feed("W5MMW",now,[],Kp:2).HealthAt(now)];
        Health.AddPending(health,sources,station with { Call="" });
        check(health.Count==3 && health.Single(h=>h.State=="Checking") is {Name:"RBN sample",Warning:false} &&
            health.Last().Times(now).Contains("Waiting"),"pending sources are visible without duplicating a weather fallback");
    }

    public static void Run(Action<bool,string> check)
    {
        var now = DateTimeOffset.Parse("2026-12-31T14:30:00Z");
        var station = new Selection("JO32AA","PD3AN",["40m","20m"],["FT4","FT8","JS8","PSK31"],[],4000,false);
        var spot = new Spot(now,7.0475,"FT4","K1ABC","PA1RX","FN42","JO32AA");
        check(Radio.Position("JO32AA22")==Radio.Position("JO32AA") && Radio.Position("RR99XX")!=null &&
            new[]{"JO3","SS00","JO32YY","JO32AA22x","JO32AAxx","jo32","JO٣٢","JO32 "}.All(g=>Radio.Position(g)==null),
            "fast locator parsing preserves cell centres and rejects invalid grids");
        CheckWatchAlerts(station,spot,check);
        CheckDelivery(station,spot,check);
        CheckSources(station,now,check);
        CheckBurst(station,spot,check);
        CheckHistoryLoad(station,spot,check);
        Scan Analyze(params Spot[] spots) => Radio.Analyze(station,[new("test",now,[..spots])],now);
        var txOnly = spot with { RxGrid="",Snr=-9 };
        var rxOnly = spot with { TxGrid="",Source="RBN" };
        foreach (var scan in new[]{Analyze(txOnly,rxOnly),Analyze(rxOnly,txOnly)})
            check(scan.Ranking.First().Calls("FT4")==1 && scan.Alerts.Single().Spot is { Snr:-9,TxGrid:"FN42",RxGrid:"JO32AA" },
                "complementary duplicate reports retain both grids and SNR regardless of order");
        var watched = station with { Watch=[spot.Tx] };
        var allBands = watched with { Bands=["40m","2m","70cm"] };
        var distantSpots = new Feed("test",now,[spot,spot with { Tx="K2ABC" },
            spot with { Tx="K3ABC", MHz=144.174 },spot with { Tx="K4ABC", MHz=432.174 }]);
        var distancesOn = Radio.Analyze(allBands,[distantSpots],now);
        var muted = new Preferences { SpotAlerts=new(Dx:false,TwoMeters:false,SeventyCm:false),
            Popups=new(Dx:false,TwoMeters:false,SeventyCm:false) };
        var distancesOff = Radio.Analyze(allBands,[distantSpots],now,muted);
        check(distancesOn.Alerts.Count()==4 && distancesOn.Notifications.Length==4 &&
            distancesOff.Alerts.Single() is { Watch:true, Dx:false } &&
            distancesOff.Notifications.Single() is { Watch:true, Dx:false } &&
            distancesOn.Ranking.Select(b => b.Score).SequenceEqual(distancesOff.Ranking.Select(b => b.Score)),
            "disabling all distance triggers preserves watch matches and scores");
        var popupOnly = Radio.Analyze(allBands,[distantSpots],now,muted with { Popups=new() });
        var spotOnly = Radio.Analyze(allBands,[distantSpots],now,muted with { SpotAlerts=new() });
        check(popupOnly.Alerts.Count()==1 && popupOnly.Notifications.Length==4 &&
            spotOnly.Alerts.Count()==4 && spotOnly.Notifications.Length==1,"independent distance alert columns");
        var withWspr = watched with { Modes=["FT4","WSPR"] };
        var beacon = spot with { Mode="WSPR", MHz=7.0386, Rx=station.Call };
        var bothModes = new Feed("test",now,[spot,beacon]);
        var enabled = Radio.Analyze(withWspr,[bothModes],now);
        var legacy = DXAdvisor.SettingsStore.Parse("""
            {"Station":{"Grid":"JO32","Demo":false},"Options":{"DoNotSpotWspr":true,"Popups":{"Pota":false,"PossibleEvents":true}}}
            """,station)!.Options;
        check(legacy.SpotAlerts.Pota && !legacy.Popups.Pota && legacy.SpotAlerts.PossibleEvents,
            "legacy popup choices migrate separately from dashboard alerts");
        check(!legacy.Popups.UseSystemNotifications && !new PopupRules().UseSystemNotifications,
            "existing and new installations default to DX Advisor pop-ups");
        check(!legacy.Popups.PauseInFullscreen && !new PopupRules().PauseInFullscreen,
            "fullscreen suppression is opt-in for existing and new stations");
        var system = new DXAdvisor.Settings(station with { Demo=false },"",true)
        {
            Options=legacy with { Popups=legacy.Popups with { UseSystemNotifications=true,PauseInFullscreen=true,DurationSeconds=17 } }
        };
        var restoredSettings = DXAdvisor.SettingsStore.Parse(System.Text.Json.JsonSerializer.Serialize(system),station);
        check(restoredSettings?.Options.Popups == system.Options.Popups,"system notifications preserve custom timing and filters");
        var filtered = Radio.Analyze(withWspr,[bothModes],now,legacy);
        check(enabled.Alerts.Count()==2 && enabled.Notifications.Length==2 &&
            filtered.Alerts.Single().Spot==spot && filtered.Notifications.Single().Spot==spot &&
            filtered.Heard.Single().Spot==beacon && filtered.Ranking.Single(b => b.Band=="40m").Calls("WSPR")==1,
            "legacy WSPR exclusion suppresses watched beacons only in alerts and pop-ups");
        var wsprSpots = Radio.Analyze(withWspr,[bothModes],now,legacy with { SpotAlerts=new() });
        check(wsprSpots.Alerts.Count()==2 && wsprSpots.Notifications.Single().Spot==spot,"independent WSPR filters");
        var old = spot with { Time=now.AddMinutes(-18),Rx="PA2RX" };
        var rareSpots = Enumerable.Range(0,100).Select(i => old with { Tx=$"W1A{i}" });
        var reports = new Feed("test",now,[..rareSpots,spot]);
        var prefs = new Preferences { Rare=[new("W1A*","Rare prefix")] };
        var mixed = Radio.Analyze(station,[reports],now,prefs);
        check(mixed.Alerts.Count()==101 && mixed.Alerts.First().Spot==spot && mixed.Notifications.Single().Spot==spot,
            "a fresh DX spot stays visible above a full panel of older rare spots");
        var pinned = Radio.Analyze(station,[reports],now,prefs with { KeepRareOnTop=true });
        check(pinned.Alerts.Take(100).All(p => p.Rare) && pinned.Alerts.Last().Spot==spot &&
            pinned.Notifications.SequenceEqual(mixed.Notifications),
            "pinning rare stations changes dashboard order independently of popups");
        var fresh = spot with { TxGrid="JO22" };
        var repeated = new Feed("test",now,[old,fresh]);
        var hidden = new Preferences { HiddenContinents=Continent.NorthAmerica };
        var allowed = Radio.Analyze(watched,[repeated],now,hidden);
        check(Radio.Analyze(watched,[repeated],now).Alerts.Single().Spot==fresh &&
            allowed.Alerts.Single().Spot==fresh && allowed.Notifications.Single().Spot==fresh,
            "a stale DX report or hidden continent cannot replace a fresh watch report");
        var simultaneous = Radio.Analyze(watched,[new("test",now,[spot,fresh with { Rx="PA3RX" }])],now,hidden);
        check(simultaneous.Alerts.Single().Spot.Rx=="PA3RX" && simultaneous.Notifications.Single().Spot.Rx=="PA3RX",
            "a hidden report cannot displace a visible receiver at the same timestamp");
        var outsideRegion = new Feed("test",now,[spot with { RxGrid="JO62",TxGrid="PM95" }]);
        var wide = new Preferences { Popups=new(Scope:ReceiverScope.Nearby,RadiusKm:500) };
        var expanded = Radio.Analyze(station,[outsideRegion],now,wide);
        check(expanded.Alerts.Single().Dx && expanded.Notifications.Length==1 &&
            expanded.Ranking.Select(r => r.Score).SequenceEqual(Radio.Analyze(station,[outsideRegion],now).Ranking.Select(r => r.Score)),
            "expanding the receiver radius permits extra alerts without expanding band evidence");
        var anniversary = fresh with { Tx="PA100RADIO" };
        var events = new Preferences { SpotAlerts=new(Watch:false,PossibleEvents:true), Popups=new(PossibleEvents:true) };
        var matches = Radio.Analyze(station with { Watch=[anniversary.Tx] },[new("test",now,[anniversary])],now,events);
        check(matches.Alerts.Single().Tag=="EVENT?" && events.Popups.Reason(matches.Notifications.Single())=="Watchlist",
            "possible events survive disabled watch alerts while a matching watch popup retains priority");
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
        queue.Presented(first,now);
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
    }
}
