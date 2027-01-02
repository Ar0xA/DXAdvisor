using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

// Only used for opted-in connections. HTTPS still authenticates the original hostname.
sealed class DnsFallback(HttpMessageHandler resolver, TimeProvider clock)
{
    public static readonly DnsFallback Shared = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        ConnectCallback = (context,token) => Connect(new IPEndPoint(
            IPAddress.Parse(context.DnsEndPoint.Host == "cloudflare-dns.com" ? "1.1.1.1" : "8.8.8.8"),443),token)
    },TimeProvider.System);

    readonly HttpClient dns = new(resolver)
    {
        Timeout=TimeSpan.FromSeconds(2), MaxResponseContentBufferSize=65536,
        DefaultRequestHeaders = { { "Accept","application/dns-json" } }
    };
    readonly ConcurrentDictionary<string,(IPAddress? Address,DateTimeOffset Until)> cache = new();
    readonly ConcurrentDictionary<string,SemaphoreSlim> locks = new();

    static async ValueTask<Stream> Connect(EndPoint endpoint,CancellationToken token)
    {
        var socket = new Socket(SocketType.Stream,ProtocolType.Tcp) { NoDelay=true };
        try
        {
            await socket.ConnectAsync(endpoint,token);
            return new NetworkStream(socket,ownsSocket:true);
        }
        catch { socket.Dispose(); throw; }
    }

    public static bool LookupFailed(Exception error) => error.GetBaseException() is SocketException
        { SocketErrorCode: SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData or SocketError.NoRecovery };

    public SocketsHttpHandler CreateHandler() => new()
    {
        AutomaticDecompression=DecompressionMethods.All,
        PooledConnectionLifetime=TimeSpan.FromMinutes(5),
        ConnectCallback = async (context,token) =>
        {
            var endpoint = context.DnsEndPoint;
            try { return await Connect(endpoint,token); }
            catch (SocketException ex) when (LookupFailed(ex))
            {
                // Never disclose a configured proxy hostname or bypass a proxy.
                if (context.InitialRequestMessage.RequestUri?.IdnHost != endpoint.Host) throw;
                var address = await Resolve(endpoint.Host,token);
                if (address == null) throw;
                return await Connect(new IPEndPoint(address,endpoint.Port),token);
            }
        }
    };

    public async Task<bool> Probe(string host,bool publicDns,CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            try { return (await Dns.GetHostAddressesAsync(host,timeout.Token)).Length > 0; }
            catch (SocketException ex) when (LookupFailed(ex))
            {
                return publicDns && await Resolve(host,timeout.Token) != null;
            }
        }
        catch (Exception ex) when (!token.IsCancellationRequested && ex is SocketException or OperationCanceledException) { return false; }
    }

    public async Task<IPAddress?> Resolve(string host,CancellationToken token)
    {
        if (host is not ("db1.wspr.live" or "retrieve.pskreporter.info" or "mqtt.pskreporter.info" or
            "services.swpc.noaa.gov" or "solar.w5mmw.net" or "www.hamqsl.com" or "api.pota.app" or "api.g7vrd.co.uk" or
            "hamdxmap.com" or "activities.carrierwave.app" or "api.github.com")) return null;
        var gate = locks.GetOrAdd(host,_ => new SemaphoreSlim(1,1));
        await gate.WaitAsync(token);
        try
        {
            if (cache.TryGetValue(host,out var hit) && hit.Until > clock.GetUtcNow()) return hit.Address;
            foreach (var url in new[]{"https://cloudflare-dns.com/dns-query","https://dns.google/resolve"})
            {
                try
                {
                    var body = await dns.GetStringAsync($"{url}?name={host}&type=A",token);
                    using var doc = JsonDocument.Parse(body);
                    var root = doc.RootElement;
                    if (root.GetProperty("Status").GetInt32()!=0 || !root.TryGetProperty("Answer",out var answers)) continue;
                    foreach (var answer in answers.EnumerateArray())
                    {
                        if (answer.GetProperty("type").GetInt32()!=1 ||
                            !IPAddress.TryParse(answer.GetProperty("data").GetString(),out var ip) ||
                            ip.AddressFamily!=AddressFamily.InterNetwork || ip.Equals(IPAddress.Any) || IPAddress.IsLoopback(ip)) continue;
                        var ttl = Math.Clamp(answer.GetProperty("TTL").GetInt32(),0,300);
                        cache[host]=(ip,clock.GetUtcNow().AddSeconds(ttl));
                        return ip;
                    }
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException or
                    KeyNotFoundException or FormatException or IOException) { }
            }
            cache[host]=(null,clock.GetUtcNow().AddSeconds(30));
            return null;
        }
        finally { gate.Release(); }
    }
}
