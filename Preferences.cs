using System.Globalization;
using System.Text.RegularExpressions;

record Sources(bool Live = true, bool Psk = true, bool Wspr = true, bool Noaa = true,
    bool Rbn = true, bool Log = true, bool Calendar = true, bool Pota = true, bool Cluster = true, bool PublicDns = false,
    bool HamCluster = false, bool HamRbn = false, bool Udp = false, int UdpPort = 2237);

enum ReceiverScope { Anywhere, MyGrid, Nearby }
enum PopupPosition { TopLeft, TopRight, BottomLeft, BottomRight, Center }

record AlertRules(bool Watch = true, bool Rare = true, bool Expeditions = true, bool Events = true,
    bool Dx = true, bool TwoMeters = true, bool SeventyCm = true, bool Pota = true,
    bool PossibleEvents = false, bool Wspr = true)
{
    // A report can qualify for several reasons. Only display the enabled ones.
    public PathReport? Filter(PathReport p)
    {
        if (!Wspr && p.Spot.Mode == "WSPR") return null;
        bool vhf = p.Band == "2m" ? TwoMeters : SeventyCm;
        // An event pattern is a fallback when a more specific target rule is disabled.
        bool possible = PossibleEvents && p.PossibleEvent && !(Watch && p.Watch || Rare && p.Rare ||
            Expeditions && p.Expedition || Pota && p.Park != null || Events && p.SpecialEvent);
        if ((!p.Watch || Watch) && (!p.Rare || Rare) && (!p.Expedition || Expeditions) &&
            (!p.SpecialEvent || Events) && p.PossibleEvent == possible && (p.Park == null || Pota) &&
            (!p.Dx || Dx) && (!p.VhfDistance || vhf)) return p;

        var match = p with
        {
            Watch=Watch && p.Watch, RareLabel=Rare ? p.RareLabel : null,
            Destination=Expeditions ? p.Destination : null, Park=Pota ? p.Park : null,
            SpecialEvent=Events && p.SpecialEvent, PossibleEvent=possible,
            Dx=Dx && p.Dx, VhfDistance=vhf && p.VhfDistance
        };
        return match.Target || match.Dx || match.VhfDistance ? match : null;
    }
}

record PopupRules(bool Watch = true, bool Rare = true, bool Expeditions = true, bool Events = true,
    bool Dx = true, bool TwoMeters = true, bool SeventyCm = true, int RepeatMinutes = 30,
    int MaxAgeMinutes = 10, int DurationSeconds = 10, TimeSpan? QuietFrom = null, TimeSpan? QuietUntil = null,
    ReceiverScope Scope = ReceiverScope.Anywhere, int RadiusKm = 180, bool Pota = true, bool PossibleEvents = false,
    bool Wspr = true) : AlertRules(Watch,Rare,Expeditions,Events,Dx,TwoMeters,SeventyCm,Pota,PossibleEvents,Wspr)
{
    public bool PauseInFullscreen { get; init; }
    public bool UseSystemNotifications { get; init; }
    public PopupPosition Position { get; init; } = PopupPosition.BottomRight;

    public bool Valid() => Enum.IsDefined(Position) && Enum.IsDefined(Scope) && RadiusKm is >= 1 and <= 500 &&
        RepeatMinutes is >= 1 and <= 1440 && MaxAgeMinutes is >= 1 and <= 30 &&
        DurationSeconds is >= 3 and <= 60 && ((QuietFrom == null && QuietUntil == null) ||
        (QuietFrom >= TimeSpan.Zero && QuietUntil >= TimeSpan.Zero && QuietFrom < TimeSpan.FromDays(1) &&
         QuietUntil < TimeSpan.FromDays(1) && QuietFrom != QuietUntil));

    public bool Quiet(TimeSpan time) => QuietFrom < QuietUntil ? time >= QuietFrom && time < QuietUntil :
        time >= QuietFrom || time < QuietUntil;

    public bool AllowsReceiver(PathReport p, string grid) => p.Direction == "I heard" || Scope switch
    {
        ReceiverScope.MyGrid => p.Spot.RxGrid.StartsWith(grid[..4],StringComparison.Ordinal) &&
            Radio.Position(p.Spot.RxGrid) != null,
        ReceiverScope.Nearby => Radio.Distance(grid,p.Spot.RxGrid) <= RadiusKm,
        _ => true
    };

    public string? Reason(PathReport p)
    {
        if (!Wspr && p.Spot.Mode == "WSPR") return null;
        if (Rare && p.Rare) return p.RareLabel == "" ? "Rare station" : "Rare · "+p.RareLabel;
        if (Watch && p.Watch) return "Watchlist";
        if (Expeditions && p.Expedition) return "DXpedition · "+p.Destination;
        if (Pota && p.Park != null) return "POTA · "+p.Park;
        if (Events && p.SpecialEvent) return "US 1×1 special event";
        if (PossibleEvents && p.PossibleEvent) return "Possible special event";
        if (p.VhfDistance && (p.Band == "2m" ? TwoMeters : SeventyCm)) return p.DistanceReason;
        if (Dx && p.Dx) return p.DistanceReason;
        return null;
    }
}

