using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

sealed class Feeds(HttpMessageHandler? handler = null, TimeProvider? clock = null)
{
    readonly TimeProvider time = clock ?? TimeProvider.System;
    readonly HttpClient http = new(handler ?? new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 12_000_000,
        DefaultRequestHeaders = { { "User-Agent","DXAdvisor/1.0 (local amateur radio dashboard)" } }
    };
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,Feed> cache = new();
    readonly System.Collections.Concurrent.ConcurrentDictionary<string,DateTimeOffset> limitedUntil = new();
    readonly SemaphoreSlim gate = new(1);

    public async Task<List<Feed>> Read(Selection s, string? log, Preferences preferences)
    {
        await gate.WaitAsync();
        try
        {
            var grid = s.Grid[..4];
            var query = $"""
                SELECT toUnixTimestamp(time) AS ts,frequency,tx_sign,rx_sign,tx_loc,rx_loc,snr
                FROM wspr.rx WHERE time >= now() - INTERVAL 30 MINUTE
                AND (startsWith(rx_loc,'{grid}') OR startsWith(tx_loc,'{grid}'))
                ORDER BY time DESC LIMIT 5000 FORMAT JSON
                """;
            var enabled = preferences.Sources;
            var jobs = new List<Task<Feed>>();
            if (enabled.Psk)
            {
                jobs.Add(Fetch("PSK grid", PskUrl("callsign="+grid+"&modify=grid"),5,ParsePsk));
                if (s.Call != "")
                    jobs.Add(Fetch("PSK station",PskUrl("callsign="+Uri.EscapeDataString(s.Call)),5,ParsePsk));
                foreach (var target in preferences.Targets(s,[]).Where(t => t != s.Call).Take(3))
                    jobs.Add(Fetch("PSK "+target,PskUrl("senderCallsign="+Uri.EscapeDataString(target)),5,ParsePsk));
            }
            if (enabled.Wspr)
                jobs.Add(Fetch("WSPR","https://db1.wspr.live/?query="+Uri.EscapeDataString(query),5,ParseWspr));
            if (enabled.Noaa)
                jobs.Add(Fetch("NOAA","https://services.swpc.noaa.gov/products/noaa-planetary-k-index.json",10,ParseKp));
            if (enabled.Calendar)
                jobs.Add(Fetch("HamDXMap","https://hamdxmap.com/en/expeditions/calendar.ics",360,Expedition.Parse));
            if (enabled.Rbn)
            {
                const string rbn = "https://activities.carrierwave.app/v1/rbn/spots?limit=500";
                jobs.Add(Fetch("RBN sample",rbn,1,ParseRbn));
                if (s.Call != "")
                    jobs.Add(Fetch("RBN station",rbn+"&call="+Uri.EscapeDataString(s.Call),3,ParseRbn));
            }
            var feeds = (await Task.WhenAll(jobs)).ToList();
            if (enabled.Log)
                feeds.Add(log == null ? new("WSJT-X",DateTimeOffset.UtcNow,[],"No log") : LogFile.Read(log));
            return feeds;
        }
        finally { gate.Release(); }
    }

    static string PskUrl(string filter) =>
        "https://retrieve.pskreporter.info/query?"+filter+"&flowStartSeconds=-1800&rptlimit=5000&noactive=1&nolocator=1";

