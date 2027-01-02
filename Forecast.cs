using System.IO.Compression;
using System.Text.Json;


enum ForecastSource { Off, Local, Server }

record ForecastOptions(ForecastSource Source=ForecastSource.Off, int Watts=100, string Server="", int Antenna=0)
{
    public bool Valid() => Enum.IsDefined(Source) && Watts is >=1 and <=1500 && Antenna is >=0 and <=2 &&
        (Source!=ForecastSource.Server || Uri.TryCreate(Server,UriKind.Absolute,out var uri) &&
        (uri.Scheme=="https" || uri.Scheme=="http" && uri.IsLoopback) &&
        uri.UserInfo=="" && uri.PathAndQuery=="/" && uri.Fragment=="");
}

record ForecastCell(string Band,string Mode,int Hour,int Score,double? Snr=null)
{
    public string Rating => Score>=70 ? "Good" : Score>=30 ? "Possible" : "Difficult";
}

class Forecast
{
    static readonly (string Band,double Ft8,double Cw,double Ssb)[] frequencies =
    [
        ("80m",3.573,3.530,3.750),("60m",5.357,5.3585,5.354),
        ("40m",7.074,7.030,7.150),("30m",10.136,10.115,0),
        ("20m",14.074,14.030,14.250),("17m",18.1,18.08,18.14),
        ("15m",21.074,21.03,21.3),("12m",24.915,24.9,24.95),("10m",28.074,28.03,28.4)
    ];
    public static readonly string[] Modes = ["FT8","CW","SSB"];
    public readonly List<ForecastCell> Cells = [];
    public string Details = "";
    public double? Muf;
    public static string[] Supported(string[] bands) => frequencies.Where(f=>bands.Contains(f.Band)).Select(f=>f.Band).ToArray();

    public ForecastCell? Suggestion(int hour,string[] modes) =>
        Cells.Where(c=>c.Hour==hour && modes.Contains(c.Mode)).MaxBy(c=>c.Score);

    public ForecastCell? BetterHour(DateTime now,string[] modes)
    {
        var current=Suggestion(now.Hour,modes);
        if (current==null || current.Score>=70) return null;
        for (int i=1;i<=5 && now.AddHours(i).Month==now.Month;i++)
        {
            var next=Suggestion(now.AddHours(i).Hour,modes);
            if (next!=null && next.Score>current.Score && next.Rating!=current.Rating) return next;
        }
        return null;
    }

    public static bool Covers(DateTime start,DateTime now,int hours) =>
        now>=start && now<start.AddHours(hours) && now.Month==start.Month;

    public static async Task<Forecast> Run(ForecastOptions options,string origin,string target,string[] bands,
        DateTime utc,CancellationToken token)
    {
        if (!options.Valid() || options.Source==ForecastSource.Off || Radio.Position(origin)==null ||
            Radio.Position(target)==null || origin[..4]==target[..4] || Supported(bands).Length==0)
            throw new ArgumentException("Invalid forecast request");
        var tx=Radio.Position(origin[..4])!.Value;
        var rx=Radio.Position(target[..4])!.Value;
        var result=new Forecast();
        if (options.Source==ForecastSource.Local)
            result=await ForecastWorker.Run(options,origin,target,bands,utc,token).ConfigureAwait(false);
        else
        {
            foreach (var mode in Modes)
            {
                if (mode=="SSB" && Supported(bands).All(b=>b=="30m")) continue;
                var query=FormattableString.Invariant($"/api/propagation?deLat={tx.Lat}&deLon={tx.Lon}&dxLat={rx.Lat}&dxLon={rx.Lon}&mode={mode}&power={options.Watts}&antenna=isotropic");
                var json=await client.GetStringAsync(new Uri(new Uri(options.Server),query),token);
                result.ReadServer(json,mode,options.Watts,Supported(bands),utc);
            }
        }
        if (!result.Cells.Any(c=>c.Hour==utc.Hour)) throw new InvalidDataException();
        return result;
    }

    static readonly HttpClient client=new(new HttpClientHandler { AllowAutoRedirect=false,UseCookies=false })
        { Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=512_000 };