record RareStation(string Call, string Label)
{
    public bool Valid() => Call is { Length: >= 2 and <= 19 } && Label is { Length: <= 48 } &&
        Regex.IsMatch(Call, @"\A[A-Z0-9/]{2,18}\*?\z") && Call.Any(char.IsLetter) &&
        (Call.EndsWith('*') || Call.Any(char.IsDigit)) && !Label.Any(char.IsControl);
}

enum DistanceUnit { Kilometers, Miles }

static class DistanceUnits
{
    const double KmPerMile = 1.609344;
    public static string Symbol(this DistanceUnit unit) => unit == DistanceUnit.Miles ? "mi" : "km";
    public static int FromKm(this DistanceUnit unit, int km) =>
        unit == DistanceUnit.Miles ? (int)Math.Round(km / KmPerMile) : km;
    public static string Format(this DistanceUnit unit, int? km) =>
        $"{(km.HasValue ? unit.FromKm(km.Value).ToString("N0") : "?")} {unit.Symbol()}";

    public static bool TryRead(this DistanceUnit unit, string? text, int originalKm, out int km)
    {
        km = originalKm;
        if (!int.TryParse(text,out var value) || value < 0 || value > unit.FromKm(20000)) return false;
        // Keep the exact threshold when its rounded mile value hasn't changed.
        if (value != unit.FromKm(originalKm))
            km = unit == DistanceUnit.Miles ? (int)Math.Round(value * KmPerMile) : value;
        return true;
    }
}

record Preferences
{
    public ForecastOptions Forecast { get; init; } = new();
    public Scoring Scoring { get; init; } = new();
    public LogLevel Logging { get; init; }
    public int LogMinutes { get; init; } = 60;
    public Sources Sources { get; init; } = new();
    public PopupRules Popups { get; init; } = new();
    public RareStation[] Rare { get; init; } = [];
    public bool KeepRareOnTop { get; init; }
    public AlertRules SpotAlerts { get; init; } = new();
    public Continent HiddenContinents { get; init; }
    public bool AlwaysShowPotaSpots { get; init; }
    public bool AlwaysShowExpeditionSpots { get; init; }
    public DistanceUnit Unit { get; init; } = DistanceUnit.Kilometers;
    public Dictionary<string,int> Distances { get; init; } = new();
    public int Minimum(string band, int fallback) =>
        Distances.GetValueOrDefault(band,band is "2m" or "70cm" ? 300 : fallback);
    public bool Valid() => (HiddenContinents & ~Continent.All) == 0 && Enum.IsDefined(Unit) && Sources != null && SpotAlerts != null && Popups?.Valid() == true && Rare is { Length: <= 100 } &&
        Distances != null && Distances.All(x => Radio.Bands.ContainsKey(x.Key) && x.Value is >= 0 and <= 20000) &&
        Rare.All(r => r?.Valid() == true) && Rare.DistinctBy(r => r.Call).Count() == Rare.Length;

    public string[] Targets(Selection station, IEnumerable<Expedition> active)
    {
        var calls = station.Watch.Concat(Rare.Select(r => r.Call));
        if (Sources.Calendar && (Popups.Scope == ReceiverScope.Anywhere || AlwaysShowExpeditionSpots))
            calls = calls.Concat(active.Select(x => x.Call));
        return calls.Where(c => c != station.Call && !c.Contains('*')).Distinct().ToArray();
    }
}

record Activation(string Call,string Park,DateTimeOffset Start,DateTimeOffset End);

record Expedition(string Call, string Location, DateOnly Start, DateOnly End)
{
    public bool Active(DateOnly utc) => Start <= utc && utc < End;

