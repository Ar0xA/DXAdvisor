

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
        Add(14.074,"FT8",12,16,"IZ2","JN45");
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
        ForecastChecks.Run(Check);
        BetaChecks.Run(Check);
        CheckLogging(Check);
        CheckOutlook(Check);
        var solar = Feeds.ParseSolar("""
            {"observed_utc":"2026-12-31T10:00:00Z","current":{"kindex":{"value":2}},
             "bands":[null,{"name":"12m-10m","day":{"conditions":"Unknown"},"night":{"conditions":"Poor"}},
                      {"name":"80m-40m","day":{"conditions":"Good"},"night":{"conditions":"Fair"}}]}
            """);
        Check(solar.Kp==2 && solar.Hf is [{Band:"80m–40m",Day:"Good",Night:"Fair"},{Day:"—",Night:"Poor"}],
            "HF outlook keeps band order and ignores malformed ratings without losing Kp");
        var now = DateTimeOffset.UtcNow;
        const string releases = """
            [{"tag_name":"0.10b","draft":false},{"tag_name":"0.9b","draft":false},
             {"tag_name":"1.0","draft":true},{"tag_name":"invalid","draft":false}]
            """;
        Check(DXAdvisor.Updates.FindUpdate(releases,"0.2b",null)=="0.10b" &&
            DXAdvisor.Updates.FindUpdate(releases,"0.10b",null)==null &&
            DXAdvisor.Updates.FindUpdate(releases,"0.10",null)==null,"GitHub beta release ordering and draft exclusion");
        Check(DXAdvisor.Updates.FindUpdate(releases,"0.2b","0.10b")==null &&
            DXAdvisor.Updates.FindUpdate(releases,"0.2b","0.9b")=="0.10b" &&
            DXAdvisor.Updates.ReleasePage("0.10b").AbsoluteUri=="https://github.com/Ar0xA/DXAdvisor/releases/tag/0.10b",
            "skip only the selected update and link to its GitHub release");
        const string candidates = """
            [{"tag_name":"1.0.0-rc10","prerelease":true,"draft":false},{"tag_name":"1.0-rc.2","draft":false},
             {"tag_name":"1.0.0-rc11","draft":true},{"tag_name":"0.6.1b","draft":false}]
            """;
        Check(DXAdvisor.Updates.FindUpdate(candidates,"0.6.1b",null)=="1.0.0-rc10" &&
            DXAdvisor.Updates.FindUpdate(candidates,"1.0-rc.2",null)=="1.0.0-rc10" &&
            DXAdvisor.Updates.FindUpdate(candidates,"1.0.0-rc1","1.0.0-rc10")==null,
            "beta and RC installations discover numbered candidates and respect skipped tags");
        const string stable = """
            [{"tag_name":"1.0.0","draft":false},{"tag_name":"1.1b","draft":false},
             {"tag_name":"1.2-rc.1","draft":false},{"tag_name":"1.3","draft":false,"prerelease":true}]
            """;
        Check(DXAdvisor.Updates.FindUpdate(stable,"0.9",null)=="1.0.0" &&
            DXAdvisor.Updates.FindUpdate(stable,"1.0",null)==null &&
            DXAdvisor.Updates.FindUpdate("""[{"tag_name":"1.0","draft":false}]""","1.0.0-rc10",null)=="1.0",
            "stable channel excludes previews and a final release supersedes its RC");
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
        var ownReports = Analyze([new("",now,[
            new(now,7.074,"FT8",s.Call,"K1ABC"),new(now.AddMinutes(-1),7.074,"FT8",s.Call,"K1ABC"),
            new(now,7.074,"FT8",s.Call,"K2ABC")])]).Ranking.Single(b=>b.Band=="40m");
        Check(ownReports.Modes["FT8"] is { Calls:2, Personal:2 } && ownReports.Breakdown.Activity==0,
            "own transmissions count distinct receivers without increasing regional activity");
        var modes = s with { Modes=["FT8","FT4"],Watch=[] };
        List<Spot> Activity(double mhz,string mode,int count) => Enumerable.Range(1,count)
            .Select(i => new Spot(now.AddMinutes(-1),mhz,mode,$"DL{i}ABC","PA1RX","JO62","JO22AA")).ToList();
        var mixedModes = new Feed("PSK live",now,[..Activity(7.074,"FT8",12),..Activity(7.0475,"FT4",9),
            ..Activity(14.074,"FT8",6),..Activity(7.074,"FT8",4)]);
        var ranked = Radio.Analyze(modes,[mixedModes],now).Ranking.ToArray();
        var forty = ranked.First();
        Check(ranked.Length==modes.Bands.Length && forty.Band=="40m" && forty.Nearby==12 &&
            forty.Calls("FT8")==12 && forty.Calls("FT4")==9 && ranked[1].Calls("FT8")==6 &&
            forty.Modes["FT4"].Evidence.Contains("7.0475 MHz") && forty.Modes["FT4"].Evidence.Contains("PSK Reporter: 9"),
            "one row per band with distinct calls per mode and independent report details");
        var singleMode = Radio.Analyze(modes with { Modes=["FT8"] },[mixedModes],now).Ranking.First();
        Check(singleMode.Score==forty.Score && singleMode.Calls("FT4")==0,
            "same calls on two modes do not inflate the overall score");
        var extra = new Feed("PSK live",now,[..Activity(14.0475,"FT4",10),
            new(now,14.074,"FT8","JA1DX","PA1RX","PM95","JO22AA")]);
        var alternatives = Radio.Analyze(modes,[mixedModes,extra],now).Ranking;
        Check(BandRank.Sort(alternatives,"FT4").First().Band=="20m" &&
            BandRank.Sort(alternatives,"FT8").First().Band=="40m" &&
            BandRank.Sort(alternatives,BandRank.Distance).First().Band=="20m" &&
            BandRank.Sort(alternatives,BandRank.Overall).First().Band=="20m",
            "mode, overall and DX distance sorts can select different leaders");
        Check(forty.Modes["FT4"].Level(10)==ActivityLevel.Strong &&
            forty.Modes["FT8"].Level(30)==ActivityLevel.Moderate &&
            new ModeActivity(1,0,now,"").Level(1)==ActivityLevel.Limited,
            "mode colours compare within each column and require sufficient evidence");
        var busyBands = new Feed("PSK live",now,[..Activity(7.074,"FT8",302),..Activity(7.0386,"WSPR",20),
            ..Activity(14.074,"FT8",3676),..Activity(14.08,"FT4",72),..Activity(14.0956,"WSPR",5)]);
        var busy = Radio.Analyze(modes,[busyBands],now).Ranking.ToArray();
        Check(busy[0].Band=="20m" && busy[1].Band=="40m" && busy[0].Nearby==3676 &&
            busy[0].Breakdown.Activity>busy[1].Breakdown.Activity && busy[1].Breakdown.Beacons<=5,
            $"busy bands: 20m (3676 FT8, 72 FT4, 5 WSPR) {busy[0].Score} vs 40m (302 FT8, 20 WSPR) {busy[1].Score}");
        // Exercise the same counts with both overlapping and distinct FT4 operators.
        foreach (bool overlap in new[]{true,false})
        {
            List<Spot> Ft4(double frequency,int count) => Activity(frequency,"FT4",count)
                .Select(p => overlap ? p : p with { Tx="F4"+p.Tx }).ToList();
            List<Spot> comparison = [..Activity(7.074,"FT8",654),..Ft4(7.0475,6),..Activity(7.0386,"WSPR",55),
                ..Activity(14.074,"FT8",732),..Ft4(14.08,103),..Activity(14.0956,"WSPR",18)];
            foreach (var age in new[]{1,12,24,29})
            {
                var feed = new Feed("PSK live",now,comparison.Select(p => p with { Time=now.AddMinutes(-age) }).ToList());
                var result = Radio.Analyze(modes,[feed],now).Ranking.ToDictionary(r => r.Band);
                var twenty = result["20m"];
                var lower = result["40m"];
                Check(twenty.Score>lower.Score && twenty.Nearby==(overlap ? 732 : 835) && lower.Nearby==(overlap ? 654 : 660),
                    $"comparable paths, age {age}m, overlap {overlap}: 20m {twenty.Score} vs 40m {lower.Score}");
            }
        }
        string[] grids = ["PM95","FN42","QF56","JF96","GG66"];
        var farCalls = Activity(7.074,"FT8",30).Select((p,i) => p with { TxGrid=grids[i%grids.Length] });
        var dxLeader = Radio.Analyze(modes,[new("PSK",now,[..farCalls,..Activity(14.074,"FT8",500)])],now).Ranking.First();
        Check(dxLeader.Band=="40m" && dxLeader.Breakdown is { DxCalls:30,Continents:>=4,Directions:>=3,ReachKm:>8000 },
            "sustained DX across regions can beat much busier local activity");
        var outlier = Radio.Analyze(modes,[new("PSK",now,[..Activity(7.074,"FT8",20),
            new(now,7.074,"FT8","VK9XYZ","PA1RX","QF56","JO22AA")])],now).Ranking.First();
        Check(outlier.Breakdown is { DxCalls:1,ReachKm:<1500 } && outlier.Far>10000,
            "one exceptional report does not dominate typical reach");
        BandRank TrendRank(int previous,int recent) => Radio.Analyze(modes,[new("PSK",now,
            [..Activity(7.074,"FT8",previous).Select(p => p with { Time=now.AddMinutes(-20) }),
             ..Activity(7.074,"FT8",recent)])],now).Ranking.First();
        Check(TrendRank(5,10).Breakdown.Change==BandTrend.Rising && TrendRank(10,5).Breakdown.Change==BandTrend.Falling &&
            TrendRank(10,10).Breakdown.Change==BandTrend.Stable && TrendRank(0,20).Breakdown.Change==BandTrend.Unknown &&
            TrendRank(0,1).Breakdown.Activity<10,"15-minute trends and low-evidence guardrails");
        var personalBeacon = new Feed("WSPR",now,[new(now,7.0386,"WSPR","W1ABC",s.Call,"FN42",s.Grid)]);
        var beaconScore = Radio.Analyze(modes,[personalBeacon],now).Ranking.First();
        Check(beaconScore.Score is > 0 and <= 5 && beaconScore.Breakdown is { Personal:0,Reach:0,Diversity:0,Trend:0 },
            "personal WSPR does not bypass the 5-point beacon cap");
        var storm = Radio.Analyze(modes,[busyBands,new("Kp",now,[],Kp:6)],now).Ranking.First();
        Check(storm.Breakdown.Disturbed && Math.Abs(storm.Score-busy[0].Score*.9)<.01,"HF storm adjustment follows component scoring");
        var vhfModes = modes with { Bands=["2m","70cm"] };
        var vhfDx = Radio.Analyze(vhfModes,[new("PSK",now,Activity(144.174,"FT8",6))],now).Ranking.First();
        Check(vhfDx.Breakdown.DxCalls==6 && forty.Breakdown.DxCalls==0 && vhfDx.Far==forty.Far,
            "same path qualifies for DX on 2m but not 40m");
        var noGrid = Radio.Analyze(modes,[new("PSK",now,[new(now,7.074,"FT8","K1XYZ","PA1RX","","JO22")])],now).Ranking.First();
        Check(noGrid.Nearby==1 && noGrid.Breakdown is { Located:0,Reach:0,Diversity:0,ReachKm:null },
            "unknown station locations count for activity but not distance or geographic spread");
        var vhfReports = new Feed("PSK live",now,[..Activity(144.174,"FT8",2),..Activity(432.174,"FT8",1),
            new(now.AddMinutes(-31),144.170,"FT4","G1OLD","PA1RX","IO81","JO22AA"),
            new(now,432.170,"FT4","K1FAR","W1RX","FN42","FN31")]);
        var guessed = new Feed("DX Cluster",now,[new(now,144.170,"","G1DX","PA1RX","IO81","JO22AA",Source:"DX Cluster")]);
        var listingOnly = new Feed("POTA",now,[new(now,144.170,"FT4","G1DX","",Source:"POTA",Park:"GB-1000")]);
        var vhfRanks = Radio.Analyze(vhfModes,[vhfReports,guessed,listingOnly,mixedModes],now).Ranking.ToList();
        Check(vhfRanks.Count==2 && vhfRanks.All(r => r.Modes.Keys.SequenceEqual(["FT8"]) && r.Last==now.AddMinutes(-1)),
            "2m and 70cm exclude FT4 from other bands, stale, global and inferred reports");
        var actual = new Feed("WSJT-X",now,[new(now,144.170,"FT4","G1DX","Local",Source:"WSJT-X")]);
        var actualRanks = Radio.Analyze(vhfModes,[vhfReports,actual],now).Ranking;
        Check(actualRanks.Single(r => r.Band=="2m").Modes["FT4"] is { Personal:1, Calls:1 } &&
            actualRanks.Single(r => r.Band=="70cm").Calls("FT4")==0,"real local FT4 only appears on its own band");
        var beacon = new Feed("WSPR",now,Activity(7.0386,"WSPR",3));
        var beaconOnly = Radio.Analyze(modes,[beacon],now).Ranking.First();
        Check(Radio.Analyze(modes,[beacon,mixedModes],now).Ranking.Single(r => r.Band=="40m").Beacons==3 &&
            beaconOnly.Modes.Keys.SequenceEqual(["WSPR"]) && beaconOnly.Nearby==0 && beaconOnly.Calls("WSPR")==3,
            "WSPR supplies band context without inventing another mode");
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
        Check(!TestScan().Alerts.Any() && TestScan(SpotOf("VP8TEST","JO22AA")).Alerts.Single().Expedition &&
            TestScan(SpotOf("W1Z","FN42")).Alerts.Single().SpecialEvent && !TestScan(SpotOf("W1X","FN42")).Alerts.Any(),
            "scheduled DXpedition requires spot, US special-event format");
        Scan ExpeditionScan(Preferences options, string grid) => Radio.Analyze(scope,
            [eventFeed,new("Spots",day,[SpotOf("VP8TEST",grid)])],day,options);
        Check(!ExpeditionScan(prefs,"FN42").Alerts.Any() && !ExpeditionScan(prefs,"").Alerts.Any() &&
            ExpeditionScan(prefs with { Popups=nearby },"JO21AX").Alerts.Any() &&
            !ExpeditionScan(prefs with { Popups=nearby },"JO22XX").Alerts.Any() &&
            ExpeditionScan(new Preferences(),"FN42").Alerts.Any(),"DXpedition spots follow receiver scope by default");
        var worldwide = ExpeditionScan(prefs with { AlwaysShowExpeditionSpots=true },"FN42").Alerts.Single();
        Check(worldwide.Expedition && !gridRules.AllowsReceiver(worldwide,scope.Grid),
            "worldwide DXpedition display keeps pop-up receiver restrictions");
        var pota = Feeds.ParsePota("""
            [{"activator":"k1abc/p","reference":"US-1234","frequency":"14074.5","mode":"ft8",
              "spotTime":"2026-12-31T12:00:00","grid6":"JO22AA","spotter":"K1ABC/P"},{}]
            """,day);
        Scan Parks(Preferences options, params Spot[] reports) =>
            Radio.Analyze(scope,[pota,new("Reports",day,[..reports])],day,options);
        var parkReport = SpotOf("K1ABC/P","JO22AA");
        var listing = Parks(new Preferences()).Alerts.Single();
        Check(pota.Skipped==1 && listing.Tag=="POTA" && listing.Park=="US-1234" && listing.Spot.MHz==14.0745 &&
            listing.Spot.Time==day && listing.Spot.RxGrid=="" && !Parks(prefs).Alerts.Any() &&
            !Radio.Analyze(scope,[pota],day.AddMinutes(31)).Alerts.Any(),"POTA parsing, unknown receiver and expiry");
        var parkHome = Parks(prefs,parkReport).Alerts.Single();
        Check(parkHome.Spot==parkReport && gridRules.Reason(parkHome)=="POTA · US-1234" &&
            (gridRules with { Pota=false }).Reason(parkHome)==null &&
            !Parks(prefs,parkReport with { RxGrid="FN31" }).Alerts.Any() &&
            Parks(prefs,parkReport with { RxGrid="",Source="WSJT-X" }).Alerts.Single().Park=="US-1234" &&
            !Parks(prefs,parkReport with { Mode="CW" }).Alerts.Any(),"POTA matching, my grid, local log and notification switch");
        var parkNearby = prefs with { Popups=nearby };
        var unrestricted = Parks(parkNearby with { AlwaysShowPotaSpots=true }).Alerts.Single();
        Check(Parks(parkNearby,parkReport with { RxGrid="JO21AX" }).Alerts.Any() &&
            !Parks(parkNearby,parkReport with { RxGrid="JO22XX" }).Alerts.Any() &&
            !nearby.AllowsReceiver(unrestricted,scope.Grid),"POTA nearby and dashboard-only override");
        var timed = Feeds.ParsePota("""
            [{"activator":"K1ABC","reference":"US-1000","name":"Test Park","frequency":14074,"mode":"FT8","spotTime":"2026-12-31T12:00:00","expire":45},
             {"activator":"K1XYZ","spotter":"K1XYZ","comments":"Now QRT"},{"expire":0}]
            """,day);
        Check(timed.Skipped==0 && timed.Spots.Single().Park=="US-1000 · Test Park" &&
            !Radio.Analyze(scope,[timed],day.AddSeconds(45)).Alerts.Any(),"POTA name, QRT and server expiration");
        var scheduled = Feeds.ParseSchedule("""
            [{"activator":"K1ABC","reference":"US-1000","startDate":"2026-12-31","endDate":"2026-12-31","startTime":"11:45","endTime":"12:10"}]
            """) with { Checked=day };
        var cq = LogFile.Parse("261231_120000 14.074 Rx FT8 -10 0.1 412 CQ POTA K1ABC FN42")!;
        var decoded = new Feed("WSJT-X",day,[cq]);
        Check(!Radio.Analyze(scope,[scheduled],day,prefs).Alerts.Any() &&
            Radio.Analyze(scope,[decoded,scheduled],day,prefs).Alerts.Single().Park=="US-1000 (scheduled)" &&
            Radio.Analyze(scope,[decoded,scheduled],day.AddMinutes(10),prefs).Alerts.Single().Park=="Park unknown",
            "local CQ POTA, active schedule matching and end time");
        var cluster = Feeds.ParseCluster("""
            {"spots":[{"ts":"2026-12-31T12:00:00Z","remote":"K2ABC","source":"PA1RX","hz":14245000,"note":"USB POTA US-1234"},
             {"ts":"2026-12-31T12:00:00Z","remote":"DL1XYZ","source":"PA2RX","sourcegrid":"JO22AA","hz":14022000,"note":"CW POTA DE-1234"},
             {"ts":"2026-12-31T12:00:00Z","remote":"K1ABC/P","source":"PA3RX","sourcegrid":"JO22AA","hz":14074500,"note":"POTA"},
             {"ts":"2026-12-31T12:00:00Z","remote":"K1ABC","source":"K1ABC","hz":14245000,"note":"POTA SSB"},{}]}
            """);
        var voice = scope with { Modes=["CW","SSB","FT8"] };
        Scan ClusterScan(params Spot[] reports) => Radio.Analyze(voice,[cluster,pota,new("PSK",day,[..reports])],day,prefs);
        var rxProof = SpotOf("PA4ABC","JO22AA",14.074,"JO21");
        Check(cluster.Spots.Count==3 && cluster.Skipped==1 && ClusterScan().Alerts.Count()==2 &&
            ClusterScan().Alerts.Any(p => p.Park=="DE-1234" && p.Spot.Mode=="CW") &&
            ClusterScan().Alerts.Any(p => p.Park=="US-1234" && p.Spot.Mode=="FT8" && p.Spot.Source=="DX Cluster"),
            "DX Cluster comment, explicit grid, POTA frequency match and self-spot exclusion");
        Check(ClusterScan(rxProof).Alerts.Any(p => p.Spot.Mode=="SSB" && p.Spot.RxGrid=="JO22AA") &&
            !ClusterScan(rxProof,rxProof with { RxGrid="FN42" }).Alerts.Any(p => p.Spot.Mode=="SSB") &&
            !ClusterScan(rxProof with { Time=day.AddMinutes(-31) }).Alerts.Any(p => p.Spot.Mode=="SSB"),
            "DX Cluster uses only recent unambiguous PSK receiver grids");
        Check(Continents.Identify("DL1ABC","")==Continent.Europe && Continents.Identify("K1ABC","")==Continent.NorthAmerica &&
            Continents.Identify("PY2ABC","")==Continent.SouthAmerica && Continents.Identify("JA1ABC","")==Continent.Asia &&
            Continents.Identify("ZS6ABC","")==Continent.Africa && Continents.Identify("VK2ABC","")==Continent.Oceania &&
            Continents.Identify("DP0GVN","")==Continent.Antarctica && Continents.Identify("EA8/K1ABC","")==Continent.Africa &&
            Continents.Identify("KH6ABC","")==Continent.Oceania && Continents.Identify("K1ABC","JO62")==Continent.Europe &&
            Continents.Identify("?","")==Continent.None,"all seven continents, operating grids and portable prefixes");
        Check(!Parks(new Preferences { HiddenContinents=Continent.Europe }).Alerts.Any() &&
            Parks(new Preferences { HiddenContinents=Continent.NorthAmerica }).Alerts.Single().Direction=="Global",
            "park grid locates the activator without creating a receiver or band activity");
        var blocked = prefs with { HiddenContinents=Continent.NorthAmerica | Continent.Asia,
            AlwaysShowPotaSpots=true, AlwaysShowExpeditionSpots=true };
        var filterJson = System.Text.Json.JsonSerializer.Serialize(blocked);
        Check(System.Text.Json.JsonSerializer.Deserialize<Preferences>(filterJson)?.HiddenContinents==blocked.HiddenContinents &&
            !Parks(blocked,parkReport).Alerts.Any() && !ExpeditionScan(blocked,"JO22AA").Alerts.Any() &&
            Parks(prefs with { HiddenContinents=Continent.Europe },parkReport).Alerts.Any(),
            "continent filters persist and apply to targets rather than spotters, even with worldwide overrides");
        var active = Expedition.ActiveCalls([eventFeed],day);
        var exact = scope with { Watch=["4U1UN","JA*","DL1ABC/P",scope.Call] };
        var localTargets = prefs.Targets(exact,active);
        var worldwideTargets = (prefs with { AlwaysShowExpeditionSpots=true }).Targets(exact,active);
        var topics = LiveWatch.Topics(exact,localTargets,gridRules);
        var expanded = LiveWatch.Topics(exact,worldwideTargets,gridRules);
        Check(localTargets.SequenceEqual(["4U1UN","DL1ABC/P"]) && topics.Contains("pskr/filter/v2/+/+/DL1ABC.P/#") &&
            expanded.Except(topics).Single()=="pskr/filter/v2/+/+/VP8TEST/#" && !topics.Except(expanded).Any() &&
            new Preferences().Targets(exact,active).Contains("VP8TEST"),"MQTT exact targets, deduplication and regional versus worldwide expeditions");
        var detect = prefs with { SpotAlerts=new(PossibleEvents:true), Popups=gridRules with { PossibleEvents=true } };
        var possible = Radio.Analyze(scope,[new("Spots",day,[SpotOf("PA100RADIO","JO22AA"),SpotOf("GB80VE","FN42")])],day,detect).Alerts.Single();
        Check(possible.PossibleEvent && possible.Tag=="EVENT?" && possible.AlertCall=="PA100RADIO" &&
            detect.Popups.Reason(possible)=="Possible special event" && !TestScan(SpotOf("PA100RADIO","JO22AA")).Alerts.Any() &&
            Interests.PossibleEvent("DL75DARC") && Interests.PossibleEvent("TM100REF") &&
            !Interests.PossibleEvent("PA1ABC") && !Interests.PossibleEvent("K1ABC/P"),"optional international event matching and receiver filter");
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
        Check(restored.Options.Valid() && restored.Layout.Valid() &&
            !new DXAdvisor.CardLayout("002").Valid(),"legacy settings and layout checks");
        var placement = new DXAdvisor.WindowPlacement(-1500,120,950,650,true);
        Check(placement.Fit(new(-1920,0,1920,1080),1.25,new(830,565))==placement &&
            placement.Fit(new(0,0,1600,1000),1.25,new(830,565)) is { X:0,Y:120,Maximized:true },
            "window placement preserves negative monitor coordinates and recovers from a missing display");
        Check(new DXAdvisor.WindowPlacement(3500,2500,2400,1600,false).Fit(new(0,0,1600,1000),1.25,new(830,565))
            is { X:0,Y:0,Width:1280,Height:800 },"window fits the scaled work area after a resolution change");
        var miles = DistanceUnit.Miles;
        Check(restored.Options.Unit == DistanceUnit.Kilometers && miles.FromKm(4000) == 2485 &&
            miles.TryRead("186",300,out var same) && same == 300 &&
            miles.TryRead("100",300,out var changed) && changed == 161 &&
            miles.TryRead("0",300,out var zeroKm) && zeroKm == 0 && !miles.TryRead("12428",300,out _) &&
            (distance with { Unit=miles }).DistanceReason.Contains("186 mi"),"distance units and threshold conversion");
        var presets = restored with { Station=restored.Station with { Watch=[] } };
        var firstRun = presets.WithExamples();
        var list = DXAdvisor.WatchEntries.From(firstRun);
        var pinnedSettings = (list with { KeepRareOnTop=true }).Apply(firstRun);
        var reopened = DXAdvisor.WatchEntries.From(System.Text.Json.JsonSerializer.Deserialize<DXAdvisor.Settings>(
            System.Text.Json.JsonSerializer.Serialize(pinnedSettings))!);
        Check(!list.KeepRareOnTop && reopened.KeepRareOnTop &&
            !(reopened with { KeepRareOnTop=false }).Apply(pinnedSettings).Options.KeepRareOnTop,
            "rare station pinning defaults off and can be saved and disabled in the watchlist");
        Check(new[]{"HV0A","4U1UN","8J1RL","DP0GVN"}.All(target => list.Rare.Any(r => r.Call==target)) &&
            DXAdvisor.WatchEntries.ParseWatch("4U1UN, g4abc\r\n3Y0*",out var calls,out _) &&
            calls.SequenceEqual(["4U1UN","G4ABC","3Y0*"]) &&
            DXAdvisor.WatchEntries.ParseRare(DXAdvisor.WatchEntries.FormatRare(list.Rare),out var rareEntries,out _) &&
            rareEntries.SequenceEqual(list.Rare) && !DXAdvisor.WatchEntries.ParseWatch("invalid!",out _,out _) &&
            !DXAdvisor.WatchEntries.ParseRare("HV0A\nhv0a | Duplicate",out _,out _) &&
            new DXAdvisor.WatchEntries([],[]).Apply(firstRun).WithExamples().Options.Rare.Length == 0,
            "separate watchlist and rare station editors, rare examples and persistent removal");
        StabilityChecks.Run(Check);
        CheckPartialRbn(s,now,Check);
        CheckDns(now,Check);
        CheckRecovery(s,now,Check);
        CheckRetention(s,now,Check);
        CheckSources(s,psk,now,Check);
        CheckPacing(s,now,Check);
        var off = new Sources(false,false,false,false,false,false,false,false,false);
        Check(new Feeds().Read(scope,"missing",prefs with { Sources=off }).GetAwaiter().GetResult().Count == 0,
            "all HTTP and local sources off");
    }

    static void CheckOutlook(Action<bool,string> check)
    {
        var clock = new ManualTime(DateTimeOffset.Parse("2027-01-02T10:00:00Z"));
        var http = new ResponseQueue();
        var dir = Directory.CreateTempSubdirectory("dx-solar-");
        var state = Path.Combine(dir.FullName,"psk-next");
        var station = new Selection("JO22","",["20m"],["FT8"],[],4000,false);
        var off = new Sources(false,false,false,false,false,false,false,false,false);
        const string ham = """
            <solar><solardata><updated> 02 Jan 2027 0931 GMT</updated><kindex>8</kindex>
            <calculatedconditions>
              <band name="12m-10m" time="night">Poor</band><band name="80m-40m" time="day">Fair</band>
              <band name="30m-20m" time="day">Good</band><band name="17m-15m" time="day">Fair</band>
              <band name="12m-10m" time="day">Poor</band><band name="80m-40m" time="night">Good</band>
              <band name="30m-20m" time="night">Good</band><band name="17m-15m" time="night">Fair</band>
            </calculatedconditions></solardata></solar>
            """;
        const string primary = """
            {"observed_utc":"2027-01-02T10:00:00Z","current":{"kindex":{"value":null}},"bands":[
            {"name":"80m-40m","day":{"conditions":"Good"},"night":{"conditions":"Fair"}},
            {"name":"30m-20m","day":{"conditions":"Good"},"night":{"conditions":"Fair"}},
            {"name":"17m-15m","day":{"conditions":"Fair"},"night":{"conditions":"Poor"}},
            {"name":"12m-10m","day":{"conditions":"Fair"},"night":{"conditions":"Poor"}}]}
            """;
        void Reply(string body) => http.Responses.Enqueue(()=>new(System.Net.HttpStatusCode.OK){Content=new StringContent(body)});
        Feed Outlook(Feeds feeds) => feeds.ReadOutlook(default,false).GetAwaiter().GetResult();
        try
        {
            var feeds = new Feeds(http,clock,state);
            Reply(primary);
            var fresh = Outlook(feeds);
            check(fresh.Name=="W5MMW" && fresh.Kp==null && fresh.FullOutlook && http.Requests.Count==1,
                "full HF outlook without Kp needs no alternate request");
            check(fresh.HasOutlook(clock.Now.AddHours(6).AddTicks(-1)) && !fresh.HasOutlook(clock.Now.AddHours(6)) &&
                !fresh.HasOutlook(clock.Now.AddMinutes(-2)),"HF excludes future and exactly six-hour-old observations");
            clock.Now=clock.Now.AddMinutes(10);
            Reply(primary.Replace("10:00:00","03:00:00"));
            Reply(ham);
            var alt = Outlook(feeds);
            check(alt.Name=="HamQSL" && alt.FullOutlook && alt.Kp==null &&
                alt.Hf[0]==new HfRating("80m–40m","Fair","Good") && alt.Observed==DateTimeOffset.Parse("2027-01-02T09:31:00Z") &&
                alt.NextCheck==clock.Now.AddMinutes(10) && http.Requests.Last().Host=="www.hamqsl.com",
                "stale primary switches to ordered HamQSL ratings without importing Kp");
            clock.Now=clock.Now.AddMinutes(10);
            Reply(primary.Replace("Good","Unknown"));
            check(Outlook(feeds).Name=="HamQSL" && http.Requests.Count==4,"partial primary uses cached complete backup");
            clock.Now=clock.Now.AddMinutes(10);
            Reply(primary);
            check(Outlook(feeds).Name=="W5MMW" && http.Requests.Count==5,"full primary automatically recovers before the hourly backup deadline");
            feeds = new Feeds(http,clock,state);
            Reply("invalid");
            check(!Outlook(feeds).HasOutlook(clock.Now) && http.Requests.Count==6,"HamQSL hourly limit survives restart");
            clock.Now=clock.Now.AddMinutes(40);
            Reply("invalid");
            Reply("<solar/>");
            check(!Outlook(feeds).HasOutlook(clock.Now) && http.Requests.Count==8,"invalid backup cannot create ratings");
            File.WriteAllBytes(state,BitConverter.GetBytes(DateTimeOffset.MaxValue.UtcTicks));
            Reply("<receptionReports/>");
            var result=feeds.Read(station,null,new Preferences { Sources=off with { Psk=true } }).GetAwaiter().GetResult();
            check(result.Single().Status=="OK" && result.Single().NextCheck==clock.Now.AddMinutes(5),
                "corrupt far-future PSK deadline repaired on next request");

            bool? probe = null;
            var dns = new Feeds(http,clock,dnsProbe:(_,enabled)=>{probe=enabled;return Task.FromResult(false);});
            dns.Read(station,null,new Preferences { Sources=off with { PublicDns=true } }).GetAwaiter().GetResult();
            http.Responses.Enqueue(()=>throw new HttpRequestException(HttpRequestError.NameResolutionError));
            Reply(ham);
            Outlook(dns);
            clock.Now=clock.Now.AddSeconds(30);
            Outlook(dns);
            check(probe==false,"outlook DNS retry uses new preference before the next collection");
        }
        finally { dir.Delete(true); }
    }

    static void CheckLogging(Action<bool,string> check)
    {
        var dir = Directory.CreateTempSubdirectory("dx-log-test");
        try
        {
            var path = Path.Combine(dir.FullName,"logs","DXAdvisor.log");
            var clock = new ManualTime(DateTimeOffset.UtcNow);
            var station = new Selection("JO22","",["20m"],["CW"],[],4000,false);
            var file = Path.Combine(dir.FullName,"station.json");
            var settings = new DXAdvisor.Settings(station,"",false)
            {
                PinHf=true, Options=new Preferences { Logging=LogLevel.Trace, LogMinutes=180 }
            };
            DXAdvisor.SettingsStore.Save(file,settings);
            check(DXAdvisor.SettingsStore.Load(file,station,out _) is { PinHf:true, Options:{ Logging:LogLevel.Trace, LogMinutes:180 } },
                "pin and log settings survive restart");
            var log = new AppLog(path,clock);
            var prefs = new Preferences();
            log.Configure(prefs);
            log.Write("startup");
            log.Write("hidden",LogLevel.Debug);
            check(File.ReadAllText(path).Contains("startup") && !File.ReadAllText(path).Contains("hidden"),"normal logging by default");
            clock.Now = clock.Now.AddMinutes(59);
            log.Write("recent");
            clock.Now = clock.Now.AddMinutes(2);
            log.Trim();
            check(File.ReadAllLines(path) is [var line] && line.Contains("recent"),"idle rotation retains only the last hour");
            log.Configure(prefs with { Logging=LogLevel.Debug, LogMinutes=120 });
            log.Write("debug event",LogLevel.Debug);
            log.Write("hidden",LogLevel.Trace);
            clock.Now = clock.Now.AddMinutes(61);
            log = new AppLog(path,clock);
            log.Configure(prefs with { Logging=LogLevel.Trace, LogMinutes=120 });
            log.Write("trace event",LogLevel.Trace);
            var text = File.ReadAllText(path);
            check(text.Contains("debug event") && text.Contains("trace event") && !text.Contains("hidden"),"diagnostic levels and retained history after restart");
            log.Configure(prefs);
            check(!File.ReadAllText(path).Contains("debug event") && Directory.GetFiles(log.Folder).Length==1,"shorter retention applies immediately without archives");
            log.Error("test",new Exception("private data"));
            check(!File.ReadAllText(path).Contains("private data"),"logs omit exception messages");
            new AppLog(Path.Combine(path,"invalid"),clock).Write("unwritable");
        }
        finally { dir.Delete(true); }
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

    static void CheckPartialRbn(Selection station,DateTimeOffset now,Action<bool,string> check)
    {
        var clock = new ManualTime(now);
        var http = new ResponseQueue();
        var feeds = new Feeds(http,clock);
        var options = new Preferences { Sources=new(false,false,false,false,true,false,false,false,false) };
        Feed Fetch(string rows)
        {
            http.Responses.Enqueue(()=>new() { Content=new StringContent($$"""{"spots":[{{rows}}]}""") });
            return feeds.Read(station with { Call="" },null,options).GetAwaiter().GetResult().Single();
        }
        var good = $$"""{"timestamp":"{{now:O}}","frequency":7012.6,"mode":"CW","callsign":"K1ABC","spotter":"PA2RX"}""";
        var mixed = Fetch("null,"+good);
        clock.Now = now.AddMinutes(1);
        var failed = Fetch("{}");
        check(mixed.Skipped==1 && failed.Status=="Invalid response" && failed.LastSuccess==now &&
            failed.Spots.Single().Time==now && failed.HealthAt(clock.Now).Usable,
            "a wholly malformed RBN response keeps earlier valid reports and their timestamps");
        clock.Now = now.AddMinutes(2);
        var recovered = Fetch(good);
        check(recovered.Skipped==0 && recovered.LastSuccess==clock.Now && recovered.HealthAt(clock.Now).State=="OK",
            "RBN clears the partial-data warning on the next clean response");
    }

    static void CheckDns(DateTimeOffset now,Action<bool,string> check)
    {
        var clock = new ManualTime(now);
        var fake = new ResponseQueue();
        var dns = new DnsFallback(fake,clock);
        const string host = "db1.wspr.live";
        string? Resolve(string name=host) => dns.Resolve(name,CancellationToken.None).GetAwaiter().GetResult()?.ToString();
        HttpResponseMessage Answer(string json) => new() { Content=new StringContent(json) };
        const string success = """{"Status":0,"Answer":[{"type":5,"data":"alias.example"},{"type":1,"TTL":60,"data":"192.0.2.42"}]}""";
        var enabled = new Sources(PublicDns:true);
        check(!new Sources().PublicDns && System.Text.Json.JsonSerializer.Deserialize<Sources>(
            System.Text.Json.JsonSerializer.Serialize(enabled))!.PublicDns && Resolve("internal.local")==null && fake.Requests.Count==0,
            "DNS fallback is opt-in, persistent and restricted to known service names");
        fake.Responses.Enqueue(()=>Answer(success));
        check(Resolve()=="192.0.2.42" && Resolve()=="192.0.2.42" && fake.Requests.Single().AbsoluteUri==
            "https://cloudflare-dns.com/dns-query?name=db1.wspr.live&type=A","DNS fallback uses Cloudflare first and caches the address");
        clock.Now=now.AddMinutes(1);
        fake.Responses.Enqueue(()=>Answer("invalid JSON"));
        fake.Responses.Enqueue(()=>Answer(success));
        check(Resolve()=="192.0.2.42" && fake.Requests.Count==3 && fake.Requests.Last().Host=="dns.google",
            "expired DNS record is refreshed with Google if Cloudflare fails");
        clock.Now=now.AddMinutes(2);
        fake.Responses.Enqueue(()=>throw new TaskCanceledException());
        fake.Responses.Enqueue(()=>Answer("""{"Status":3}"""));
        check(Resolve()==null && Resolve()==null && fake.Requests.Count==5,"failed DNS lookups pause before retrying");
        Exception Failure(System.Net.Sockets.SocketError error) => new IOException("test",new System.Net.Sockets.SocketException((int)error));
        check(DnsFallback.LookupFailed(Failure(System.Net.Sockets.SocketError.TryAgain)) &&
            DnsFallback.LookupFailed(Failure(System.Net.Sockets.SocketError.HostNotFound)) &&
            !DnsFallback.LookupFailed(Failure(System.Net.Sockets.SocketError.ConnectionRefused)) &&
            !DnsFallback.LookupFailed(new HttpRequestException(HttpRequestError.SecureConnectionError)),
            "only name resolution errors qualify for DNS fallback");
    }

    static void CheckRetention(Selection station,DateTimeOffset now,Action<bool,string> check)
    {
        var clock = new ManualTime(now);
        var fake = new ResponseQueue();
        var input = new Feeds(fake,clock);
        var prefs = new Preferences { Sources=new(true,true,false,false,false,false,false,false,false) };
        var s = station with { Call="", Watch=["K1ABC"] };
        List<Feed> Read(bool healthy) => input.Read(s,null,prefs,healthy).GetAwaiter().GetResult();
        void Reply(string body) => fake.Responses.Enqueue(()=>new(System.Net.HttpStatusCode.OK){Content=new StringContent(body)});
        Reply("<receptionReports/>");
        Read(false);
        clock.Now=now.AddMinutes(5);
        Reply($"<receptionReports><receptionReport flowStartSeconds='{clock.Now.ToUnixTimeSeconds()}' senderCallsign='K1ABC' receiverCallsign='PA1RX' receiverLocator='JO22' frequency='7047500' mode='FT4'/></receptionReports>");
        check(Read(false).Sum(f=>f.Spots.Count)==1 && Read(true).Sum(f=>f.Spots.Count)==1 && fake.Requests.Count==2,
            "MQTT recovery retains recent target history without extra polling");
        clock.Now=now.AddMinutes(36);
        Reply("<receptionReports/>");
        check(Read(true).Sum(f=>f.Spots.Count)==0,"retained PSK target data expires normally");
        clock.Now=now.AddHours(2);
        Reply("<receptionReports/>");
        Read(true);
        check(input.CachedCount==1,"inactive target URL and stale feed are evicted");
    }

    static void CheckRecovery(Selection station,DateTimeOffset now,Action<bool,string> check)
    {
        var clock = new ManualTime(now);
        var fake = new ResponseQueue();
        var probes = new List<(string Host,bool Public)>();
        bool resolved = false;
        var input = new Feeds(fake,clock,dnsProbe:(host,enabled) =>
        {
            probes.Add((host,enabled));
            return Task.FromResult(resolved);
        });
        var options = new Preferences { Sources=new(false,false,true,false,false,false,false,false,false,true) };
        Feed Read() => input.Read(station,null,options).GetAwaiter().GetResult().Single();
        HttpResponseMessage Ok() => new(System.Net.HttpStatusCode.OK) { Content=new StringContent("""{"data":[]}""") };
        fake.Responses.Enqueue(()=>throw new HttpRequestException(HttpRequestError.NameResolutionError));
        var offline=Read();
        check(offline.RetryKind=="DNS" && offline.Detail.Contains("Cloudflare") &&
            offline.HealthAt(now).Times(now.AddSeconds(2)).Contains("DNS retry in 00:28"),"DNS status and countdown");
        foreach (int seconds in new[]{30,60,120,300,300})
        {
            var due = clock.Now.AddSeconds(seconds);
            var before = probes.Count;
            clock.Now=due.AddTicks(-1);
            check(Read().NextCheck==due && probes.Count==before,"no early DNS probe before "+seconds+" seconds");
            clock.Now=due;
            Read();
            check(probes.Count==before+1 && probes.Last()==("db1.wspr.live",true) && fake.Requests.Count==1,
                "DNS-only retry without a feed request at "+seconds+" seconds");
        }
        resolved=true;
        clock.Now=clock.Now.AddMinutes(5);
        fake.Responses.Enqueue(Ok);
        check(Read() is { Status:"OK",RetryKind:null } && Read().NextCheck==clock.Now.AddMinutes(5) && fake.Requests.Count==2,
            "DNS recovery fetches once then resumes normal WSPR pacing");
        var probeCount=probes.Count;
        clock.Now=clock.Now.AddMinutes(5);
        fake.Responses.Enqueue(()=>throw new HttpRequestException(HttpRequestError.ConnectionError));
        check(Read().NextCheck==clock.Now.AddMinutes(5),"uncertain WSPR sends retain the five-minute slot");
        clock.Now=clock.Now.AddMinutes(5);
        options=options with { Sources=options.Sources with { Wspr=false,Cluster=true } };
        foreach (int seconds in new[]{30,60,120,300})
        {
            fake.Responses.Enqueue(()=>throw new HttpRequestException(HttpRequestError.ConnectionError));
            var failed=Read();
            check(failed.RetryKind=="Connection" && failed.NextCheck==clock.Now.AddSeconds(seconds) && probes.Count==probeCount,
                "connection retry without DNS probe after "+seconds+" seconds");
            clock.Now=failed.NextCheck!.Value;
        }
        options=options with { Sources=options.Sources with { Wspr=true,Cluster=false } };
        fake.Responses.Enqueue(()=>throw new TaskCanceledException());
        check(Read().NextCheck==clock.Now.AddMinutes(5),"timeouts retain the normal poll interval");
        clock.Now=clock.Now.AddMinutes(5);
        foreach (int minutes in new[]{5,10,20,40,60,60})
        {
            fake.Responses.Enqueue(()=>new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
            check(Read().NextCheck==clock.Now.AddMinutes(minutes),"HTTP 503 backoff: "+minutes+" minutes");
            clock.Now=clock.Now.AddMinutes(minutes);
        }
        fake.Responses.Enqueue(Ok);
        check(Read().ServerFailures==0,"successful fetch resets server backoff");
        clock.Now=clock.Now.AddMinutes(5);
        fake.Responses.Enqueue(()=>new HttpResponseMessage(System.Net.HttpStatusCode.TooManyRequests)
            { Headers={ RetryAfter=new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(17)) } });
        var limited=Read();
        int sent = fake.Requests.Count;
        clock.Now=clock.Now.AddMinutes(16);
        check(limited.Status=="Rate limited" && Read().NextCheck==clock.Now.AddMinutes(1) && fake.Requests.Count==sent &&
            probes.Count==probeCount,"provider retry deadline blocks network retries and probes");

        var pskHttp = new ResponseQueue();
        var psk = new Feeds(pskHttp,clock,dnsProbe:(_,_) => Task.FromResult(resolved));
        var history = options with { Sources=options.Sources with { Wspr=false,Psk=true } };
        List<Feed> Poll() => psk.Read(station with { Watch=["VK1ABC"] },null,history).GetAwaiter().GetResult();
        pskHttp.Responses.Enqueue(()=>throw new HttpRequestException(HttpRequestError.NameResolutionError));
        var grid = Poll().First();
        check(grid.NextCheck==clock.Now.AddSeconds(30) && grid.RetryKind=="DNS", "PSK rotation shows the real grid DNS deadline");
        resolved=false;
        clock.Now=clock.Now.AddSeconds(30);
        check(Poll().First().NextCheck==clock.Now.AddMinutes(1) && pskHttp.Requests.Count==1,"PSK DNS-only retry does not advance rotation");
        resolved=true;
        clock.Now=clock.Now.AddMinutes(1);
        pskHttp.Responses.Enqueue(()=>new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content=new StringContent("<receptionReports/>") });
        check(Poll().First().Status=="OK" && pskHttp.Requests[0]==pskHttp.Requests[1],"PSK recovery retries the failed query first");
        clock.Now=clock.Now.AddMinutes(4);
        Poll();
        check(pskHttp.Requests.Count==2,"PSK recovery respects the next five-minute snapshot slot");
        clock.Now=clock.Now.AddMinutes(1);
        pskHttp.Responses.Enqueue(()=>throw new HttpRequestException(HttpRequestError.ConnectionError));
        Poll();
        clock.Now=clock.Now.AddSeconds(30);
        Poll();
        check(pskHttp.Requests.Count==3,"ambiguous PSK connection failure does not release the provider slot");
    }

    static void CheckSources(Selection station,Feed psk, DateTimeOffset now,Action<bool,string> check)
    {
        var clock = new ManualTime(now);
        var fake = new ResponseQueue();
        var input = new Feeds(fake,clock,dnsProbe:(_,_) => Task.FromResult(true));
        var prefs = new Preferences { Sources=new(false,true,false,false,false,false,false,false,false) };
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
        var prefs = new Preferences { Sources=new(false,true,false,false,false,false,false,false,false) };
        var s = station with { Call="PA0EX", Watch=["K1ABC","G4ABC","W1RX","VE3DX"] };
        HttpResponseMessage Reply(string text) => new(System.Net.HttpStatusCode.OK) { Content=new StringContent(text) };
        HttpResponseMessage Psk() => Reply("<receptionReports/>");
        List<Feed> Scan(Feeds source, Selection selection, Preferences options) =>
            source.Read(selection,null,options).GetAwaiter().GetResult();

        var extreme = new ResponseQueue();
        extreme.Responses.Enqueue(() =>
        {
            var response = Psk();
            response.Content.Headers.Expires = DateTimeOffset.MaxValue;
            return response;
        });
        var forecast = Scan(new Feeds(extreme,clock),s,prefs);
        check(forecast.Count==3 && forecast.First().Status=="OK" && forecast.First().NextCheck<=now.AddDays(7),
            "extreme HTTP expiry cannot overflow PSK forecasts");

        var polls=new Feeds(fake,clock);
        for (int i=0;i<6;i++) fake.Responses.Enqueue(Psk);
        var start=Scan(polls,s,prefs);
        check(start.Count==3 && fake.Requests.Count==1 && start.Skip(1).All(f=>f.Status=="Queued" &&
            !f.HealthAt(now).Warning && f.Checked==default) && start[1].NextCheck==now.AddMinutes(5),
            "grid, station and fallback share one PSK snapshot slot");
        clock.Now=now.AddMinutes(5).AddTicks(-1);
        Scan(polls,s with { Grid="FN42", Watch=["4U1UN"] },prefs);
        check(fake.Requests.Count==1,"changing grid or watch targets cannot bypass cooldown");
        for (int slot=1;slot<=5;slot++)
        {
            clock.Now=now.AddMinutes(slot*5);
            Task.WhenAll(polls.Read(s,null,prefs),polls.Read(s,null,prefs)).GetAwaiter().GetResult();
            check(fake.Requests.Count==slot+1,"one snapshot even with concurrent scans at minute "+slot*5);
        }
        check(fake.Requests[0]==fake.Requests[3] && fake.Requests[1]==fake.Requests[4] &&
            fake.Requests[1].Query.Contains(s.Call) && fake.Requests[2].Query.Contains("K1ABC") &&
            fake.Requests[5].Query.Contains("G4ABC"),"fallback calls share one turn without starving grid and station");

        var streamClock = new ManualTime(now);
        var history = new ResponseQueue();
        var source = new Feeds(history,streamClock);
        var streaming = prefs with { Sources=prefs.Sources with { Live=true } };
        for (int slot=0;slot<18;slot++)
        {
            streamClock.Now=now.AddMinutes(slot*5);
            history.Responses.Enqueue(Psk);
            source.Read(s,null,streaming,slot<4 || slot>=16).GetAwaiter().GetResult();
        }
        check(history.Requests.Count==18 && history.Requests.Take(4).Distinct().Count()==2 &&
            history.Requests.Take(4).Concat(history.Requests.Skip(16)).All(r => !r.Query.Contains("senderCallsign")) &&
            s.Watch.All(call => history.Requests.Any(r => r.Query.Contains(call))),
            "live stream suppresses target polling, outage rotates all calls, recovery restores normal cadence");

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

        var rbn=prefs with { Sources=new(false,false,false,false,true,false,false,false,false) };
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

        var weather=prefs with { Sources=new(false,false,false,true,false,false,false,false,false) };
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

        var kpClock = new ManualTime(DateTimeOffset.Parse("2026-12-31T14:00:00Z"));
        var kpHttp = new ResponseQueue();
        var solar = new Feeds(kpHttp,kpClock,dnsProbe:(_,_) => Task.FromResult(true));
        Feed ReadWeather() => Scan(solar,s,weather).Single();
        kpHttp.Responses.Enqueue(()=>Reply("""[{"time_tag":"2026-12-31T09:00:00","Kp":3.67},{"time_tag":"2026-12-31T12:00:00","Kp":null},{"time_tag":"2027-01-01T00:00:00","Kp":7}]"""));
        var utc = ReadWeather();
        check(utc.Observed==kpClock.Now.AddHours(-5) && utc.Kp==3.67 && kpHttp.Requests.Count==1,
            "NOAA timestamps are UTC, malformed and future rows do not mask a valid reading");
        kpClock.Now=kpClock.Now.AddHours(2);
        kpHttp.Responses.Enqueue(()=>Reply("""[{"time_tag":"2026-12-31T09:00:00","Kp":3.67}]"""));
        kpHttp.Responses.Enqueue(()=>Reply("""[{"time_tag":"2026-12-31T15:59:00","kp_index":3,"estimated_kp":2.67}]"""));
        var estimate = ReadWeather();
        check(estimate.Kp==2.67 && estimate.Detail.Contains("Stale") && kpHttp.Requests.Count==3,
            "stale three-hour Kp uses NOAA one-minute estimate");
        kpClock.Now=kpClock.Now.AddMinutes(10);
        kpHttp.Responses.Enqueue(()=>throw new HttpRequestException(HttpRequestError.NameResolutionError));
        kpHttp.Responses.Enqueue(()=>Reply("""{"observed_utc":"2026-12-31T16:00:00Z","current":{"kindex":{"value":4.33}},"outlook_27day":[{"kp":8}]}"""));
        var mirror = ReadWeather();
        check(mirror.Name=="W5MMW" && mirror.Kp==4.33 && mirror.Observed==kpClock.Now.AddMinutes(-10) &&
            kpHttp.Requests.Last().AbsoluteUri=="https://solar.w5mmw.net/solar.json" && ReadWeather()==mirror && kpHttp.Requests.Count==5,
            "NOAA DNS failure uses cached W5MMW snapshot without reading forecasts");
        kpClock.Now=kpClock.Now.AddMinutes(10);
        kpHttp.Responses.Enqueue(()=>Reply("""[{"time_tag":"2026-12-31T15:00:00","Kp":0}]"""));
        check(ReadWeather() is { Name:"NOAA",Kp:0 } && kpHttp.Requests.Count==6,"primary Kp automatically recovers, including quiet zero");
        kpClock.Now=kpClock.Now.AddMinutes(10);
        kpHttp.Responses.Enqueue(()=>throw new HttpRequestException(HttpRequestError.NameResolutionError));
        kpHttp.Responses.Enqueue(()=>Reply("""{"observed_utc":"2026-12-31T13:00:00Z","current":{"kindex":{"value":7}}}"""));
        check(ReadWeather() is { Name:"NOAA",Kp:0 },"older mirror snapshot does not displace a newer cached Kp reading");
        kpClock.Now=kpClock.Now.AddHours(7);
        kpHttp.Responses.Enqueue(()=>Reply("[]"));
        kpHttp.Responses.Enqueue(()=>Reply("not JSON"));
        kpHttp.Responses.Enqueue(()=>Reply("""{"observed_utc":"2026-12-31T16:00:00Z","current":{"kindex":{"value":4.33}}}"""));
        check(ReadWeather().CurrentKp(kpClock.Now)==null && kpHttp.Requests.Count==11,"expired backups never affect Kp scoring");

        var wspr=prefs with { Sources=new(false,false,true,false,false,false,false,false,false) };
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
        var parks=prefs with { Sources=prefs.Sources with { Psk=false,Pota=true } };
        fake.Responses.Enqueue(()=>Reply("[]"));
        fake.Responses.Enqueue(()=>Reply("[]"));
        var pota=Scan(other,s,parks);
        check(pota[0].Name=="POTA" && pota[0].NextCheck==clock.Now.AddMinutes(1) && pota[1].NextCheck==clock.Now.AddMinutes(15) &&
            fake.Requests.Last().Host=="api.pota.app" && Scan(other,s,parks).SequenceEqual(pota),"POTA polling and cache");
        var dx=prefs with { Sources=prefs.Sources with { Psk=false,Cluster=true } };
        fake.Responses.Enqueue(()=>Reply("""{"spots":[]}"""));
        var cluster=Scan(other,s,dx).Single();
        check(cluster.Name=="DX Cluster" && cluster.NextCheck==clock.Now.AddMinutes(2) &&
            fake.Requests.Last().Host=="api.g7vrd.co.uk" && Scan(other,s,dx).Single()==cluster,"DX Cluster polling and cache");
        var events=prefs with { Sources=new(false,false,false,false,false,false,true,false,false) };
        fake.Responses.Enqueue(()=>Reply("BEGIN:VCALENDAR\nEND:VCALENDAR"));
        var calendar=Scan(other,s,events).Single();
        check(calendar.NextCheck==clock.Now.AddDays(1) && calendar.CalendarValid(clock.Now.AddHours(25)) &&
            !calendar.CalendarValid(clock.Now.AddHours(37)),"daily calendar polling and expiration grace period");
    }
}
