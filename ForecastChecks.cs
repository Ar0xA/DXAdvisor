
static class ForecastChecks
{
    public static void Run(Action<bool,string> check)
    {
        check(new Preferences().Forecast.Source==ForecastSource.Off,"forecasts opt in");
        check(new ForecastOptions(ForecastSource.Server,100,"http://localhost:3000").Valid() &&
            !new ForecastOptions(ForecastSource.Server,100,"http://server").Valid() &&
            !new ForecastOptions(ForecastSource.Server,100,"https://user@server").Valid(),"forecast endpoint rules");
        var utc=new DateTime(2027,1,2,23,0,0,DateTimeKind.Utc);
        check(Forecast.Covers(utc,utc.AddHours(5),6) && !Forecast.Covers(utc,utc.AddHours(6),6) &&
            !Forecast.Covers(utc,utc.AddHours(-1),6) && !Forecast.Covers(utc.AddDays(29),utc.AddDays(29).AddHours(1),6),
            "cache spans midnight but expires at a new month, clock rollback or six hours");
        var remote=new Forecast();
        remote.ReadServer("""
            {"mode":"SSB","power":100,"currentHour":23,"month":1,"model":"Built-in estimation",
             "hourlyPredictions":{"30m":[{"hour":23,"reliability":90}],"20m":[{"hour":23,"reliability":71},{"hour":0,"reliability":-1}]}}
            ""","SSB",100,["20m","30m"],utc);
        check(remote.Cells.Count==1 && remote.Cells[0].Rating=="Good","remote forecast filters unsupported or invalid cells");
        remote.Cells.Add(new("40m","CW",23,40));
        check(remote.Suggestion(23,["CW"])?.Band=="40m" && remote.Suggestion(23,["FT4"])==null,
            "forecast suggestions respect monitored modes");
        remote.Cells.AddRange([new("20m","SSB",0,95),new("40m","CW",0,55),new("20m","CW",1,75)]);
        check(remote.BetterHour(utc,["CW"])?.Hour==1 && remote.BetterHour(utc,["SSB"])==null,
            "next suggestion uses the first better rating in selected modes");
        check(remote.BetterHour(utc.AddDays(29),["CW"])==null && remote.BetterHour(utc,["FT4"])==null,
            "no later suggestion across a UTC month boundary or without a current estimate");
        try
        {
            remote.ReadServer("""{"mode":"CW","power":100,"currentHour":22,"month":1}""","CW",100,["20m"],utc);
            check(false,"stale forecast accepted");
        }
        catch (InvalidDataException) { check(true,"stale server hour rejected"); }
        var local=Forecast.Run(new(ForecastSource.Local),"JO22","PM95",["160m","30m","20m","6m"],utc,default).GetAwaiter().GetResult();
        check(local.Cells.Count==30 && local.Cells.All(c=>c.Band=="20m" || c.Band=="30m" && c.Mode!="SSB")
            && local.Cells.Select(c=>c.Hour).Distinct().Order().SequenceEqual(new[]{0,1,2,3,4,23}) && local.Muf>0,"local VOACAP across UTC midnight");
    }
}