    public static Feed Parse(string text)
    {
        if (!text.Contains("BEGIN:VCALENDAR") || !text.Contains("END:VCALENDAR")) throw new FormatException();
        List<Expedition> events = [];
        var lines = text.Replace("\r","").Replace("\n ","").Replace("\n\t","").Split('\n');
        string summary = "", start = "", end = "";
        static bool Date(string value, out DateOnly result) =>
            DateOnly.TryParseExact(value[..Math.Min(value.Length,8)],"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out result);
        foreach (var line in lines)
        {
            if (line == "BEGIN:VEVENT") { summary = start = end = ""; continue; }
            if (line == "END:VEVENT")
            {
                if (!Date(start,out var from) || !Date(end,out var until) || until <= from) continue;
                var parts = summary.Split([" – "," — "," - "],2,StringSplitOptions.TrimEntries);
                if (parts.Length != 2) continue;
                foreach (var call in parts[0].ToUpperInvariant().Split(new char[] {',',' ',';'},StringSplitOptions.RemoveEmptyEntries))
                {
                    if (Regex.IsMatch(call,@"\A[A-Z0-9/]{3,18}\z") && call.Any(char.IsLetter) && call.Any(char.IsDigit))
                        events.Add(new(call,parts[1].Replace(@"\,",","),from,until));
                }
                continue;
            }
            int colon = line.IndexOf(':');
            if (colon < 1) continue;
            string value = line[(colon+1)..].Trim();
            switch (line[..colon].Split(';')[0])
            {
                case "SUMMARY": summary = value; break;
                case "DTSTART": start = value; break;
                case "DTEND": end = value; break;
            }
        }
        if (events.Count == 0 && text.Contains("BEGIN:VEVENT")) throw new FormatException();
        return new("HamDXMap",default,[],Calendar:events);
    }

    public static Expedition[] ActiveCalls(IEnumerable<Feed> feeds, DateTimeOffset now) =>
        feeds.Where(f => f.CalendarValid(now)).SelectMany(f => f.Calendar ?? []).Where(e => e.Active(DateOnly.FromDateTime(now.UtcDateTime)))
            .DistinctBy(e => e.Call).OrderBy(e => e.Call).ToArray();
}

// Build the exact-call lookup once per scan, including only currently scheduled expeditions.
sealed class Interests
{
    public Preferences Options { get; }
    readonly Dictionary<string,string> rare;
    readonly RareStation[] prefixes;
    readonly Dictionary<string,string> expeditions;
    readonly ILookup<string,Activation> schedule;
    readonly Dictionary<(string Call,string Band,string Mode),string> parks = new();
    public Interests(Preferences options, IEnumerable<Feed> feeds, DateTimeOffset now)
    {
        Options = options;
        schedule = feeds.Where(f => f.Schedule != null && (f.LastSuccess ?? f.Checked) >= now.AddHours(-1))
            .SelectMany(f => f.Schedule!).Where(a => a.Start <= now && now < a.End).ToLookup(a => a.Call);
        foreach (var spot in feeds.Where(f => f.Name is "POTA" or "DX Cluster" or "HamQTH Cluster").SelectMany(f => f.Spots)
            .Where(p => p.Park != null && p.Recent(now)).OrderBy(p => p.Source == "POTA").ThenBy(p => p.Time))
        {
            foreach (var (band,range) in Radio.Bands)
                if (spot.MHz >= range.Low && spot.MHz <= range.High)
                    parks[(spot.Tx,band,spot.Mode)] = spot.Park!;
        }
        rare = options.Rare.Where(r => !r.Call.EndsWith('*')).ToDictionary(r => r.Call,r => r.Label);
        prefixes = options.Rare.Where(r => r.Call.EndsWith('*')).OrderByDescending(r => r.Call.Length).ToArray();
        expeditions = Expedition.ActiveCalls(feeds,now).ToDictionary(e => e.Call,e => e.Location);
    }

    public string? RareLabel(string call)
    {
        if (rare.TryGetValue(call,out var label)) return label;
        foreach (var prefix in prefixes)
            if (call.AsSpan().StartsWith(prefix.Call.AsSpan(0,prefix.Call.Length-1),StringComparison.Ordinal))
                return prefix.Label;
        return null;
    }

    public string? Park(Spot spot,string band)
    {
        if (!Options.Sources.Pota) return null;
        if (parks.TryGetValue((spot.Tx,band,spot.Mode),out var park) &&
            (spot.Park == null || park.StartsWith(spot.Park+" · ",StringComparison.Ordinal))) return park;
        if (spot.Park != null) return spot.Park;
        // A schedule is supporting evidence, never a spot. Avoid guessing between overlapping parks.
        if (!schedule.Contains(spot.Tx)) return spot.CqPota ? "Park unknown" : null;
        var matches = schedule[spot.Tx].Where(a => a.Start <= spot.Time && spot.Time < a.End)
            .Select(a => a.Park).Distinct().Take(2).ToArray();
        if (matches.Length == 1) return matches[0]+" (scheduled)";
        return spot.CqPota ? "Park unknown" : null;
    }

    public string? Destination(string call) => expeditions.GetValueOrDefault(call);

    // Anniversary-style calls, not a verified event list. Exclude ordinary single-digit and portable calls.
    static readonly Regex Anniversary = new(@"\A(?:[A-Z]{1,2}|[0-9][A-Z])[0-9]{2,4}[A-Z]{2,8}\z");
    public static bool PossibleEvent(string call) => Anniversary.IsMatch(call);

    public static bool Special(string call) => call.Length == 3 && call[0] is 'K' or 'W' or 'N' &&
        char.IsAsciiDigit(call[1]) && char.IsAsciiLetterUpper(call[2]) && call[2] != 'X';
}
