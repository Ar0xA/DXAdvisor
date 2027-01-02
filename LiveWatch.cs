using MQTTnet;
using MQTTnet.Client;
using System.Text.Json;

sealed class LiveWatch
{
    readonly SpotHistory history = new();
    readonly CancellationTokenSource lifetime = new();
    string status = "Connecting", reason = "";
    DateTimeOffset attempt = DateTimeOffset.UtcNow;
    DateTimeOffset? received, retry, latest;
    int malformed;
    DateTimeOffset? coverageStart;
    // Published sets are never mutated. Only the listener changes broker subscriptions.
    volatile HashSet<string> desired = [];
    volatile bool usePublicDns;
    public bool Healthy
    {
        get { lock (history) return status == "OK" && (received ?? attempt) >= DateTimeOffset.UtcNow.AddMinutes(-3); }
    }
    public void Stop() => lifetime.Cancel();

    public Feed Snapshot()
    {
        lock (history)
        {
            var now = DateTimeOffset.UtcNow;
            var spots = history.Snapshot(now);
            var detail = $"{reason} {history.Merged:N0} duplicates merged this session.";
            if (history.Incomplete(now)) detail += $" History incomplete: {history.Dropped:N0} reports evicted this session.";
            return new Feed("PSK live",attempt,spots,status)
            {
                LastSuccess = received, Observed = latest, NextCheck = retry, Skipped = malformed, Detail=detail.Trim(), Incomplete=history.Incomplete(now),
                CoverageStart=status=="OK" ? coverageStart : null
            };
        }
    }

    public static Spot Parse(ArraySegment<byte> payload)
    {
        using var doc = JsonDocument.Parse(payload.AsMemory());
        var row = doc.RootElement;
        string Field(string name) => row.TryGetProperty(name,out var value) ? value.ToString().ToUpperInvariant() : "";
        return new(DateTimeOffset.FromUnixTimeSeconds(row.GetProperty("t").GetInt64()),
            row.GetProperty("f").GetDouble()/1e6,Radio.NormalizeMode(Field("md")),Field("sc"),Field("rc"),
            Field("sl"),Field("rl"),int.TryParse(Field("rp"),out var snr) ? snr : null);
    }

    // MQTT topics use four-character squares. Include edge squares, then check
    // individual locators locally. Bound traffic where squares converge near the poles.
    public static IEnumerable<string> ReceiverGrids(Selection station, PopupRules rules)
    {
        var grid = station.Grid[..4];
        yield return grid;
        if (rules.Scope != ReceiverScope.Nearby) yield break;
        int row = (grid[1]-'A')*10 + grid[3]-'0';
        int span = rules.RadiusKm/111+1;
        var candidates = new List<(string Grid, int Km)>();
        for (int y=Math.Max(0,row-span); y<=Math.Min(179,row+span); y++)
        {
            double width = 222*Math.Cos((y-89.5)*Math.PI/180);
            double halfDiagonal = Math.Sqrt(width*width+111*111)/2;
            for (int x=0; x<180; x++)
            {
                var cell = $"{(char)('A'+x/10)}{(char)('A'+y/10)}{x%10}{y%10}";
                if (cell == grid) continue;
                var km = Radio.Distance(station.Grid,cell)!.Value;
                if (km <= rules.RadiusKm+halfDiagonal+2) candidates.Add((cell,km));
            }
        }
        foreach (var item in candidates.OrderBy(c => c.Km).Take(31)) yield return item.Grid;
    }

    public static HashSet<string> Topics(Selection station, string[] targets, PopupRules rules)
    {
        var grid = station.Grid[..4];
        var filters = new List<string> { $"+/+/+/+/{grid}/#" };
        foreach (var square in ReceiverGrids(station,rules)) filters.Add($"+/+/+/+/+/{square}/#");
        if (station.Call.Length > 0)
        {
            filters.Add("+/+/"+station.Call.Replace('/','.')+"/#");
            filters.Add("+/+/+/"+station.Call.Replace('/','.')+"/#");
        }
        foreach (var call in targets)
            filters.Add("+/+/"+call.Replace('/','.')+"/#");
        return filters.Select(filter => "pskr/filter/v2/"+filter).ToHashSet();
    }

    public void Update(Selection station,string[] targets,PopupRules rules,bool publicDns)
    {
        usePublicDns = publicDns;
        var topics = Topics(station,targets,rules);
        if (!desired.SetEquals(topics)) desired = topics;
    }

