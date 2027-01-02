using System.Globalization;

enum LogLevel { Normal, Debug, Trace }

// One local file. All writers, including the crash handler, share the rotation lock.
sealed class AppLog(string path, TimeProvider clock)
{
    public static AppLog? Current { get; private set; }
    public const int MaxMinutes = 7 * 24 * 60;
    readonly object gate = new();
    LogLevel level;
    int minutes = 60;
    DateTimeOffset nextTrim;
    public string Folder => Path.GetDirectoryName(path)!;

    public static void Run(string profile,Action start)
    {
        var log = Current = new AppLog(Path.Combine(profile,"logs","DXAdvisor.log"),TimeProvider.System);
        AppDomain.CurrentDomain.UnhandledException += (_,args) =>
            log.Error("Unhandled exception",args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_,args) => log.Error("Unobserved task",args.Exception);
        // Keep the previous session intact until the saved retention setting is loaded.
        log.Write($"Starting DX Advisor {DXAdvisor.Updates.Installed} on {Environment.OSVersion.Platform}");
        using var timer = new Timer(_ => log.Trim(),null,TimeSpan.FromMinutes(1),TimeSpan.FromMinutes(1));
        start();
        log.Write("Application closed normally");
        log.Trim();
    }

    public void Configure(Preferences prefs)
    {
        lock (gate)
        {
            level = prefs.Logging;
            minutes = prefs.LogMinutes;
            Trim();
            Write($"Logging {level}, retaining {minutes} min");
        }
    }

    public void Error(string action,Exception? error)
    {
        // Exception messages can contain URLs, callsigns or private paths.
        var cause = error?.GetBaseException();
        var stack = cause == null ? "" : new System.Diagnostics.StackTrace(cause,false).ToString();
        Write($"{action}: {cause?.GetType().Name} {stack.Trim()}");
    }

    public void Write(string message, LogLevel severity = LogLevel.Normal)
    {
        lock (gate)
        {
            if (severity > level) return;
            try
            {
                var now = clock.GetUtcNow();
                if (nextTrim != default && now >= nextTrim) Trim();
                Directory.CreateDirectory(Folder);
                var text = message.ReplaceLineEndings(" ");
                File.AppendAllText(path,$"{now:O} [{severity}] {text}\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    // Drop expired entries even when the dashboard is idle. Leave a good file
    // in place if storage fills up during rotation.
    internal void Trim()
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            nextTrim = now.AddMinutes(1);
            var temp = path+".tmp";
            try
            {
                File.Delete(temp);
                if (!File.Exists(path)) return;
                var cutoff = now.AddMinutes(-minutes);
                bool Keep(string line) => line.Length >= 33 &&
                    DateTimeOffset.TryParseExact(line.AsSpan(0,33),"O",CultureInfo.InvariantCulture,
                        DateTimeStyles.None,out var stamp) && stamp >= cutoff && stamp <= now;
                var first = File.ReadLines(path).FirstOrDefault();
                if (first == null || Keep(first)) return;
                File.WriteAllLines(temp,File.ReadLines(path).Where(Keep));
                File.Move(temp,path,true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                try { File.Delete(temp); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
