

static class Samples
{
    public static List<Feed> Create()
    {
        var now = DateTimeOffset.UtcNow;
        List<Spot> grid = [], wspr = [];
        void Add(double mhz,string mode,int count,int age,string prefix,string locator)
        {
            for (var i = 0; i < count; i++)
            {
                var station = prefix+(char)('A'+i/26)+(char)('A'+i%26);
                var receiver = "PA"+(i%8)+"RX";
                var source = mode == "WSPR" ? "WSPR" : "PSK Reporter";
                (mode == "WSPR" ? wspr : grid).Add(new(now.AddMinutes(-age-i%10),mhz,mode,station,
                    receiver,locator,"JO22",-4-i%19,source));
            }
        }
        Add(14.074,"FT8",19,1,"IZ2","JN45");
        Add(14.080,"FT4",9,2,"EA3","JN11");
        Add(14.0956,"WSPR",11,2,"W2","FN20");
        Add(7.074,"FT8",14,3,"DL4","JO62");
        Add(7.0386,"WSPR",7,2,"G3","IO91");
        Add(21.074,"FT8",7,4,"F6","JN03");
        Add(21.0946,"WSPR",3,6,"EA1","IN73");
        Add(28.074,"FT8",5,8,"OH2","KP20");
        Add(50.313,"FT8",3,12,"ON4","JO20");
        Add(3.573,"FT8",2,14,"PA3","JO32");
        grid.Add(new(now.AddSeconds(-48),14.074,"FT8","JA1DX","PA2RX","PM95","JO22",-11));
        grid.Add(new(now.AddMinutes(-3),144.174,"FT8","G4VHF","PA3RX","IO81","JO22",-9));
        grid.Add(new(now.AddMinutes(-6),432.174,"FT8","DL7UHF","PA3RX","JO62","JO22",-16));
        grid.Add(new(now.AddMinutes(-8),21.074,"FT8","K1ABC","PA1RX","FN42","JO22",-7));
        grid.Add(new(now.AddSeconds(-20),60.074,"FT8","4U1UN","W2RX","FN30","FN20",-8));
        return [new("PSK grid",now,grid),new("WSPR",now,wspr),new("NOAA",now,[],Kp:2.33),
            new("RBN",now,[new(now.AddMinutes(-4),7.021,"CW","PA0EX","DK1EX-#",Source:"RBN")]),
            new("WSJT-X",now,[new(now.AddMinutes(-2),7.074,"FT8","F1XYZ","Local","JN18","",-12,"WSJT-X")])];
    }
}