    static bool IsGridTopic(string topic) => topic.StartsWith("pskr/filter/v2/+/+/+/+/",StringComparison.Ordinal);

    static async Task ApplyChanges(IMqttClient client,HashSet<string> active,HashSet<string> next,CancellationToken token)
    {
        var added = next.Except(active).ToArray();
        if (added.Length > 0)
        {
            var subscribe = new MqttClientSubscribeOptionsBuilder();
            foreach (var topic in added) subscribe.WithTopicFilter(topic);
            var result = await client.SubscribeAsync(subscribe.Build(),token);
            if (result.Items.Any(x => (int)x.ResultCode >= 128)) throw new InvalidOperationException("Subscription failed");
        }
        var removed = active.Except(next).ToArray();
        if (removed.Length > 0)
        {
            var unsubscribe = new MqttClientUnsubscribeOptionsBuilder();
            foreach (var topic in removed) unsubscribe.WithTopicFilter(topic);
            await client.UnsubscribeAsync(unsubscribe.Build(),token);
        }
    }

    public async Task Listen()
    {
        var token = lifetime.Token;
        const string host = "mqtt.pskreporter.info";
        var id = "DXAdvisor-"+Guid.NewGuid().ToString("N")[..12];
        MqttClientOptions Options(string server) => new MqttClientOptionsBuilder()
            .WithClientId(id)
            .WithTcpServer(server,1884)
            .WithTlsOptions(t => t.UseTls().WithTargetHost(host))
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(60))
            .WithTimeout(TimeSpan.FromSeconds(12)).Build();
        var options = Options(host);
        int delay = 5;
        while (!token.IsCancellationRequested)
        {
            try
            {
                lock (history)
                {
                    status = "Connecting";
                    attempt = DateTimeOffset.UtcNow;
                    retry = null;
                }
                using var client = new MqttFactory().CreateMqttClient();
                client.ApplicationMessageReceivedAsync += message =>
                {
                    try
                    {
                        var spot = Parse(message.ApplicationMessage.PayloadSegment);
                        lock (history)
                        {
                            received = DateTimeOffset.UtcNow;
                            if (spot.Time <= received.Value.AddMinutes(1) && (latest == null || spot.Time > latest)) latest=spot.Time;
                            history.Add(spot,received.Value);
                        }
                    }
                    catch (Exception e) when (e is JsonException or KeyNotFoundException or FormatException or InvalidOperationException or ArgumentException or OverflowException)
                    {
                        lock (history) malformed++;
                    }
                    return Task.CompletedTask;
                };
                try { await client.ConnectAsync(options,token); }
                catch (Exception ex) when (usePublicDns && DnsFallback.LookupFailed(ex))
                {
                    var address = await DnsFallback.Shared.Resolve(host,token);
                    if (address == null || !usePublicDns) throw;
                    await client.ConnectAsync(Options(address.ToString()),token);
                }
                var active = desired;
                await ApplyChanges(client,[],active,token);
                lock (history)
                {
                    coverageStart = DateTimeOffset.UtcNow;
                    status = "OK";
                    attempt = DateTimeOffset.UtcNow;
                    reason = "";
                }
                AppLog.Current?.Write("PSK live connected");
                var connected = DateTimeOffset.UtcNow;
                while (client.IsConnected)
                {
                    var next = desired;
                    if (next != active)
                    {
                        await ApplyChanges(client,active,next,token);
                        // Changes to regional subscriptions start a new coverage window.
                        if (!active.Where(IsGridTopic).ToHashSet().SetEquals(next.Where(IsGridTopic)))
                            lock (history) coverageStart = DateTimeOffset.UtcNow;
                        active = next;
                    }
                    await Task.Delay(2000,token);
                }
                if (DateTimeOffset.UtcNow-connected >= TimeSpan.FromMinutes(1)) delay = 5;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                lock (history)
                    reason = e is OperationCanceledException or TimeoutException ? "MQTT connection timed out." :
                        e is InvalidOperationException ? "Subscription refused." : "MQTT connection failed.";
            }
            lock (history)
            {
                AppLog.Current?.Write($"PSK live disconnected, retry in {delay}s");
                status = "Reconnecting";
                if (reason.Length == 0) reason = "Stream disconnected.";
                attempt = DateTimeOffset.UtcNow;
                retry = attempt.AddSeconds(delay);
            }
            try { await Task.Delay(TimeSpan.FromSeconds(delay),token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            delay = Math.Min(120,delay*2);
        }
    }
}