    async Task<Feed> Fetch(string name, string url, int minutes, Func<string,Feed> parse)
    {
        var now = time.GetUtcNow();
        if (cache.TryGetValue(url,out var hit) && hit.NextCheck > now) return hit;
        var host = new Uri(url).Host;
        if (limitedUntil.TryGetValue(host,out var resume) && resume > now)
            return (hit ?? new Feed(name,default,[])) with { Status="Rate limited", NextCheck=resume,
                Detail="Requests paused for this service." };

        Feed Failure(string state,string reason,DateTimeOffset? retry = null)
        {
            var end = time.GetUtcNow();
            var next = end.AddMinutes(Math.Min(5,minutes));
            if (retry > next) next = retry.Value;
            if (state == "Rate limited") next = limitedUntil.AddOrUpdate(host,next,(_,old) => old > next ? old : next);
            // Keep the original timestamps. Old reports must age out even during an outage.
            var last = hit ?? new Feed(name,end,[]);
            return cache[url] = last with { Checked=end,Status=state,Detail=reason,NextCheck=next };
        }
        try
        {
            using var response = await http.GetAsync(url);
            if (!response.IsSuccessStatusCode)
            {
                var retry = response.Headers.RetryAfter;
                var when = retry?.Date ?? time.GetUtcNow()+retry?.Delta;
                int code = (int)response.StatusCode;
                return Failure(code == 429 ? "Rate limited" : $"HTTP {code}",
                    code == 429 ? "Request limit reached." : "Service returned an error.",when);
            }
            var body = await response.Content.ReadAsStringAsync();
            var result = parse(body);
            var received = time.GetUtcNow();
            return cache[url] = result with { Name=name,Checked=received,LastSuccess=received,
                NextCheck=received.AddMinutes(minutes) };
        }
        catch (OperationCanceledException) { return Failure("Timeout","No response within 10 seconds."); }
        catch (HttpRequestException e)
        {
            return Failure("Offline",e.HttpRequestError switch
            {
                HttpRequestError.NameResolutionError => "DNS lookup failed.",
                HttpRequestError.SecureConnectionError => "TLS connection failed.",
                HttpRequestError.ConnectionError => "Could not connect to server.",
                _ => "Request failed: "+e.HttpRequestError
            });
        }
        catch (IOException) { return Failure("Offline","Connection interrupted."); }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or JsonException or
            System.Xml.XmlException or KeyNotFoundException or ArgumentException or OverflowException)
        {
            return Failure("Invalid response","Could not read the returned "+name+" data.");
        }
    }

    static string Mode(string value) => value.ToUpperInvariant() switch
    {
        "USB" or "LSB" or "PHONE" => "SSB", "JS8CALL" => "JS8", var m => m
    };
    public static Feed ParsePsk(string body)
    {
        var xml = XDocument.Parse(body);
        if (xml.Root?.Name.LocalName != "receptionReports" || xml.Descendants("error").Any()) throw new FormatException();
        List<Spot> items = [];
        int rejected = 0;
        foreach (var x in xml.Descendants("receptionReport"))
        {
            string Field(string key) => ((string?)x.Attribute(key) ?? "").Trim().ToUpperInvariant();
            if (!long.TryParse(Field("flowStartSeconds"),out var ts) || ts is < 0 or > 253402300799 ||
                !double.TryParse(Field("frequency"),out var hz) || !double.IsFinite(hz) || hz <= 0 ||
                Field("senderCallsign") == "" || Field("mode") == "")
            {
                rejected++;
                continue;
            }
            items.Add(new(DateTimeOffset.FromUnixTimeSeconds(ts),hz/1e6,Mode(Field("mode")),
                Field("senderCallsign"),Field("receiverCallsign"),Field("senderLocator"),Field("receiverLocator"),
                int.TryParse(Field("sNR"),out var snr) ? snr : null));
        }
        if (rejected > 0 && items.Count == 0) throw new FormatException();
        return new("",default,items) { Skipped=rejected };
    }

    public static Feed ParseWspr(string body)
    {
        using var doc = JsonDocument.Parse(body);
        List<Spot> items = [];
        foreach (var row in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            string Field(string key) => row.GetProperty(key).ToString().ToUpperInvariant();
            items.Add(new(DateTimeOffset.FromUnixTimeSeconds(long.Parse(Field("ts"))),double.Parse(Field("frequency"))/1e6,
                "WSPR",Field("tx_sign"),Field("rx_sign"),Field("tx_loc"),Field("rx_loc"),int.Parse(Field("snr")),"WSPR"));
        }
        return new("",default,items);
    }

    public static Feed ParseRbn(string body)
    {
        using var doc = JsonDocument.Parse(body);
        List<Spot> items = [];
        foreach (var row in doc.RootElement.GetProperty("spots").EnumerateArray())
            items.Add(new(row.GetProperty("timestamp").GetDateTimeOffset(),row.GetProperty("frequency").GetDouble()/1000,
                Mode(row.GetProperty("mode").ToString()),row.GetProperty("callsign").ToString().ToUpperInvariant(),
                row.GetProperty("spotter").ToString().ToUpperInvariant(),Snr:row.GetProperty("snr").GetInt32(),Source:"RBN"));
        return new("",default,items);
    }

    public static Feed ParseKp(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var row = doc.RootElement.EnumerateArray().Last();
        var observed = row.GetProperty("time_tag").GetDateTimeOffset();
        double value = double.Parse(row.GetProperty("Kp").ToString());
        if (!double.IsFinite(value) || value is < 0 or > 9) throw new FormatException();
        return new Feed("",default,[],Kp:value) { Observed=observed };
    }
}