    internal void ReadServer(string json,string mode,int watts,string[] bands,DateTime utc)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        if (root.GetProperty("mode").GetString()!=mode || root.GetProperty("power").GetInt32()!=watts ||
            root.GetProperty("currentHour").GetInt32()!=utc.Hour || root.GetProperty("month").GetInt32()!=utc.Month)
            throw new InvalidDataException();
        var model=root.GetProperty("model").GetString();
        var label=model=="Built-in estimation" ? "built-in estimate" :
            model=="ITU-R P.533-14" ? model : "server estimate";
        Details+=$"{mode} · {label}\n";
        if (root.TryGetProperty("muf",out var muf) && muf.ValueKind==JsonValueKind.Number &&
            muf.TryGetDouble(out var value) && value is >0 and <150) Muf=value;
        var hourly=root.GetProperty("hourlyPredictions");
        foreach (var band in bands)
        {
            if (band=="30m" && mode=="SSB" || !hourly.TryGetProperty(band,out var rows)) continue;
            foreach (var item in rows.EnumerateArray())
                if (item.ValueKind==JsonValueKind.Object && item.GetProperty("hour").GetInt32() is >=0 and <24 and var h &&
                    item.GetProperty("reliability").ValueKind==JsonValueKind.Number &&
                    item.GetProperty("reliability").TryGetInt32(out int score) && score is >=0 and <=100)
                    Cells.Add(new(band,mode,h,score));
        }
    }

    static string Resource(string name)
    {
        using var stream=typeof(Forecast).Assembly.GetManifestResourceStream("DXAdvisor.Propagation."+name)!;
        using var reader=new StreamReader(name.EndsWith(".gz") ? new GZipStream(stream,CompressionMode.Decompress) : stream);
        return reader.ReadToEnd();
    }

    record Cell(double? rel,double? snr);
    record Row(int hour,double? muf,Cell[] cells);
    static string Coefficients(int month)
    {
        using var stream=typeof(Forecast).Assembly.GetManifestResourceStream("DXAdvisor.Propagation.coeffs.json.gz")!;
        using var gzip=new GZipStream(stream,CompressionMode.Decompress);
        using var doc=JsonDocument.Parse(gzip);
        var root=doc.RootElement;
        var monthly=root.GetProperty("months")[month-1];
        var ccir=root.GetProperty("fof2").GetProperty("CCIR")[month-1];
        return JsonSerializer.Serialize(new { monthly,ccir,index=month-1 });
    }

    internal void Calculate(ForecastOptions options,(double Lat,double Lon) tx,(double Lat,double Lon) rx,
        string[] bands,DateTime utc)
    {
        var series=JsonSerializer.Deserialize<Dictionary<string,double>>(Resource("ssn.json"))!;
        if (!series.TryGetValue(utc.ToString("yyyy-MM",System.Globalization.CultureInfo.InvariantCulture),out var ssn2))
            throw new InvalidDataException("No solar estimate for this month");
        var ssn=(int)Math.Round(ssn2*0.6);
        string antenna=new[]{"samples/sample.23","samples/sample.22","default/isotrope"}[options.Antenna];
        Details=$"VOACAP · monthly estimate · SSN ≈ {ssn}\nRequired SNR (dB-Hz) · FT8 13 · CW 38 · SSB 48";
        using var engine=new ForecastEngine();
        engine.Eval(Resource("voa.js.gz"));
        engine.Eval("const m="+Coefficients(utc.Month)+",data={coeffs:{months:{[m.index]:m.monthly},fof2:{CCIR:{[m.index]:m.ccir}}},antennas:"+Resource("antennas.json")+"}");
        foreach (var mode in Modes)
        {
            var selected=frequencies.Where(f=>bands.Contains(f.Band) && (mode!="SSB" || f.Ssb>0)).ToArray();
            if (selected.Length==0) continue;
            var args=new {
                tlat=tx.Lat,tlon=tx.Lon,rlat=rx.Lat,rlon=rx.Lon,month=utc.Month,year=utc.Year,
                ssn,power=options.Watts/1000d,noise=145,minAngle=3,reqRel=90,
                reqSnr=mode=="FT8" ? 13 : mode=="CW" ? 38 : 48,
                freqs=selected.Select(f=>mode=="FT8" ? f.Ft8 : mode=="CW" ? f.Cw : f.Ssb),
                tant=antenna,rant=antenna,method=30,longPath=false,
                first=utc.Hour==0 ? 24 : utc.Hour,last=(utc.Hour+4)%24+1
            };
            var json=engine.Eval("VOA.calculate(data,"+JsonSerializer.Serialize(JsonSerializer.Serialize(args))+")");
            foreach (var row in JsonSerializer.Deserialize<Row[]>(json)!)
            {
                if (row.hour==utc.Hour && row.muf is >0 and <150) Muf=row.muf;
                for (int i=0;i<Math.Min(selected.Length,row.cells.Length);i++)
                    if (row.cells[i].rel is >=0 and <=1 and double rel)
                        Cells.Add(new(selected[i].Band,mode,row.hour,(int)Math.Round(rel*100),row.cells[i].snr));
            }
        }
    }
}
