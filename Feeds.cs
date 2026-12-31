using System.Net.Http.Headers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

sealed class Feeds(HttpMessageHandler? handler = null, TimeProvider? clock = null, string? pskState = null)
{
    readonly TimeProvider time = clock ?? TimeProvider.System;
    readonly HttpClient http = new(handler ?? new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 12_000_000,
        DefaultRequestHeaders = { { "User-Agent","DXAdvisor/0.2b (local amateur radio dashboard)" } }
    };
    readonly ConcurrentDictionary<string,Feed> cache = new();
    readonly ConcurrentDictionary<string,DateTimeOffset> limitedUntil = new();
    readonly SemaphoreSlim gate = new(1);
    DateTimeOffset pskNext;
    DateTimeOffset wsprNext;
    readonly ConcurrentDictionary<string,(DateTimeOffset? Modified,EntityTagHeaderValue? Tag)> validators = new();

    public async Task<List<Feed>> Read(Selection s, string? log, Preferences preferences)
    {
        await gate.WaitAsync();
        try
        {
            var grid = s.Grid[..4];
            var enabled = preferences.Sources;
            var jobs = new List<Task<Feed>>();
            var snapshots = enabled.Psk ? ReadPsk(s,preferences) : Task.FromResult(Array.Empty<Feed>());
            if (enabled.Wspr)
            {
                var bands = string.Join(",",s.Bands.Select(b => b switch
                {
                    "70cm" => 432, "23cm" => 1296, _ => (int)Radio.Bands[b].Low
                }).Distinct());
                var query = $"""
                    SELECT toUnixTimestamp(time) AS ts,frequency,tx_sign,rx_sign,tx_loc,rx_loc,snr
                    FROM wspr.rx WHERE time >= now() - INTERVAL 30 MINUTE AND band IN ({bands})
                    AND (startsWith(rx_loc,'{grid}') OR startsWith(tx_loc,'{grid}'))
                    ORDER BY time DESC LIMIT 5000 FORMAT JSON
                    """;
                jobs.Add(ReadWspr("https://db1.wspr.live/?query="+Uri.EscapeDataString(query)));
            }
            if (enabled.Noaa)
                jobs.Add(Fetch("NOAA","https://services.swpc.noaa.gov/products/noaa-planetary-k-index.json",10,ParseKp));
            if (enabled.Calendar)
                jobs.Add(Fetch("HamDXMap","https://hamdxmap.com/en/expeditions/calendar.ics",1440,Expedition.Parse));
            if (enabled.Rbn)
            {
                const string rbn = "https://activities.carrierwave.app/v1/rbn/spots?limit=500";
                var sample = Fetch("RBN sample",rbn,1,ParseRbn);
                jobs.Add(sample);
                if (s.Call != "")
                {
                    // Check the sample response before making a second request to the same host.
                    await sample;
                    jobs.Add(Fetch("RBN station",rbn+"&call="+Uri.EscapeDataString(s.Call),3,ParseRbn));
                }
            }
            var feeds = (await Task.WhenAll(jobs)).ToList();
            feeds.InsertRange(0,await snapshots);
            if (enabled.Log)
                feeds.Add(log == null ? new("WSJT-X",DateTimeOffset.UtcNow,[],"No log") : LogFile.Read(log));
            return feeds;
        }
        finally { gate.Release(); }
    }

