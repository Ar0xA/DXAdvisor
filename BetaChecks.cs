using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

static class BetaChecks
{
    public static void Run(Action<bool,string> check)
    {
        var now=DateTimeOffset.UtcNow;
        var station=new Selection("JO22AA","PA0EX",["40m","20m"],["FT8","CW"],[],3000,false);
        var reports=Samples.Create();
        var original=Radio.Analyze(station,reports,now);
        Scan Analyze(Scoring settings) => Radio.Analyze(station,reports,now,new() { Scoring=settings });
        var baseline=original.Ranking.ToArray();
        check(Analyze(new() { Profile=ScoreProfile.Custom }).Ranking.Select(b=>b.Score)
            .SequenceEqual(baseline.Select(b=>b.Score)),"custom defaults reproduce Balanced");
        foreach (var profile in Enum.GetValues<ScoreProfile>())
        {
            var settings=new Scoring { Profile=profile,Custom=new(1,2,3,4,5,6) };
            var scan=Analyze(settings);
            check(Math.Abs(settings.Effective().Points().Sum()-100)<0.001 && scan.Ranking.All(b=>b.Score is >=0 and <=100) &&
                scan.Notifications.SequenceEqual(original.Notifications) && scan.Alerts.SequenceEqual(original.Alerts),
                $"bounded scores and unchanged alerts for {profile}");
        }
        check(Analyze(new() { Profile=ScoreProfile.MyStation }).Ranking.Single(b=>b.Band=="40m").Breakdown.Personal>
            baseline.Single(b=>b.Band=="40m").Breakdown.Personal,"My station increases the personal contribution");
        var filtered=Analyze(new() { ExcludeTx=true });
        check(filtered.Ranking.Single(b=>b.Band=="40m").Calls("CW")==0 &&
            filtered.Heard.Any() && filtered.Receivers.Any() && original.Receivers.SequenceEqual(filtered.Receivers) &&
            filtered.Heard.SequenceEqual(original.Heard) && filtered.Alerts.SequenceEqual(original.Alerts),
            "exclude own transmissions only from band activity");
        var custom=new Scoring { Profile=ScoreProfile.Custom,Custom=new(0,0,0,30,0,0), ExcludeTx=true };
        var settingsFile=new DXAdvisor.Settings(station,"",false) { Options=new() { Scoring=custom,
            Sources=new(HamCluster:true,HamRbn:true,Udp:true,UdpPort:2240) } };
        DXAdvisor.Settings Roundtrip(DXAdvisor.Settings config) =>
            DXAdvisor.SettingsStore.Parse(JsonSerializer.Serialize(config),station)!;
        var saved=Roundtrip(settingsFile);
        check(saved.Options.Scoring==custom && saved.Options.Sources==settingsFile.Options.Sources,
            "custom weights, exclusion and optional sources persist");
        var broken=Roundtrip(settingsFile with { Options=new() { Scoring=custom with { Custom=new(0,0,0,0,0,0) },
            Sources=new(Udp:true,UdpPort:-1) } });
        check(broken.Options.Scoring==new Scoring() && !broken.Options.Sources.Udp && broken.Station.Call==station.Call,
            "invalid scoring and local port recover without losing station");
        var history=new BandHistory();
        history.Record(now,baseline);
        history.Record(now,baseline);
        history.Record(now.AddMinutes(59),baseline);
        check(history.Read("20m",now.AddMinutes(59)).Count(x=>x!=null)==2 &&
            history.Read("20m",now.AddMinutes(60)).Count(x=>x!=null)==1,"one hour score history preserves gaps");
        history.Clear();
        check(history.Read("20m",now).All(x=>x==null),"history clears on profile changes");
        var duplicate=new Spot(now,14.074,"FT8","DL1ABC","PA1RX","JO62","JO22");
        var rank=Radio.Analyze(station,[new("PSK grid",now,[duplicate,duplicate with { Source="HamQTH Cluster" }])],now).Ranking.First();
        check(rank.Reporters==1 && rank.Calls("FT8")==1 && Recommendation.Caution(rank,now,false,false)!="",
            "duplicate feeds do not inflate coverage or distinct calls");
        check(Recommendation.Caution(baseline[0],now,true,false)!="" &&
            Recommendation.Caution(baseline[0],now,false,true)!="" &&
            Recommendation.Caution(baseline[0],now.AddMinutes(12),false,false)!="","limited coverage for truncation, outage or ageing reports");
        var cluster=Feeds.ParseCluster("""
            {"spots":[{"dxcall":"K1ABC","spotter":"PA2RX","freq":14074,"mode":"DIGI","comment":"FT8","time":"2027-01-02T10:00:00Z"}],
            "locations":[{"call":"K1ABC","source":"dxcc","grid":"FN42"},{"call":"PA2RX","source":"callbook","grid":"JO22"}]}
            """,true);
        check(cluster.Spots.Single() is { TxGrid:"",RxGrid:"JO22",Mode:"FT8",MHz:14.074 },"HamQTH cluster excludes country centroids");
        var rbn=Feeds.ParseHamRbn("""
            {"spots":[{"dxcall":"K1ABC","freq":14021,"age":8,"mode":"CW","skimmers":[{"call":"PA1RX","snr":19}]}],
            "locations":[{"call":"PA1RX","source":"skimmer","grid":"JO22"}]}
            """,now);
        check(rbn.Spots.Single() is { RxGrid:"JO22",Mode:"CW",Snr:19 } r && r.Time==now.AddSeconds(-8),
            "HamQTH RBN skimmer and group age");
        DecodeChecks(check);
    }

    static void DecodeChecks(Action<bool,string> check)
    {
        var reader=new DecodeReader();
        var now=DateTimeOffset.Parse("2027-01-02T00:00:02Z");
        List<byte> bytes=[];
        void Word(uint n)
        {
            var b=new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b,n);
            bytes.AddRange(b);
        }
        void Text(string s) { Word((uint)s.Length); bytes.AddRange(Encoding.UTF8.GetBytes(s)); }
        void Header(uint type) { bytes.Clear(); Word(0xadbccbda); Word(3); Word(type); Text("WSJT-X"); }
        Header(1);Word(0);Word(14074000);Text("FT8");
        reader.Read(bytes.ToArray(),now);
        Header(2);bytes.Add(1);Word(86385000);Word(unchecked((uint)-11));Word(0);Word(0);Word(350);
        Text("~");Text("CQ JA1ABC PM95");bytes.AddRange([0,0]);
        var packet=bytes.ToArray();
        var decode=reader.Read(packet,now);
        check(decode is { Tx:"JA1ABC",TxGrid:"PM95",Snr:-11,MHz:14.074 } &&
            decode.Time==now.AddSeconds(-17),"UDP decode handles midnight and signed SNR");
        var log=LogFile.Parse("270101_235945 14.074 Rx FT8 -11 0.1 350 CQ JA1ABC PM95");
        check(log?.Key==decode?.Key && log!=null,"UDP and ALL.TXT share a duplicate key");
        packet[^1]=1;
        check(reader.Read(packet,now)==null && reader.Read(packet.AsSpan(0,30),now)==null,
            "off-air and malformed datagrams ignored");
        packet[^1]=0; packet[22]=0;
        check(reader.Read(packet,now)==null,"UDP replay ignored");
    }
}
