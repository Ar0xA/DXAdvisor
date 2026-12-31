static class StabilityChecks
{
    public static void Run(Action<bool,string> check)
    {
        var now = DateTimeOffset.Parse("2026-12-31T14:30:00Z");
        var station = new Selection("JO32AA","PD3AN",["40m","20m"],["FT4","FT8","JS8","PSK31"],[],4000,false);
        var spot = new Spot(now,7.0475,"FT4","K1ABC","PA1RX","FN42","JO32AA");
        Scan Analyze(params Spot[] spots) => Radio.Analyze(station,[new("test",now,[..spots])],now);
        var txOnly = spot with { RxGrid="",Snr=-9 };
        var rxOnly = spot with { TxGrid="",Source="RBN" };
        foreach (var scan in new[]{Analyze(txOnly,rxOnly),Analyze(rxOnly,txOnly)})
            check(scan.Ranking.First().Calls("FT4")==1 && scan.Alerts.Single().Spot is { Snr:-9,TxGrid:"FN42",RxGrid:"JO32AA" },
                "complementary duplicate reports retain both grids and SNR regardless of order");
        // Next check
    }
}
