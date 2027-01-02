using System.Net.Http.Headers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

sealed class Feeds(HttpMessageHandler? handler = null, TimeProvider? clock = null, string? pskState = null,
    Func<string,bool,Task<bool>>? dnsProbe = null)
{
    readonly TimeProvider time = clock ?? TimeProvider.System;
    readonly HttpClient systemHttp = CreateHttp(handler ?? new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All });
    readonly HttpClient fallbackHttp = CreateHttp(handler ?? DnsFallback.Shared.CreateHandler());
    bool usePublicDns;
    static HttpClient CreateHttp(HttpMessageHandler transport) => new(transport)
    {
        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 12_000_000,
        DefaultRequestHeaders = { { "User-Agent",$"DXAdvisor/{DXAdvisor.Updates.Installed} (local amateur radio dashboard)" } }
    };
    readonly ConcurrentDictionary<string,Feed> cache = new();
    readonly ConcurrentDictionary<string,DateTimeOffset> lastUsed = new();
    readonly ConcurrentDictionary<string,DateTimeOffset> limitedUntil = new();
    readonly ConcurrentDictionary<string,Recovery> recovery = new();
    readonly ConcurrentDictionary<string,SemaphoreSlim> hostGates = new();
    readonly SemaphoreSlim gate = new(1);
    DateTimeOffset pskNext;
    DateTimeOffset targetNext;
    DateTimeOffset wsprNext;
    DateTimeOffset hamNext;
    const string HamUrl = "https://www.hamqsl.com/solarxml.php";
    readonly ConcurrentDictionary<string,(DateTimeOffset? Modified,EntityTagHeaderValue? Tag)> validators = new();

    public async Task<List<Feed>> Read(Selection s, string? log, Preferences preferences, bool liveHealthy=false, string[]? targets=null,
        CancellationToken token=default, Action<Feed>? publish=null)
    {
        await gate.WaitAsync(token);
        try
        {
            TrimCache();
            var grid = s.Grid[..4];
            var enabled = preferences.Sources;
            usePublicDns = enabled.PublicDns;
            var jobs = new List<Task<Feed[]>>();
            async Task<Feed[]> Publish(Task<Feed[]> job)
            {
                var batch = await job;
                token.ThrowIfCancellationRequested();
                foreach (var feed in batch) publish?.Invoke(feed);
                return batch;
            }
            static async Task<Feed[]> Single(Task<Feed> job) => [await job];
            void Add(Task<Feed> job) => jobs.Add(Publish(Single(job)));
            if (enabled.Psk) jobs.Add(Publish(ReadPsk(s,targets ?? preferences.Targets(s,[]),enabled.Live && liveHealthy,token)));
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
                Add(ReadWspr(token,"https://db1.wspr.live/?query="+Uri.EscapeDataString(query)));
            }
            if (enabled.Noaa)
                Add(ReadKp(token));
            if (enabled.Pota)
            {
                Add(Fetch(token,"POTA","https://api.pota.app/spot/activator",1,body => ParsePota(body,time.GetUtcNow())));
                Add(Fetch(token,"POTA schedule","https://api.pota.app/activation",15,ParseSchedule));
            }
            if (enabled.Cluster)
                Add(Fetch(token,"DX Cluster","https://api.g7vrd.co.uk/spots/recent?seconds=1800",2,ParseCluster));
            if (enabled.HamCluster)
                Add(Fetch(token,"HamQTH Cluster","https://www.hamqth.com/api/v2/spots?limit=200&include=locations",2,
                    body=>ParseCluster(body,true)));
            if (enabled.HamRbn)
                Add(Fetch(token,"HamQTH RBN","https://www.hamqth.com/api/v2/rbn?maxAge=120&include=locations",2,
                    body=>ParseHamRbn(body,time.GetUtcNow())));
            if (enabled.Calendar)
                Add(Fetch(token,"HamDXMap","https://hamdxmap.com/en/expeditions/calendar.ics",1440,Expedition.Parse));
            if (enabled.Rbn)
            {
                const string rbn = "https://activities.carrierwave.app/v1/rbn/spots?limit=500";
                // The per-host gate serializes these requests and checks service-wide pauses.
                Add(Fetch(token,"RBN sample",rbn,1,ParseRbn));
                if (s.Call != "") Add(Fetch(token,"RBN station",rbn+"&call="+Uri.EscapeDataString(s.Call),3,ParseRbn));
            }
            if (enabled.Log)
                Add(Task.Run(() => log == null ? new Feed("WSJT-X",time.GetUtcNow(),[],"No log") : LogFile.Read(log,token),token));
            // Drain every job before the next session can reuse shared deadlines and caches.
            return (await Task.WhenAll(jobs)).SelectMany(batch => batch).ToList();
        }
        finally { gate.Release(); }
    }

    // Expire inactive payloads together with their validators. Never remove a live cooldown.
    internal int CachedCount => cache.Count;
    void TrimCache()
    {
        var now = time.GetUtcNow();
        var excess = cache.Count-256;
        foreach (var (url,feed) in cache.Where(x => x.Value.NextCheck < now).OrderBy(x => lastUsed.GetValueOrDefault(x.Key)))
        {
            var touched = lastUsed.GetValueOrDefault(url);
            if (touched > now.AddHours(-1) && excess<=0) break;
            if (touched > now.AddMinutes(-5) || feed.ServerFailures>0 && feed.NextCheck > now.AddHours(-1)) continue;
            if (feed.Spots.Any(p => p.Recent(now)) || feed.CalendarValid(now) || feed.CurrentKp(now)!=null ||
                feed.Schedule != null && feed.LastSuccess >= now.AddHours(-1)) continue;
            cache.TryRemove(url,out _);
            validators.TryRemove(url,out _);
            lastUsed.TryRemove(url,out _);
            excess--;
        }
        foreach (var url in lastUsed.Keys)
            if (!cache.ContainsKey(url)) lastUsed.TryRemove(url,out _);
    }

    // The limit applies to the whole PSK service. Read() holds the scan gate while
    // this rotation picks one due URL. Pending lookups never sleep on the UI scan.
    async Task<Feed[]> ReadPsk(Selection s,string[] targets,bool liveHealthy,CancellationToken token)
    {
        const int interval = 5;
        var grid = s.Grid[..4];
        var requests = new List<(string Name,string Url)>
        {
            ("PSK grid",PskUrl("callsign="+grid+"&modify=grid"))
        };
        if (s.Call != "")
            requests.Add(("PSK station",PskUrl("callsign="+Uri.EscapeDataString(s.Call))));
        // One shared fallback turn prevents a large watchlist from starving grid and station history.
        var targetUrls = targets.Select(call => PskUrl("senderCallsign="+Uri.EscapeDataString(call))).ToArray();
        var targetUrl = liveHealthy ? null : targetUrls.FirstOrDefault(url => cache.GetValueOrDefault(url)?.RetryKind != null)
            ?? targetUrls.MinBy(url => cache.GetValueOrDefault(url)?.NextCheck ?? default);
        if (targetUrl != null) requests.Add(("PSK targets",targetUrl));

        DateTimeOffset Due(string url) => url == targetUrl ? targetNext : cache.GetValueOrDefault(url)?.NextCheck ?? default;
        // A DNS failure did not use an API turn. Retry that lookup before advancing the rotation.
        var ordered = requests.OrderByDescending(r => cache.GetValueOrDefault(r.Url)?.RetryKind != null)
            .ThenBy(r => Due(r.Url));
        var first = ordered.First();
        var now = time.GetUtcNow();
        var host = new Uri(first.Url).Host;
        if (pskNext <= now && Due(first.Url) <= now && limitedUntil.GetValueOrDefault(host) <= now)
        {
            try
            {
                // Reserve the slot before sending. A second window or a quick restart
                // must not generate a second initial grid lookup.
                using var stamp = pskState == null ? null : OpenStamp(pskState);
                if (stamp != null) pskNext = ReadStamp(stamp,now);
                if (pskNext <= now)
                {
                    pskNext = now.AddMinutes(interval);
                    SaveStamp(stamp,pskNext);
                    var response = await Fetch(token,first.Name,first.Url,interval,ParsePsk);
                    // Only DNS failures prove that no HTTP request was transmitted.
                    var deadline = time.GetUtcNow().AddMinutes(interval);
                    pskNext = response.NextCheck ?? deadline;
                    if (response.RetryKind != "DNS" && pskNext < deadline) pskNext = deadline;
                    if (first.Url == targetUrl) targetNext = pskNext;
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
        foreach (var (name,url) in ordered)
        {
            var entry = cache.GetValueOrDefault(url) ?? new Feed(name,default,[],"Queued")
                { Detail="Waiting for a PSK Reporter time slot." };
            if (limitedUntil.TryGetValue(host,out var resume) && resume > now)
            {
                projected[url] = entry with { Status="Rate limited",NextCheck=resume,RetryKind=null,
                    Detail="All snapshots paused until the service can be retried." };
                continue;
            }
            if (Due(url) > next) next = Due(url);
            if (recovery.TryGetValue(host,out var outage) && url == ordered.First().Url)
                entry = entry with { RetryKind=outage.Kind,Status="Offline" };
            projected[url] = entry with { NextCheck=next };
            next = next.AddMinutes(interval);
        }
        if (targetUrl != null)
        {
            var history = targetUrls.Select(url => cache.GetValueOrDefault(url)).OfType<Feed>().ToArray();
            var last = history.MaxBy(f => f.Checked);
            var slot = projected[targetUrl];
            if (last != null && slot.Status != "Rate limited" && slot.RetryKind == null)
                projected[targetUrl] = last with { NextCheck=slot.NextCheck,
                    Detail=$"Fallback rotation: {targets.Length} exact calls. "+last.Detail };
        }
        var result = requests.Select(r => projected[r.Url]).ToList();
        // A working stream stops polling, not the lifetime of data already received.
        var cachedTargets = targetUrls.Select(url => cache.GetValueOrDefault(url)).OfType<Feed>().ToArray();
        var recent = cachedTargets.SelectMany(f => f.Spots).Where(p => p.Recent(now)).ToList();
        if (targetUrl != null) result[^1] = result[^1] with { Spots=recent };
        else if (recent.Count > 0)
            result.Add(new Feed("PSK targets",cachedTargets.Max(f => f.Checked),recent)
                { Detail="Retained history; target polling paused while live is healthy." });
        return result.ToArray();
    }

    static FileStream OpenStamp(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
    }

    static DateTimeOffset ReadStamp(FileStream file,DateTimeOffset now)
    {
        if (file.Length != sizeof(long)) return default;
        using var reader = new BinaryReader(file,System.Text.Encoding.UTF8,leaveOpen:true);
        long ticks = reader.ReadInt64();
        // Ignore damaged or implausible local deadlines before forecasting later slots.
        return ticks > now.UtcTicks && ticks <= now.AddDays(7).UtcTicks ? new(ticks,TimeSpan.Zero) : default;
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

    async Task<Feed> ReadWspr(CancellationToken token,string url)
    {
        var now = time.GetUtcNow();
        if (wsprNext > now)
        {
            if (cache.TryGetValue(url,out var hit)) return hit with { NextCheck=wsprNext };
            return new Feed("WSPR",default,[],"Queued")
            { NextCheck=wsprNext, Detail="New filters will apply on the next WSPR poll." };
        }
        wsprNext = now.AddMinutes(5);
        var feed = await Fetch(token,"WSPR",url,5,ParseWspr);
        // Changing the grid or band filter creates a different URL on the same database.
        if (feed.RetryKind=="Connection")
        {
            // Keep the cross-filter service slot even if the transport failed after sending.
            var deadline = time.GetUtcNow().AddMinutes(5);
            if (feed.NextCheck < deadline) feed = feed with { NextCheck=deadline };
        }
        if (feed.NextCheck.HasValue) wsprNext=feed.NextCheck.Value;
        return feed;
    }

    static string PskUrl(string filter) =>
        "https://retrieve.pskreporter.info/query?"+filter+"&flowStartSeconds=-1800&rptlimit=5000&noactive=1&nolocator=1";

    record Recovery(string Kind,int Attempts,DateTimeOffset Due);

    static TimeSpan OfflineDelay(int failures) => TimeSpan.FromSeconds(failures switch
    {
        1 => 30, 2 => 60, 3 => 120, _ => 300
    });

    async Task<Feed> Fetch(CancellationToken token,string name,string url,int minutes,Func<string,Feed> parse,bool? publicDns=null)
    {
        // Serialize endpoints on the same host so they share probes and Retry-After deadlines.
        var host = new Uri(url).Host;
        var hostGate = hostGates.GetOrAdd(host,_ => new SemaphoreSlim(1,1));
        await hostGate.WaitAsync(token);
        try
        {
            var started = time.GetTimestamp();
            var result = await FetchOnHost(token,name,url,host,minutes,parse,publicDns ?? usePublicDns);
            AppLog.Current?.Write($"{name}: {result.Status}, {result.Spots.Count} reports, {time.GetElapsedTime(started).TotalMilliseconds:0} ms",
                result.Status=="OK" ? LogLevel.Debug : LogLevel.Normal);
            return result;
        }
        finally { hostGate.Release(); }
    }

    async Task<Feed> FetchOnHost(CancellationToken token,string name,string url,string host,int minutes,Func<string,Feed> parse,bool usePublicDns)
    {
        var now = time.GetUtcNow();
        if (cache.TryGetValue(url,out var hit) && hit.NextCheck > now) return hit;
        if (limitedUntil.TryGetValue(host,out var resume) && resume > now)
            return (hit ?? new Feed(name,default,[])) with { Status="Rate limited", NextCheck=resume,
                RetryKind=null,Detail="Requests paused for this service." };

        // HamQSL requests at most one lookup per hour, including failed attempts.
        // Reserve under the host gate before sending so a restart cannot repeat it.
        if (url==HamUrl)
        {
            try
            {
                using var stamp = pskState==null ? null : OpenStamp(Path.ChangeExtension(pskState,"hamqsl-next"));
                if (stamp!=null && hamNext<=now) hamNext=ReadStamp(stamp,now);
                if (hamNext>now) return (hit ?? new Feed(name,default,[],"Queued")) with { NextCheck=hamNext };
                token.ThrowIfCancellationRequested();
                hamNext=now.AddHours(1);
                SaveStamp(stamp,hamNext);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                AppLog.Current?.Error("HamQSL timer unavailable",e);
                return (hit ?? new Feed(name,default,[],"Paused")) with { NextCheck=now.AddHours(1) };
            }
        }
        AppLog.Current?.Write($"Requesting {name}",LogLevel.Trace);
        lastUsed[url] = now;
        Feed Offline(Recovery outage)
        {
            var detail = outage.Kind == "DNS" ? $"DNS lookup failed for {host}. "+
                (usePublicDns ? "Fallback: Cloudflare / Google." : "System DNS only.") : $"Could not connect to {host}.";
            return cache[url] = (hit ?? new Feed(name,default,[])) with { Checked=time.GetUtcNow(),Status="Offline",
                Detail=detail,NextCheck=outage.Due,RetryKind=outage.Kind,ServerFailures=0 };
        }
        Feed FailedConnection(string kind)
        {
            var count = recovery.TryGetValue(host,out var old) && old.Kind == kind ? old.Attempts+1 : 1;
            var outage = new Recovery(kind,count,time.GetUtcNow()+OfflineDelay(count));
            recovery[host] = outage;
            return Offline(outage);
        }
        if (recovery.TryGetValue(host,out var pending))
        {
            if (pending.Due > now) return Offline(pending);
            if (pending.Kind == "DNS" && !await (dnsProbe != null ? dnsProbe(host,usePublicDns).WaitAsync(token) : DnsFallback.Shared.Probe(host,usePublicDns,token)))
                return FailedConnection("DNS");
        }

        Feed Failure(string state,string reason,DateTimeOffset? retry = null,bool serverError = false)
        {
            recovery.TryRemove(host,out _);
            var end = time.GetUtcNow();
            var failures = serverError ? Math.Min(7,(hit?.ServerFailures ?? 0)+1) : 0;
            var delay = serverError ? Math.Min(60,minutes*(1 << (failures-1))) : Math.Min(60,minutes);
            var next = end.AddMinutes(delay);
            if (retry > next) next = retry.Value;
            if (state == "Rate limited" || retry > end)
                next = limitedUntil.AddOrUpdate(host,next,(_,old) => old > next ? old : next);
            // Keep the original timestamps. Old reports must age out even during an outage.
            var last = hit ?? new Feed(name,end,[]);
            return cache[url] = last with { Checked=end,Status=state,Detail=reason,NextCheck=next,
                RetryKind=null,ServerFailures=failures };
        }
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,url);
            if (validators.TryGetValue(url,out var previous))
            {
                if (previous.Tag != null) request.Headers.IfNoneMatch.Add(previous.Tag);
                request.Headers.IfModifiedSince = previous.Modified;
            }
            token.ThrowIfCancellationRequested();
            using var response = await (usePublicDns ? fallbackHttp : systemHttp).SendAsync(request,token);
            recovery.TryRemove(host,out _);
            if (response.StatusCode == System.Net.HttpStatusCode.NotModified && hit?.LastSuccess != null)
            {
                var checkedAt = time.GetUtcNow();
                return cache[url] = hit with { Status="OK",Detail="Unchanged.",Checked=checkedAt,RetryKind=null,ServerFailures=0,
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
                    code == 429 ? "Request limit reached." : "Service returned an error.",when,code is >= 500 and < 600);
            }
            var body = await response.Content.ReadAsStringAsync(token);
            var result = parse(body);
            var received = time.GetUtcNow();
            validators[url] = (response.Content.Headers.LastModified,response.Headers.ETag);
            return cache[url] = result with { Name=name,Checked=received,LastSuccess=received,
                NextCheck=NextPoll(response,received,minutes) };
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Failure("Timeout","No response within 10 seconds."); }
        catch (HttpRequestException e)
        {
            if (e.HttpRequestError == HttpRequestError.NameResolutionError || DnsFallback.LookupFailed(e))
                return FailedConnection("DNS");
            if (e.HttpRequestError == HttpRequestError.ConnectionError)
                return FailedConnection("Connection");
            return Failure("Offline",e.HttpRequestError switch
            {
                HttpRequestError.SecureConnectionError => "TLS connection failed.",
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
        // Ignore implausible cache lifetimes before projecting later PSK slots.
        // Explicit service rate limits are handled separately.
        var expires = response.Headers.CacheControl?.MaxAge is {} age ?
            now + age - (response.Headers.Age ?? TimeSpan.Zero) : response.Content.Headers.Expires;
        return expires > next && expires <= now.AddDays(7) ? expires.Value : next;
    }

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
            items.Add(new(DateTimeOffset.FromUnixTimeSeconds(ts),hz/1e6,Radio.NormalizeMode(Field("mode")),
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
        int rejected = 0;
        foreach (var row in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            string Field(string key) => Text(row,key).ToUpperInvariant();
            if (!long.TryParse(Field("ts"),out var ts) || ts is < 0 or > 253402300799 ||
                !Frequency(row,out var hz) || Field("tx_sign")=="" || Field("rx_sign")=="")
            {
                rejected++;
                continue;
            }
            items.Add(new(DateTimeOffset.FromUnixTimeSeconds(ts),hz/1e6,"WSPR",Field("tx_sign"),Field("rx_sign"),
                Field("tx_loc"),Field("rx_loc"),int.TryParse(Field("snr"),out var snr) ? snr : null,"WSPR"));
        }
        if (rejected > 0 && items.Count == 0) throw new FormatException();
        return new("",default,items) { Skipped=rejected };
    }

    static bool Frequency(JsonElement row,out double value) =>
        double.TryParse(Text(row,"frequency"),NumberStyles.Float,CultureInfo.InvariantCulture,out value) &&
        double.IsFinite(value) && value > 0;

    static string Text(JsonElement row,string key) => row.ValueKind == JsonValueKind.Object && row.TryGetProperty(key,out var value)
        ? value.ToString().Trim() : "";

    static string? ParkLabel(JsonElement row)
    {
        var reference = Text(row,"reference").ToUpperInvariant();
        if (!Regex.IsMatch(reference,@"\A[A-Z0-9]+-[0-9]+\z")) return null;
        var name = Text(row,"name");
        if (name == "") name = Text(row,"parkName");
        return name == "" ? reference : reference+" · "+name;
    }

    public static Feed ParseSchedule(string body)
    {
        using var doc = JsonDocument.Parse(body);
        List<Activation> items = [];
        int rejected = 0;
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            bool ReadTime(string prefix,out DateTimeOffset value) => DateTimeOffset.TryParseExact(
                Text(row,prefix+"Date")+" "+Text(row,prefix+"Time"),"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,out value);
            var call = Text(row,"activator").ToUpperInvariant();
            if (call == "" || ParkLabel(row) is not {} park || !ReadTime("start",out var start) ||
                !ReadTime("end",out var end) || end.Date < start.Date)
            {
                rejected++;
                continue;
            }
            if (end <= start) end = end.AddDays(1);
            items.Add(new(call,park,start,end));
        }
        if (rejected > 0 && items.Count == 0) throw new FormatException();
        return new("POTA schedule",default,[],Schedule:items) { Skipped=rejected };
    }

    public static Feed ParsePota(string body, DateTimeOffset received)
    {
        using var doc = JsonDocument.Parse(body);
        List<Spot> items = [];
        int rejected = 0;
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            string Field(string key) => Text(row,key).ToUpperInvariant();
            var call = Field("activator");
            if (call == Field("spotter") && Regex.IsMatch(Field("comments"),@"\bQRT\b")) continue;
            DateTimeOffset? expires = null;
            if (int.TryParse(Field("expire"),out var seconds))
            {
                if (seconds <= 0) continue;
                expires = received.AddSeconds(seconds);
            }
            var mode = Radio.NormalizeMode(Field("mode"));
            if (Field("invalid") is "TRUE" or "1" || !Regex.IsMatch(call,@"\A[A-Z0-9/]{3,18}\z") ||
                ParkLabel(row) is not {} park || mode == "" ||
                !double.TryParse(Field("frequency"),NumberStyles.Float,CultureInfo.InvariantCulture,out var khz) ||
                !double.IsFinite(khz) || khz <= 0 || !DateTimeOffset.TryParse(Field("spotTime"),CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,out var time))
            {
                rejected++;
                continue;
            }
            // The spotter may be the activator. Neither the spotter nor the park grid proves reception.
            var parkGrid = Radio.Position(Field("grid6")) != null ? Field("grid6") : Field("grid4");
            items.Add(new(time,khz/1000,mode,call,"",Source:"POTA",Park:park,Expires:expires,ParkGrid:parkGrid));
        }
        if (rejected > 0 && items.Count == 0) throw new FormatException();
        return new("POTA",default,items) { Skipped=rejected };
    }

    // HamQTH also returns country centroids. They are unsuitable for distance and area checks.
    static Dictionary<string,string> HamLocations(JsonElement root)
    {
        var grids=new Dictionary<string,string>();
        if (root.TryGetProperty("locations",out var locations) && locations.ValueKind==JsonValueKind.Array)
            foreach (var row in locations.EnumerateArray())
            {
                var grid=Text(row,"grid").ToUpperInvariant();
                if (Text(row,"source") is "callbook" or "skimmer" && Radio.Position(grid)!=null)
                    grids[Text(row,"call").ToUpperInvariant()]=grid;
            }
        return grids;
    }

    public static Feed ParseHamRbn(string body,DateTimeOffset now)
    {
        using var doc=JsonDocument.Parse(body);
        var grids=HamLocations(doc.RootElement);
        var spots=new List<Spot>();
        int skipped=0;
        foreach (var row in doc.RootElement.GetProperty("spots").EnumerateArray())
        {
            var tx=Text(row,"dxcall").ToUpperInvariant();
            var mode=Radio.NormalizeMode(Text(row,"mode"));
            if (tx=="" || mode=="" || !int.TryParse(Text(row,"age"),out int age) || age is <0 or >120 ||
                !double.TryParse(Text(row,"freq"),NumberStyles.Float,CultureInfo.InvariantCulture,out var khz) ||
                !double.IsFinite(khz) || khz<=0 || !row.TryGetProperty("skimmers",out var nodes) ||
                nodes.ValueKind!=JsonValueKind.Array) { skipped++; continue; }
            foreach (var node in nodes.EnumerateArray())
            {
                var rx=Text(node,"call").ToUpperInvariant();
                if (rx=="" || rx==tx) continue;
                spots.Add(new(now.AddSeconds(-age),khz/1000,mode,tx,rx,grids.GetValueOrDefault(tx,""),
                    grids.GetValueOrDefault(rx,""),int.TryParse(Text(node,"snr"),out var snr) ? snr : null,"HamQTH RBN"));
            }
        }
        if (skipped>0 && spots.Count==0) throw new FormatException();
        return new("HamQTH RBN",default,spots) { Skipped=skipped, Detail="Grouped signals. Time is the newest report per signal." };
    }

    public static Feed ParseCluster(string body) => ParseCluster(body,false);
    public static Feed ParseCluster(string body,bool ham)
    {
        using var doc = JsonDocument.Parse(body);
        var grids=ham ? HamLocations(doc.RootElement) : null;
        var source=ham ? "HamQTH Cluster" : "DX Cluster";
        List<Spot> items = [];
        int rejected = 0;
        foreach (var row in doc.RootElement.GetProperty("spots").EnumerateArray())
        {
            string Field(string key) => Text(row,key).ToUpperInvariant();
            var tx = Field(ham ? "dxcall" : "remote");
            var rx = Field(ham ? "spotter" : "source");
            if (tx == "" || rx == "" || !double.TryParse(Field(ham ? "freq" : "hz"),NumberStyles.Float,
                    CultureInfo.InvariantCulture,out var frequency) || !double.IsFinite(frequency) || frequency <= 0 ||
                !DateTimeOffset.TryParse(Field(ham ? "time" : "ts"),CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,out var time))
            {
                rejected++;
                continue;
            }
            var note = Field(ham ? "comment" : "note");
            if (tx == rx || Regex.IsMatch(note,@"\bQRT\b")) continue;
            var mode = Radio.NormalizeMode(Field("mode"));
            if (mode is "" or "DIGI") mode = Radio.NormalizeMode(Regex.Match(note,@"\b(FT8|FT4|CW|SSB|USB|LSB|PHONE|FM|RTTY|MSK144|Q65|JT65|JT9|JS8(?:CALL)?|B?PSK31|WSPR)\b").Value);
            var pota = Regex.IsMatch(note,@"\bPOTA\b");
            var park = Regex.Match(note,@"\b[A-Z]{2}-[0-9]{4,6}\b").Value;
            if (!pota && Regex.IsMatch(note,@"\b(WWFF|SOTA|IOTA)\b")) park = "";
            var grid = grids?.GetValueOrDefault(rx,"") ?? Field("sourcegrid");
            var remote=grids?.GetValueOrDefault(tx,"") ?? Field("remotegrid");
            items.Add(new(time,frequency/(ham ? 1000 : 1e6),mode,tx,rx,remote,Radio.Position(grid) == null ? "" : grid,
                Source:source,Park:park == "" ? null : park,CqPota:pota));
        }
        if (rejected > 0 && items.Count == 0) throw new FormatException();
        return new(source,default,items) { Skipped=rejected };
    }

    public static Feed ParseRbn(string body)
    {
        using var doc = JsonDocument.Parse(body);
        List<Spot> items = [];
        int rejected = 0;
        foreach (var row in doc.RootElement.GetProperty("spots").EnumerateArray())
        {
            string Field(string key) => Text(row,key).ToUpperInvariant();
            if (!DateTimeOffset.TryParse(Text(row,"timestamp"),CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var stamp) ||
                !Frequency(row,out var khz) || Field("callsign")=="" || Field("spotter")=="" || Field("mode")=="")
            {
                rejected++;
                continue;
            }
            items.Add(new(stamp,khz/1000,Radio.NormalizeMode(Field("mode")),Field("callsign"),Field("spotter").Replace("-#",""),
                Snr:int.TryParse(Field("snr"),out var snr) ? snr : null,Source:"RBN"));
        }
        if (rejected > 0 && items.Count == 0) throw new FormatException();
        return new("",default,items) { Skipped=rejected };
    }

    async Task<Feed> ReadKp(CancellationToken token)
    {
        var primary = await Fetch(token,"NOAA","https://services.swpc.noaa.gov/products/noaa-planetary-k-index.json",10,
            body => ParseKp(body,time.GetUtcNow()));
        if (primary.Status == "OK" && primary.CurrentKp(time.GetUtcNow()) != null) return primary;

        // A second request to the same host won't help with DNS, timeouts or throttling.
        var attempts = new List<Feed> { primary };
        if (primary.Status is not ("Offline" or "Timeout" or "Rate limited"))
        {
            var estimate = await Fetch(token,"NOAA 1-minute estimate","https://services.swpc.noaa.gov/json/planetary_k_index_1m.json",10,
                body => ParseKp(body,time.GetUtcNow(),"estimated_kp"));
            attempts.Add(estimate);
        }
        if (!attempts.Any(f => f.Status == "OK" && f.CurrentKp(time.GetUtcNow()) != null))
            attempts.Add(await ReadSolar(token,usePublicDns));

        var now = time.GetUtcNow();
        var selected = attempts.Where(f => f.CurrentKp(now) != null)
            .OrderByDescending(f => f.Observed).ThenByDescending(f => f.Status == "OK").FirstOrDefault() ?? primary;
        var issues = attempts.Where(f => f != selected).Select(f => $"{f.Name}: {f.HealthAt(now).State}");
        var note = selected.Name == "W5MMW" ? "NOAA via W5MMW (snapshot time). " : "";
        var retry = attempts.Where(f => f.RetryKind != null).MinBy(f => f.NextCheck);
        return selected with { Detail=note+string.Join("; ",issues)+". "+selected.Detail,
            RetryKind=retry == null ? null : $"{retry.Name} {retry.RetryKind}",
            NextCheck=retry?.NextCheck ?? selected.NextCheck };
    }

    // SWPC's zone-less time_tag is UTC, not the operator's local time.
    static bool KpReading(string timestamp,string text,out DateTimeOffset observed,out double kp)
    {
        kp = 0;
        return DateTimeOffset.TryParse(timestamp,CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,out observed) &&
            double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out kp) && kp is >= 0 and <= 9;
    }

    public static Feed ParseKp(string body,DateTimeOffset now,string field="Kp")
    {
        using var doc = JsonDocument.Parse(body);
        Feed? latest = null;
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (!KpReading(Text(row,"time_tag"),Text(row,field),out var observed,out var kp) ||
                observed > now.AddMinutes(1) || observed <= latest?.Observed) continue;
            latest = new Feed("",default,[],Kp:kp) { Observed=observed };
        }
        return latest ?? throw new FormatException();
    }

    Task<Feed> ReadSolar(CancellationToken token,bool publicDns) =>
        Fetch(token,"W5MMW","https://solar.w5mmw.net/solar.json",10,ParseSolar,publicDns);

    // Keep HF providers separate from the Kp chain. Never mix two models in one table.
    public async Task<Feed> ReadOutlook(CancellationToken token,bool publicDns)
    {
        var primary = await ReadSolar(token,publicDns);
        if (primary.Status=="OK" && primary.HasOutlook(time.GetUtcNow()) && primary.FullOutlook)
            return primary;

        var backup = await Fetch(token,"HamQSL",HamUrl,60,ParseHam,publicDns);
        var now = time.GetUtcNow();
        var best = new[]{primary,backup}.Where(f=>f.HasOutlook(now))
            .OrderByDescending(f=>f.FullOutlook).ThenByDescending(f=>f.Status=="OK")
            .ThenByDescending(f=>f.Observed).FirstOrDefault() ?? primary;
        // A slow backup cooldown must not postpone the primary recovery check.
        return best with { NextCheck=primary.NextCheck < backup.NextCheck ? primary.NextCheck : backup.NextCheck };
    }

    static readonly string[] HfBands = ["80m-40m","30m-20m","17m-15m","12m-10m"];
    static string Condition(string? value) => value is "Good" or "Fair" or "Poor" ? value : "—";

    internal static Feed ParseHam(string body)
    {
        var data = XDocument.Parse(body).Root?.Element("solardata") ?? throw new FormatException();
        if (!DateTimeOffset.TryParseExact(data.Element("updated")?.Value.Trim(),"d MMM yyyy HHmm 'GMT'",
            CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var stamp))
            throw new FormatException();
        var rows = data.Element("calculatedconditions")?.Elements("band")
            .ToLookup(x=>((string?)x.Attribute("name"),(string?)x.Attribute("time"))) ?? throw new FormatException();
        string Rating(string name,string period) => Condition(rows[(name,period)].FirstOrDefault()?.Value.Trim());
        var ratings = HfBands.Select(name=>new HfRating(name.Replace('-','–'),Rating(name,"day"),Rating(name,"night")))
            .Where(r=>r.Day!="—" || r.Night!="—").ToArray();
        if (ratings.Length==0) throw new FormatException();
        return new Feed("",default,[]) { Observed=stamp,Hf=ratings };
    }

    internal static Feed ParseSolar(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (!DateTimeOffset.TryParse(Text(root,"observed_utc"),CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var observed)) throw new FormatException();
        double? kp = null;
        if (root.TryGetProperty("current",out var current) && current.ValueKind==JsonValueKind.Object &&
            current.TryGetProperty("kindex",out var index) &&
            double.TryParse(Text(index,"value"),NumberStyles.Float,CultureInfo.InvariantCulture,out var number) &&
            number is >=0 and <=9) kp=number;
        // Either portion of the snapshot can be usable on its own.
        var ratings = new List<HfRating>();
        if (root.TryGetProperty("bands",out var bands) && bands.ValueKind==JsonValueKind.Array)
        {
            static string Rating(JsonElement row,string period) =>
                row.TryGetProperty(period,out var value) ? Condition(Text(value,"conditions")) : "—";
            foreach (var name in HfBands)
            {
                var row = bands.EnumerateArray().FirstOrDefault(b => Text(b,"name")==name);
                if (row.ValueKind != JsonValueKind.Object) continue;
                var day = Rating(row,"day");
                var night = Rating(row,"night");
                if (day!="—" || night!="—") ratings.Add(new(name.Replace('-','–'),day,night));
            }
        }
        if (kp==null && ratings.Count==0) throw new FormatException();
        return new Feed("",default,[],Kp:kp) { Observed=observed,Hf=ratings.ToArray() };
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

    public static Feed Read(string path,CancellationToken token=default)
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
                token.ThrowIfCancellationRequested();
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
                Detail=e is FileNotFoundException or DirectoryNotFoundException ? "File missing. Check Station & Bands." :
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
        return Decode(time,mhz,Radio.NormalizeMode(cols[3]),snr,cols.AsSpan(7));
    }

    internal static Spot? Decode(DateTimeOffset time,double mhz,string mode,int snr,ReadOnlySpan<string> cols)
    {
        if (cols.Length<2) return null;
        // CQ [direction] sender [grid] or recipient sender report.
        int index = cols[0] == "CQ" && cols.Length > 2 && Regex.IsMatch(cols[1],@"^([A-Z]{1,4}|\d{3})$") ? 2 : 1;
        var call = cols[index].Trim('<','>');
        if (!Regex.IsMatch(call,@"^[A-Z0-9/]{3,18}$") || !call.Any(char.IsDigit) || !call.Any(char.IsLetter) ||
            call is "RR73" or "73" || Radio.Position(call) != null) return null;
        var grid = cols.Length > index+1 && cols[index+1] != "RR73" && Radio.Position(cols[index+1]) != null ? cols[index+1] : "";
        return new(time,mhz,mode,call,"Local",grid,Snr:snr,Source:"WSJT-X",CqPota:index == 2 && cols[1] == "POTA");
    }
}
