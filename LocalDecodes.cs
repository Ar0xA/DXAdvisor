using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

// WSJT-X NetworkMessage.hpp, schemas 2 and 3. Receive only, no rig control.
sealed class DecodeReader
{
    readonly Dictionary<string,(ulong Hz,string Mode,DateTimeOffset Seen)> stations=new();

    ref struct Packet(ReadOnlySpan<byte> bytes)
    {
        ReadOnlySpan<byte> data=bytes;
        public int Remaining => data.Length;
        public ReadOnlySpan<byte> Take(int length)
        {
            if ((uint)length>data.Length) throw new FormatException();
            var value=data[..length];
            data=data[length..];
            return value;
        }
        public uint Number() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));
        public string Text()
        {
            var length=Number();
            if (length==uint.MaxValue) return "";
            if (length>512) throw new FormatException();
            return Encoding.UTF8.GetString(Take((int)length));
        }
    }

    public Spot? Read(ReadOnlySpan<byte> bytes,DateTimeOffset now)
    {
        try
        {
            var p=new Packet(bytes);
            if (p.Number()!=0xadbccbda || p.Number() is not (2 or 3)) return null;
            var type=p.Number();
            var id=p.Text();
            if (id.Length==0) return null;
            if (type==6) stations.Remove(id);
            if (type==1)
            {
                var hz=BinaryPrimitives.ReadUInt64BigEndian(p.Take(8));
                var statusMode=Radio.NormalizeMode(p.Text());
                if (stations.Count<32 || stations.ContainsKey(id)) stations[id]=(hz,statusMode,now);
                return null;
            }
            if (type!=2 || p.Take(1)[0]!=1 || !stations.TryGetValue(id,out var status) ||
                now-status.Seen>TimeSpan.FromMinutes(5)) return null;
            var milliseconds=p.Number();
            if (milliseconds>=86400000) return null;
            var snr=unchecked((int)p.Number());
            p.Take(12); // delta time and audio offset. ALL.TXT also reports the dial frequency.
            var mode=p.Text() switch
            {
                "~"=>"FT8", "+"=>"FT4", "#"=>"JT65", "@"=>"JT9", "&"=>"MSK144",
                var name when Radio.Modes.Contains(name)=>name,
                _=>status.Mode
            };
            var message=p.Text();
            if (!Radio.Modes.Contains(mode) || (p.Remaining>0 && p.Take(1)[0]!=0) ||
                (p.Remaining>0 && p.Take(1)[0]!=0)) return null;
            var stamp=new DateTimeOffset(now.UtcDateTime.Date).AddMilliseconds(milliseconds);
            if (stamp>now.AddHours(12)) stamp=stamp.AddDays(-1);
            if (!Feed.Recent(stamp,now)) return null;
            return LogFile.Decode(stamp,status.Hz/1e6,mode,snr,
                message.ToUpperInvariant().Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        }
        catch (FormatException) { return null; }
    }
}

sealed class LocalDecodes : IDisposable
{
    readonly int port;
    readonly CancellationTokenSource stop=new();
    readonly Queue<Spot> history=new();
    readonly DecodeReader reader=new();
    UdpClient? socket;
    volatile bool failed;

    public LocalDecodes(int port)
    {
        this.port=port;
        try
        {
            socket=new UdpClient(new IPEndPoint(IPAddress.Loopback,port));
            _=Listen(socket,stop.Token);
        }
        catch (SocketException) { failed=true; }
    }

    async Task Listen(UdpClient client,CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var packet=await client.ReceiveAsync(token).ConfigureAwait(false);
                if (reader.Read(packet.Buffer,DateTimeOffset.UtcNow) is not {} spot) continue;
                lock (history)
                {
                    if (history.Count>=10000) history.Dequeue();
                    history.Enqueue(spot);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (token.IsCancellationRequested) { }
        catch (SocketException) { failed=true; }
    }

    public Feed Snapshot()
    {
        var now=DateTimeOffset.UtcNow;
        lock (history)
        {
            while (history.TryPeek(out var first) && !first.Recent(now)) history.Dequeue();
            return new("WSJT-X UDP",now,history.Where(p=>p.Recent(now)).ToList(),failed ? "Unavailable" : "OK")
            { Detail=failed ? $"Cannot listen on port {port}. Check for another listener or change the port." :
                $"Listening on 127.0.0.1:{port}. Requires Status and Decode messages." };
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        socket?.Dispose();
        stop.Dispose();
    }
}
