using System.Text.RegularExpressions;

[Flags]
enum Continent
{
    None=0, Europe=1, NorthAmerica=2, SouthAmerica=4, Asia=8, Africa=16, Oceania=32, Antarctica=64,
    All=Europe | NorthAmerica | SouthAmerica | Asia | Africa | Oceania | Antarctica
}

static class Continents
{
    // Most-specific allocations first: e.g. KH6 is Hawaii, not the mainland US.
    // Shared or special calls are best resolved by the actual operating grid.
    static readonly (Continent Area,Regex Pattern)[] Prefixes =
    [
        (Continent.Antarctica,new(@"^(CE9|KC4(US|AA)[A-Z]$|8J1RL|VK0[AM]|DP0GVN|RI1AN|LU[1-9]Z|3Y0X)")),
        (Continent.Africa,new(@"^(E[A-H][89]|C[QRST]3|3Y0|FT[WXZ]|VQ9|ZD[789]|F[HR]|ZS8)")),
        (Continent.Oceania,new(@"^([AKNW]H[0-9]|JD1|9M[68]|9W[68]|CE0Y|3D2|VP6|F[KOW]|TX)")),
        (Continent.NorthAmerica,new(@"^(4U1UN|OX|YV0|HK0A|PJ[5-8]|F[GIJMPS]|VP[259]|CY[09])")),
        (Continent.SouthAmerica,new(@"^(FY|PJ[24]|VP[08]|9[YZ]|8R|P4|L[O-W]|CP|P[P-Y]|Z[V-Z]|C[A-EV-X]|H[C-DJK]|5[JK]|ZP|O[A-C]|PZ|Y[V-Y]|4M)")),
        (Continent.Asia,new(@"^((R[A-Z]?|U[A-I])[089]|T[A-C][02-9]|8Q|YA|T6|EK|4[J-LP-SXZ]|U[J-Q]|EX|HL|6[K-N]|VU|X[WUXVYZ]|5B|C4|P3|E[PYQZ24]|ZC4|9[MKNVW]|A[45679P-S]|S2|B|VR|Y[IK]|J[A-SYUVT]|7[J-NO]|P5|OD|HZ|HS|3W)")),
        (Continent.Europe,new(@"^(2[A-Z]|[FGIM]|R[A-Z]?[1-7]|U[A-I][1-7]|O[E-RSTUVWYZ]|ZA|E[A-HIJM-OSU-W7]|S[A-MN-RV-Z5]|J[4WX]|4[UO]|Y[LOT-URPQ]|L[AYZB-N]|C[3Q-U]|T[FK7]|D[A-R]|Z[B36]|H[ABGV]|1A|9[AH]|3A|P[A-I]|7S|8S|U[R-Z]|T[A-C]1)")),
        (Continent.NorthAmerica,new(@"^([KNW]|A[A-L]|V[A-GOY234]|X[A-I]|C[6LMO]|8P|ZF|H[HIUQRTOP67]|YS|T[DEGI]|6Y|J[3678]|YN|OX)")),
        (Continent.Africa,new(@"^(3[BCDXV]|E[3LT]|J[25]|C[589N]|5[AC-IKNR-TUVXYZ]|S[079TU]|T[JLNRTUY5]|6[OVW]|7[PQRT-Y]|D[2346]|A2|8O|9[UGO-TXLIJ]|Z[28R-U]|V5|XT)")),
        (Continent.Oceania,new(@"^(T[238]|Z[K-M]|V[K678]|AX|C2|Y[B-HJ]|A3|F[KOW]|P2|H[4]|E[56]|5W|D[U-Z]|4[D-IW])"))
    ];

    static readonly string[] Land = LoadLand();
    static string[] LoadLand()
    {
        using var stream = typeof(Continents).Assembly.GetManifestResourceStream("DXAdvisor.Continents.txt")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n');
    }

    public static Continent Identify(string call,string grid)
    {
        if (Radio.Position(grid) is {} point)
        {
            if (point.Lat < -60) return Continent.Antarctica;
            // One-degree land cells, north to south. Coastal and island cells may need a prefix fallback.
            var y = (int)(90-point.Lat);
            var x = (int)(180+point.Lon);
            var code = Land[y][x];
            if (code != '.') return (Continent)(1 << (code-'0'));
            // Near a coast use neighboring land only if it agrees on one continent.
            var nearby = Continent.None;
            for (int row=Math.Max(0,y-1);row<=Math.Min(179,y+1);row++)
                for (int col=x-1;col<=x+1;col++)
                {
                    var neighbor = Land[row][(col+360)%360];
                    if (neighbor != '.') nearby |= (Continent)(1 << (neighbor-'0'));
                }
            if (nearby is not (Continent.None or Continent.All) && Enum.IsDefined(nearby)) return nearby;
        }
        if (call.EndsWith("/MM") || call.EndsWith("/AM")) return Continent.None;
        var parts = call.Split('/');
        var prefix = parts[0];
        if (parts.Length == 2 && parts[1].Length >= 2 && parts[1].Length < prefix.Length &&
            parts[1] is not ("QRP" or "QRPP" or "POTA" or "LH")) prefix = parts[1];
        foreach (var (area,pattern) in Prefixes)
            if (pattern.IsMatch(prefix)) return area;
        return Continent.None;
    }

    public static bool Hidden(PathReport report,Continent hidden)
    {
        if (hidden == Continent.None) return false;
        var grid = report.AlertCall == report.Spot.Tx ? report.Spot.TxGrid : report.Spot.RxGrid;
        if (grid == "") grid = report.Spot.ParkGrid;
        return (hidden & Identify(report.AlertCall,grid)) != 0;
    }
}
