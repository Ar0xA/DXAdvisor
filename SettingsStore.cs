using System.Text.Json;
using System.Text.RegularExpressions;

namespace DXAdvisor;

static class SettingsStore
{
    public static Settings? Parse(string text,Selection defaults)
    {
        var config = JsonSerializer.Deserialize<Settings>(text);
        if (config?.Station is not { Demo:false } station || config.Options?.Valid()!=true) return null;
        // Never supply a sample locator or callsign to a real station. Missing selections
        // are repaired before opening the editor, not passed through to monitoring.
        var bands = station.Bands?.Where(b => b!=null && Radio.Bands.ContainsKey(b)).Distinct().ToArray();
        var modes = station.Modes?.Where(Radio.Modes.Contains).Distinct().ToArray();
        var watch = (station.Watch ?? []).Where(w => Regex.IsMatch(w ?? "",@"\A[A-Z0-9/]{2,18}\*?\z"))
            .Distinct().Take(30).ToArray();
        var normalized = station with
        {
            Grid=station.Grid ?? "", Call=station.Call ?? "", Watch=watch,
            Bands=bands is { Length:>0 } ? bands : defaults.Bands,
            Modes=modes is { Length:>0 } ? modes : defaults.Modes,
            Dx=station.Dx is >=0 and <=20000 ? station.Dx : defaults.Dx
        };
        return (config with { Station=normalized,Path=config.Path ?? "",
            Layout=config.Layout?.Valid()==true ? config.Layout : new() }).WithExamples();
    }

    public static Settings? Load(string path,Selection defaults,out bool recovered)
    {
        recovered = false;
        foreach (var candidate in new[]{path,path+".bak"})
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                if (Parse(File.ReadAllText(candidate),defaults) is {} config)
                {
                    recovered = candidate!=path;
                    return config;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return null;
    }

    public static void Save(string path,Settings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path+".tmp";
        File.WriteAllText(temporary,JsonSerializer.Serialize(settings));
        // Do not replace the last good backup with a malformed primary file.
        bool backup = false;
        if (File.Exists(path))
        {
            try { backup = Parse(File.ReadAllText(path),settings.Station)!=null; }
            catch (JsonException) { }
        }
        if (backup) File.Replace(temporary,path,path+".bak");
        else File.Move(temporary,path,true);
    }
}