    // The limit applies to the whole PSK service. Read() holds the scan gate while
    // this rotation picks one due URL. Pending lookups never sleep on the UI scan.
    async Task<Feed[]> ReadPsk(Selection s,Preferences preferences)
    {
        const int interval = 5;
        var grid = s.Grid[..4];
        var requests = new List<(string Name,string Url)>
        {
            ("PSK grid",PskUrl("callsign="+grid+"&modify=grid"))
        };
        if (s.Call != "")
            requests.Add(("PSK station",PskUrl("callsign="+Uri.EscapeDataString(s.Call))));
        foreach (var target in preferences.Targets(s,[]).Where(t => t != s.Call).Take(3))
            requests.Add(("PSK "+target,PskUrl("senderCallsign="+Uri.EscapeDataString(target))));

        DateTimeOffset Due(string url) => cache.GetValueOrDefault(url)?.NextCheck ?? default;
        var first = requests.MinBy(r => Due(r.Url));
        var now = time.GetUtcNow();
        var host = new Uri(first.Url).Host;
        if (pskNext <= now && Due(first.Url) <= now && limitedUntil.GetValueOrDefault(host) <= now)
        {
            try
            {
                // Reserve the slot before sending. A second window or a quick restart
                // must not generate a second initial grid lookup.
                using var stamp = pskState == null ? null : OpenStamp(pskState);
                if (stamp != null) pskNext = ReadStamp(stamp);
                if (pskNext <= now)
                {
                    pskNext = now.AddMinutes(interval);
                    SaveStamp(stamp,pskNext);
                    var response = await Fetch(first.Name,first.Url,interval,ParsePsk);
                    pskNext = response.NextCheck ?? time.GetUtcNow().AddMinutes(interval);
                    SaveStamp(stamp,pskNext);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (pskNext <= now) pskNext = now.AddMinutes(1);
                return requests.Select(r => (cache.GetValueOrDefault(r.Url) ?? new Feed(r.Name,default,[]))
                    with { Status="Paused",Detail="Cannot access the shared PSK timer. Check file permissions or other running copies.",
                        NextCheck=pskNext }).ToArray();
            }
        }

        // NextCheck is a forecast for the UI. Keep the actual cache deadlines
        // separate so editing a call or disabling a source cannot postpone other jobs.
        var next = pskNext;
        var projected = new Dictionary<string,Feed>();
        foreach (var (name,url) in requests.OrderBy(r => Due(r.Url)))
        {
            var entry = cache.GetValueOrDefault(url) ?? new Feed(name,default,[],"Queued")
                { Detail="Waiting for a PSK Reporter time slot." };
            if (limitedUntil.TryGetValue(host,out var resume) && resume > now)
            {
                projected[url] = entry with { Status="Rate limited",NextCheck=resume,
                    Detail="All snapshots paused until the service can be retried." };
                continue;
            }
            if (entry.NextCheck > next) next = entry.NextCheck.Value;
            projected[url] = entry with { NextCheck=next };
            next = next.AddMinutes(interval);
        }
        return requests.Select(r => projected[r.Url]).ToArray();
    }

    static FileStream OpenStamp(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }

    static DateTimeOffset ReadStamp(FileStream file)
    {
        if (file.Length != sizeof(long)) return default;
        using var reader = new BinaryReader(file,System.Text.Encoding.UTF8,leaveOpen:true);
        long ticks = reader.ReadInt64();
        return ticks >= 0 && ticks <= DateTimeOffset.MaxValue.Ticks ? new(ticks,TimeSpan.Zero) : default;
    }

    static void SaveStamp(FileStream? file,DateTimeOffset until)
    {
        if (file == null) return;
        file.Position=0;
        using var writer = new BinaryWriter(file,System.Text.Encoding.UTF8,leaveOpen:true);
        writer.Write(until.UtcTicks);
        file.SetLength(sizeof(long));
        file.Flush();
    }

    async Task<Feed> ReadWspr(string url)
    {
        var now = time.GetUtcNow();
        if (wsprNext > now)
        {
            if (cache.TryGetValue(url,out var hit)) return hit with { NextCheck=wsprNext };
            return new Feed("WSPR",default,[],"Queued")
            { NextCheck=wsprNext, Detail="New filters will apply on the next WSPR poll." };
        }
        var feed = await Fetch("WSPR",url,5,ParseWspr);
        // Changing the grid or band filter creates a different URL on the same database.
        if (feed.NextCheck.HasValue) wsprNext=feed.NextCheck.Value;
        return feed;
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
            var next = end.AddMinutes(Math.Min(60,minutes));
            if (retry > next) next = retry.Value;
            if (state == "Rate limited" || retry > end)
                next = limitedUntil.AddOrUpdate(host,next,(_,old) => old > next ? old : next);
            // Keep the original timestamps. Old reports must age out even during an outage.
            var last = hit ?? new Feed(name,end,[]);
            return cache[url] = last with { Checked=end,Status=state,Detail=reason,NextCheck=next };
        }
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,url);
            if (validators.TryGetValue(url,out var previous))
            {
                if (previous.Tag != null) request.Headers.IfNoneMatch.Add(previous.Tag);
                request.Headers.IfModifiedSince = previous.Modified;
            }
            using var response = await http.SendAsync(request);
            if (response.StatusCode == System.Net.HttpStatusCode.NotModified && hit?.LastSuccess != null)
            {
                var checkedAt = time.GetUtcNow();
                return cache[url] = hit with { Status="OK",Detail="Unchanged.",Checked=checkedAt,
                    LastSuccess=checkedAt,NextCheck=NextPoll(response,checkedAt,minutes) };
            }
            if (!response.IsSuccessStatusCode)
            {
                var retry = response.Headers.RetryAfter;
                var when = retry?.Date ?? time.GetUtcNow()+retry?.Delta;
                // Carrier Wave reports its service-wide wait in seconds in a separate header.
                if (response.Headers.TryGetValues("x-ratelimit-after",out var values) &&
                    int.TryParse(values.FirstOrDefault(),out var seconds) && seconds > 0)
                {
                    var reset = time.GetUtcNow().AddSeconds(seconds);
                    if (when == null || reset > when) when=reset;
                }
                int code = (int)response.StatusCode;
                return Failure(code == 429 ? "Rate limited" : $"HTTP {code}",
                    code == 429 ? "Request limit reached." : "Service returned an error.",when);
            }
            var body = await response.Content.ReadAsStringAsync();
            var result = parse(body);
            var received = time.GetUtcNow();
            validators[url] = (response.Content.Headers.LastModified,response.Headers.ETag);
            return cache[url] = result with { Name=name,Checked=received,LastSuccess=received,
                NextCheck=NextPoll(response,received,minutes) };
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

    static DateTimeOffset NextPoll(HttpResponseMessage response,DateTimeOffset now,int minutes)
    {
        var next = now.AddMinutes(minutes);
        var expires = response.Headers.CacheControl?.MaxAge is {} age ?
            now + age - (response.Headers.Age ?? TimeSpan.Zero) : response.Content.Headers.Expires;
        return expires > next ? expires.Value : next;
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
