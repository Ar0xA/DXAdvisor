enum ScoreProfile { Balanced, DxHunter, Activity, MyStation, Regional, Custom }

record Weights(int Activity=35,int Reach=25,int Spread=15,int Personal=10,int Wspr=5,int Trend=10)
{
    public int[] Values() => [Activity,Reach,Spread,Personal,Wspr,Trend];
    public bool Valid() => Values().All(x => x is >=0 and <=100) && Values().Sum()>0;
    public double[] Points()
    {
        var values=Values();
        var sum=values.Sum();
        return values.Select(v=>100.0*v/sum).ToArray();
    }
}

record Scoring
{
    public ScoreProfile Profile { get; init; }
    public Weights Custom { get; init; } = new();
    public bool ExcludeTx { get; init; }
    public bool Valid() => Enum.IsDefined(Profile) && Custom?.Valid()==true;
    public static string Label(ScoreProfile profile) => profile switch
    {
        ScoreProfile.DxHunter => "DX hunter", ScoreProfile.MyStation => "My station",
        _ => profile.ToString()
    };
    public Weights Effective() => Profile switch
    {
        ScoreProfile.DxHunter => new(15,40,25,10,0,10),
        ScoreProfile.Activity => new(65,5,5,5,0,20),
        ScoreProfile.MyStation => new(15,20,10,45,5,5),
        ScoreProfile.Regional => new(80,0,0,0,0,20),
        ScoreProfile.Custom => Custom,
        _ => new()
    };

    // Scale each component against its original maximum. Preserve the exact
    // Balanced calculation, including recency, sample size and Kp penalties.
    public BandScore Apply(BandScore b)
    {
        var weights=Effective();
        if (weights==new Weights()) return b;
        var p=weights.Points();
        return b with { Activity=b.Activity/35*p[0], Reach=b.Reach/25*p[1],
            Diversity=b.Diversity/15*p[2], Personal=b.Personal/10*p[3],
            Beacons=b.Beacons/5*p[4], Trend=b.Trend/10*p[5] };
    }
}