static class LogFile
{
    public static string? Find()
    {
        if (Environment.GetEnvironmentVariable("DX_LOG") is { Length: > 0 } path) return path;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[] { Path.Combine(local,"WSJT-X","ALL.TXT"),Path.Combine(local,"wsjtx","ALL.TXT"),
            Path.Combine(home,"Library","Application Support","WSJT-X","ALL.TXT") }.FirstOrDefault(File.Exists);
    }

    public static Feed Read(string path)
    {
        try
        {
            using var file = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            file.Position = Math.Max(0,file.Length-2_000_000);
            using var reader = new StreamReader(file);
            if (file.Position > 0) reader.ReadLine();
            List<Spot> items = [];
            var now = DateTimeOffset.UtcNow;
            DateTimeOffset? latest = null;
            while (reader.ReadLine() is {} line)
            {
                if (Parse(line) is not {} p) continue;
                if (p.Time <= now.AddMinutes(1) && (latest == null || p.Time > latest)) latest=p.Time;
                if (p.Time >= now.AddMinutes(-30)) items.Add(p);
            }
            return new Feed("WSJT-X",now,items) { Observed=latest };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new("WSJT-X",DateTimeOffset.UtcNow,[],"Unreadable")
            {
                Detail=e is FileNotFoundException or DirectoryNotFoundException ? "File missing. Check Station & filters." :
                    e is UnauthorizedAccessException ? "Read access denied." : "Check the selected log path."
            };
        }
    }

    public static Spot? Parse(string line)
    {
        var cols = line.ToUpperInvariant().Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        if (cols.Length < 9 || cols[2] != "RX" ||
            !DateTimeOffset.TryParseExact(cols[0],"yyMMdd_HHmmss",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var time) ||
            !double.TryParse(cols[1],NumberStyles.Float,CultureInfo.InvariantCulture,out var mhz) || !int.TryParse(cols[4],out var snr)) return null;
        // CQ [direction] sender [grid] or recipient sender report.
        int index = cols[7] == "CQ" && cols.Length > 9 && Regex.IsMatch(cols[8],@"^([A-Z]{1,4}|\d{3})$") ? 9 : 8;
        var call = cols[index].Trim('<','>');
        if (!Regex.IsMatch(call,@"^[A-Z0-9/]{3,18}$") || !call.Any(char.IsDigit) || !call.Any(char.IsLetter) ||
            call is "RR73" or "73" || Radio.Position(call) != null) return null;
        var grid = cols.Length > index+1 && cols[index+1] != "RR73" && Radio.Position(cols[index+1]) != null ? cols[index+1] : "";
        return new(time,mhz,cols[3],call,"Local",grid,Snr:snr,Source:"WSJT-X");
    }
}