static class Checks
{
    public static void Run()
    {
        void Check(bool success,string name)
        {
            if (!success) throw new Exception(name);
            Console.WriteLine("Passed " + name);
        }
        var now = DateTimeOffset.UtcNow;
        var ts = now.ToUnixTimeSeconds();
        var s = new Selection("JO22AA","PA0EX",["40m","20m","2m","70cm"],["FT8","CW"],["JA*"],3000,true);
        Check(s.Valid() && !(s with { Grid="JO99YY" }).Valid() && Radio.Distance("JO22","FN42") is > 5000 and < 6000,"locator and distance");
        var psk = Feeds.ParsePsk($"""<receptionReports><receptionReport senderCallsign="K1ABC" receiverCallsign="PA1RX" receiverLocator="JO22" flowStartSeconds="{ts}" frequency="14074000" mode="FT8" sNR="-11"/></receptionReports>""");
        Check(psk.Spots.Single() is { MHz:14.074, Snr:-11 },"PSK XML");
        var wspr = Feeds.ParseWspr($$"""{"data":[{"ts":{{ts}},"frequency":"14095600","tx_sign":"K1ABC","rx_sign":"PA1RX","tx_loc":"FN42","rx_loc":"JO22","snr":-22}]}""");
        Check(wspr.Spots.Single().MHz == 14.0956,"WSPR Hz");
        Check(Feeds.ParseRbn("""{"spots":[{"timestamp":"2026-01-01T00:00:00Z","frequency":7012.6,"mode":"CW","callsign":"PA0EX","spotter":"K1RX-#","snr":7}]}""").Spots.Single().MHz == 7.0126,"RBN kHz");
        Check(LogFile.Parse("261231_011515 14.074 Rx FT8 -12 0.1 412 CQ DX JA1ABC PM95") is { Tx:"JA1ABC", TxGrid:"PM95" } &&
            LogFile.Parse("261231_011515 14.074 Tx FT8 -12 0.1 412 CQ JA1ABC PM95") == null,"WSJT-X");
        Scan Analyze(List<Feed> feeds) => Radio.Analyze(s,feeds,now);
        var data = Analyze(Samples.Create());
        var watch = s with { Bands=["5m"], Watch=["4U1UN"], Dx=0 };
        var global = Radio.Analyze(watch,Samples.Create(),DateTimeOffset.UtcNow);
        Check(global.Alerts.Single().Message == "4U1UN active on 5m FT8" && global.Ranking.Single().Score == 0 &&
            !Radio.Analyze(watch with { Modes=["CW"] },Samples.Create(),DateTimeOffset.UtcNow).Alerts.Any(),
            "worldwide watch, mode filter, no effect on local rank");
        var packet = System.Text.Encoding.UTF8.GetBytes("""{"t":1700000000,"sc":"4U1UN","rc":"K1ABC","md":"FT8","f":14074000,"sl":"FN30","rl":"FN42"}""");
        Check(LiveWatch.Parse(packet) is { Tx:"4U1UN", MHz:14.074, Mode:"FT8" },"MQTT watch packet");
        Check(data.Ranking.First().Band=="20m" &&
            data.Alerts.Count()==3,"ranking, DX and VHF/UHF");
        var items = Enumerable.Range(0,100).Select(i => new Spot(now,7.074,"FT8","K"+i+"DX","PA0EX")).ToList();
        items.Add(new(now.AddMinutes(-31),14.074,"FT8","K2OLD","PA1RX","","JO22"));
        items.Add(new(now,14.074,"FT8","K3ABC","PA1RX","","JO22"));
        items.Add(new(now,14.074,"FT8","K3ABC","PA2RX","","JO22"));
        items.Add(new(now,14.074,"FT8","K4ABC","PA1RX","","JO22"));
        var top = Analyze([new("",now,items)]).Ranking.First();
        Check(top.Band=="20m" && top.Nearby==2,
            "regional activity beats 100 personal reports, stale and duplicate filtering");
        var gridRules = new PopupRules(Scope:ReceiverScope.MyGrid);
        var nearby = new PopupRules(Scope:ReceiverScope.Nearby,RadiusKm:30);
        var prefs = new Preferences
        {
            Rare=[new("4U1UN","Club station"),new("3Y0*","Island")],
            Distances=new() { ["20m"]=8000, ["2m"]=300, ["70cm"]=0 },
            Popups=gridRules
        };
        var eventFeed = Expedition.Parse("""
            BEGIN:VCALENDAR
            BEGIN:VEVENT
            DTSTART;VALUE=DATE:20261230
            DTEND;VALUE=DATE:20270102
            SUMMARY:VP8TEST – Falkland Islands
            END:VEVENT
            END:VCALENDAR
            """);
        var day = DateTimeOffset.Parse("2026-12-31T12:00:00Z");
        eventFeed = eventFeed with { Checked=day };
        Check(Expedition.ActiveCalls([eventFeed],day).Single().Call == "VP8TEST" &&
            Expedition.ActiveCalls([eventFeed],day.AddDays(2)).Length == 0,"calendar UTC and exclusive end");
        var scope = s with { Grid="JO22AA", Watch=[], Dx=4000 };
        Spot SpotOf(string tx, string rxGrid, double mhz = 14.074, string txGrid = "FN42") =>
            new(day,mhz,"FT8",tx,"PA1RX",txGrid,rxGrid);
        Scan TestScan(params Spot[] spots) => Radio.Analyze(scope,[eventFeed,new("Spots",day,[..spots])],day,prefs);
        Check(!TestScan().Alerts.Any() && TestScan(SpotOf("VP8TEST","FN42")).Alerts.Single().Expedition &&
            TestScan(SpotOf("W1Z","FN42")).Alerts.Single().SpecialEvent && !TestScan(SpotOf("W1X","FN42")).Alerts.Any(),
            "scheduled DXpedition requires spot, US special-event format");
        var globalRare = TestScan(SpotOf("4U1UN","FN31")).Alerts.Single();
        var home = TestScan(SpotOf("4U1UN","JO22XX")).Alerts.Single();
        var border = TestScan(SpotOf("3Y0ABC","JO21AX")).Alerts.Single();
        Check(globalRare.Rare && home.RareLabel == "Club station" && !gridRules.AllowsReceiver(globalRare,scope.Grid) &&
            gridRules.AllowsReceiver(home,scope.Grid) && !gridRules.AllowsReceiver(border,scope.Grid) &&
            nearby.AllowsReceiver(border,scope.Grid) && !nearby.AllowsReceiver(home,scope.Grid) &&
            LiveWatch.ReceiverGrids(scope,nearby).Contains("JO21"),"rare exact and prefix, my grid versus nearby");
        var local = SpotOf("4U1UN","") with { Source="WSJT-X" };
        Check(!nearby.AllowsReceiver(TestScan(SpotOf("4U1UN","")).Alerts.Single(),scope.Grid) &&
            gridRules.AllowsReceiver(TestScan(local).Alerts.Single(),scope.Grid) &&
            TestScan(SpotOf("4U1UN","FN31"),SpotOf("4U1UN","JO22AA") with { Rx="PA2RX" }).Alerts.Single().Spot.RxGrid=="JO22AA",
            "unknown grid, local log and multiple observers");
        var distance = TestScan(SpotOf("K2DX","JO22AA"),SpotOf("G4ABC","JO22AA",144.174,"IO81"),
            SpotOf("DL7XYZ","JO22AA",432.174,"JO62")).Alerts.Single();
        Check(distance.Band=="2m" && distance.VhfDistance && distance.PathKm>=300 &&
            distance.DistanceReason.Contains("300") && gridRules.Reason(distance)!=null &&
            (gridRules with { TwoMeters=false }).Reason(distance)==null,"per-band distance, 0 off, 2m pop-up");
        var night = gridRules with { QuietFrom=TimeSpan.FromHours(22),QuietUntil=TimeSpan.FromHours(7) };
        Check(night.Valid() && night.Quiet(TimeSpan.Zero) && !night.Quiet(TimeSpan.FromHours(7)) &&
            !gridRules.Quiet(TimeSpan.FromHours(23)),"overnight quiet hours");
        var original = System.Text.Json.JsonSerializer.Serialize(new { Station=scope, Path="", Notifications=true });
        var restored = System.Text.Json.JsonSerializer.Deserialize<DXAdvisor.Settings>(original)!;
        Check(restored.Options.Valid() && restored.Options.Popups.TakeFocus && restored.Layout.Valid() &&
            !new DXAdvisor.CardLayout("002").Valid(),"legacy settings, layout checks and default focus");
        var presets = restored with { Station=restored.Station with { Watch=[] } };
        var firstRun = presets.WithExamples();
        var list = DXAdvisor.WatchEntries.From(firstRun);
        Check(new[]{"HV0A","4U1UN","8J1RL","DP0GVN"}.All(target => list.Rare.Any(r => r.Call==target)) && DXAdvisor.WatchEntries.Parse("4U1UN, g4abc\r\n3Y0*\n"+list.Format(),out var editor,out _) &&
            editor.Watch.SequenceEqual(["4U1UN","G4ABC","3Y0*"]) && editor.Rare.SequenceEqual(list.Rare) &&
            !DXAdvisor.WatchEntries.Parse("invalid!",out _,out _) &&
            new DXAdvisor.WatchEntries([],[]).Apply(firstRun).WithExamples().Options.Rare.Length == 0,
            "editable watchlist, rare examples and persistent removal");
        CheckSources(s,psk,now,Check);
        CheckPacing(s,now,Check);
        var off = new Sources(false,false,false,false,false,false,false);
        Check(new Feeds().Read(scope,"missing",prefs with { Sources=off }).GetAwaiter().GetResult().Count == 0,
            "all HTTP and local sources off");
    }

    sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    sealed class ResponseQueue : HttpMessageHandler
    {
        public readonly Queue<Func<HttpResponseMessage>> Responses = new();
        public readonly List<Uri> Requests = [];
        public string? IfNoneMatch;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken cancel)
        {
            Requests.Add(message.RequestUri!);
            IfNoneMatch = message.Headers.IfNoneMatch.FirstOrDefault()?.Tag;
            return Task.FromResult(Responses.Dequeue()());
        }
    }

    static void CheckSources(Selection station,Feed psk, DateTimeOffset now,Action<bool,string> check)
    {
        var clock = new ManualTime(now);
        var fake = new ResponseQueue();
        var input = new Feeds(fake,clock);
        var prefs = new Preferences { Sources=new(false,true,false,false,false,false,false) };
        var s = station with { Call="",Watch=[] };
        Feed Fetch() => input.Read(s,null,prefs).GetAwaiter().GetResult().Single();
        HttpResponseMessage Reply(string value) => new(System.Net.HttpStatusCode.OK) { Content=new StringContent(value) };
        var example = $"""<receptionReports><receptionReport senderCallsign="K1ABC" receiverCallsign="PA1RX" receiverLocator="JO22" flowStartSeconds="{now.ToUnixTimeSeconds()}" frequency="14074000" mode="FT8" /></receptionReports>""";
        fake.Responses.Enqueue(()=>Reply(example));
        var good = Fetch();
        check(good.HealthAt(now).Usable && good.LastSuccess==now && Fetch()==good,"HTTP success and polling interval");
        clock.Now=now.AddMinutes(6);
        fake.Responses.Enqueue(()=>throw new TaskCanceledException());
        var failed=Fetch();
        check(failed.LastSuccess==now && failed.Checked==clock.Now &&
            failed.HealthAt(clock.Now) is { State:"Timeout",Warning:true,Usable:true } &&
            failed.HealthAt(clock.Now).Description.Contains("cached"),"timeout preserves timestamp and flags fallback");
        clock.Now=now.AddMinutes(32);
        fake.Responses.Enqueue(()=>Reply("<html>error</html>"));
        var invalid=Fetch();
        check(invalid.Status=="Invalid response" && !invalid.HealthAt(clock.Now).Usable &&
            Radio.Analyze(s,[invalid],clock.Now).Ranking.All(b=>b.Last==null),"invalid XML and expired fallback");
        clock.Now=now.AddMinutes(38);
        fake.Responses.Enqueue(()=>Reply(example));
        check(Fetch().HealthAt(clock.Now) is { State:"Stale",Warning:true,Usable:false },"HTTP 200 with only old spots");
        clock.Now=now.AddMinutes(44);
        fake.Responses.Enqueue(()=>Reply("<receptionReports/>"));
        check(Fetch().HealthAt(clock.Now) is { State:"No reports",Warning:false,Usable:false },"quiet grid is different from stale data");
        clock.Now=now.AddMinutes(50);
        fake.Responses.Enqueue(()=>new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests)
            { Headers={ RetryAfter=new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(12)) } });
        var limited=Fetch();
        clock.Now=now.AddMinutes(56);
        check(limited.NextCheck==now.AddMinutes(62) && Fetch()==limited,"HTTP 429 and server retry interval");
        var hold=input.Read(s with { Watch=["4U1UN"] },null,prefs).GetAwaiter().GetResult();
        check(hold.Count==2 && hold.All(f => f.NextCheck == limited.NextCheck) && hold.Last().Checked==default,
            "service rate limit covers new station queries");
        clock.Now=now.AddMinutes(63);
        fake.Responses.Enqueue(()=>throw new HttpRequestException(HttpRequestError.NameResolutionError));
        check(Fetch().Detail.Contains("DNS"),"DNS error surfaced");
        clock.Now=now.AddMinutes(69);
        fake.Responses.Enqueue(()=>Reply(example.Replace(now.ToUnixTimeSeconds().ToString(),clock.Now.ToUnixTimeSeconds().ToString())));
        check(Fetch().HealthAt(clock.Now) is { State:"OK",Warning:false,Usable:true },"automatic recovery after outage");
        var old = new Feed("NOAA",now,[],Kp:7) { Observed=now.AddHours(-7) };
        var forecast = new Feed("NOAA",now,[],Kp:7) { Observed=now.AddHours(1) };
        check(old.HealthAt(now).Warning && Radio.Analyze(s,[old,forecast],now).Kp == null,"stale and future Kp do not affect scoring");
        var calendar=new Feed("Calendar",now.AddHours(-37),[],Calendar:[new("VP8TEST","Island",
            DateOnly.FromDateTime(now.UtcDateTime.AddDays(-1)),DateOnly.FromDateTime(now.UtcDateTime.AddDays(1)))]);
        check(calendar.HealthAt(now).Warning && Expedition.ActiveCalls([calendar],now).Length==0,"expired calendar is ignored");
        var live=psk with { Name="PSK live", Checked=now.AddMinutes(-4) };
        check(live.HealthAt(now).Warning && live.HealthAt(now).Success==null &&
            (live with { LastSuccess=now }).HealthAt(now).State=="OK","live silence uses packet time");
        var missing=LogFile.Read(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString(),"ALL.TXT"));
        check(missing.HealthAt(now).Warning && missing.Detail.Contains("missing"),"missing WSJT-X log status");
        var mixed=new Feeds(fake,clock);
        fake.Responses.Enqueue(()=>Reply("<broken"));
        fake.Responses.Enqueue(()=>Reply("""{"spots":[]}"""));
        var concurrent = mixed.Read(s,null,prefs with { Sources=prefs.Sources with { Rbn=true } }).GetAwaiter().GetResult();
        check(concurrent.Count==2 && concurrent.Count(f => f.Status=="OK")==1,"one broken source cannot stop another");
    }

    static void CheckPacing(Selection station, DateTimeOffset now,Action<bool,string> check)
    {
        var clock = new ManualTime(now);
        var fake = new ResponseQueue();
        var prefs = new Preferences { Sources=new(false,true,false,false,false,false,false) };
        var s = station with { Call="PA0EX", Watch=["K1ABC","G4ABC","W1RX","VE3DX"] };
        HttpResponseMessage Reply(string text) => new(System.Net.HttpStatusCode.OK) { Content=new StringContent(text) };
        HttpResponseMessage Psk() => Reply("<receptionReports/>");
        List<Feed> Scan(Feeds source, Selection selection, Preferences options) =>
            source.Read(selection,null,options).GetAwaiter().GetResult();

        var polls=new Feeds(fake,clock);
        for (int i=0;i<6;i++) fake.Responses.Enqueue(Psk);
        var start=Scan(polls,s,prefs);
        check(start.Count==5 && fake.Requests.Count==1 && start.Skip(1).All(f=>f.Status=="Queued" &&
            !f.HealthAt(now).Warning && f.Checked==default) && start[1].NextCheck==now.AddMinutes(5),
            "five lookups share one PSK snapshot slot");
        clock.Now=now.AddMinutes(5).AddTicks(-1);
        Scan(polls,s with { Grid="FN42", Watch=["4U1UN"] },prefs);
        check(fake.Requests.Count==1,"changing grid or watch targets cannot bypass cooldown");
        for (int slot=1;slot<=5;slot++)
        {
            clock.Now=now.AddMinutes(slot*5);
            Task.WhenAll(polls.Read(s,null,prefs),polls.Read(s,null,prefs)).GetAwaiter().GetResult();
            check(fake.Requests.Count==slot+1,"one snapshot even with concurrent scans at minute "+slot*5);
        }
        check(fake.Requests.Take(5).Distinct().Count()==5 && fake.Requests[0]==fake.Requests[5] &&
            fake.Requests[1].Query.Contains(s.Call) && fake.Requests[2].Query.Contains("K1ABC"),
            "grid, station and three targets rotate without starvation");

        var location = Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()+".psk-next");
        try
        {
            var a = new Feeds(fake,clock,location);
            fake.Responses.Enqueue(()=>new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests)
                { Headers={ RetryAfter=new System.Net.Http.Headers.RetryConditionHeaderValue(clock.Now.AddMinutes(15)) } });
            var pause=Scan(a,s,prefs);
            var b = new Feeds(fake,clock,location);
            clock.Now=clock.Now.AddMinutes(8);
            var waiting=Scan(b,s,prefs);
            check(pause.All(f=>f.Status=="Rate limited") && waiting.All(f=>f.Checked==default) &&
                waiting[0].NextCheck==pause[0].NextCheck && fake.Requests.Count==7,"429 date survives app restart");
            clock.Now=clock.Now.AddMinutes(7);
            fake.Responses.Enqueue(Psk);
            check(Scan(b,s,prefs).Count(f=>f.Checked!=default)==1 && fake.Requests.Count==8,
                "a single request resumes after the service pause");
        }
        finally { File.Delete(location); }

        var rbn=prefs with { Sources=new(false,false,false,false,true,false,false) };
        var other=new Feeds(fake,clock);
        fake.Responses.Enqueue(()=>
        {
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests);
            response.Headers.TryAddWithoutValidation("x-ratelimit-after","450");
            return response;
        });
        var r=Scan(other,s,rbn);
        check(r.Count==2 && r.All(f=>f.NextCheck==clock.Now.AddSeconds(450)) &&
            fake.Requests.Count==9,"RBN custom pause blocks the next call on the same host");

        var weather=prefs with { Sources=new(false,false,false,true,false,false,false) };
        fake.Responses.Enqueue(()=>
        {
            var response=Reply($$"""[{"time_tag":"{{clock.Now:O}}","Kp":3}]""");
            response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"kp\"");
            response.Headers.CacheControl = new() { MaxAge=TimeSpan.FromMinutes(15) };
            return response;
        });
        var kp=Scan(other,s,weather).Single();
        check(kp.Kp==3 && kp.NextCheck==clock.Now.AddMinutes(15),"NOAA cache lifetime can extend local polling");
        clock.Now=clock.Now.AddMinutes(15);
        fake.Responses.Enqueue(()=>new HttpResponseMessage(System.Net.HttpStatusCode.NotModified));
        var same=Scan(other,s,weather).Single();
        check(fake.IfNoneMatch=="\"kp\"" && same.Observed==kp.Observed && same.LastSuccess==clock.Now,
            "conditional request preserves original observation time");

        var wspr=prefs with { Sources=new(false,false,true,false,false,false,false) };
        fake.Responses.Enqueue(()=>Reply("""{"data":[]}"""));
        Scan(other,s with { Bands=["20m","70cm"] },wspr);
        var query=Uri.UnescapeDataString(fake.Requests.Last().Query);
        var changed = Scan(other,s with { Bands=["2m"] },wspr).Single();
        check(query.Contains("band IN (14,432)") && query.Contains("INTERVAL 30 MINUTE") &&
            changed.Status=="Queued" && fake.Responses.Count==0,"bounded WSPR query and cross-filter cooldown");
        clock.Now=clock.Now.AddMinutes(5);
        fake.Responses.Enqueue(()=>Reply("""{"data":[]}"""));
        Scan(other,s with { Bands=["2m"] },wspr);
        var previous=Scan(other,s with { Bands=["20m","70cm"] },wspr).Single();
        check(previous.NextCheck==clock.Now.AddMinutes(5) && fake.Responses.Count==0,
            "returning to an expired WSPR URL still respects the latest service slot");
        var events=prefs with { Sources=new(false,false,false,false,false,false,true) };
        fake.Responses.Enqueue(()=>Reply("BEGIN:VCALENDAR\nEND:VCALENDAR"));
        var calendar=Scan(other,s,events).Single();
        check(calendar.NextCheck==clock.Now.AddDays(1) && calendar.CalendarValid(clock.Now.AddHours(25)) &&
            !calendar.CalendarValid(clock.Now.AddHours(37)),"daily calendar polling and expiration grace period");
    }
}
