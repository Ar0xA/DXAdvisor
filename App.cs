using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Themes.Fluent;
using System.Globalization;

sealed class App : Application
{
    [STAThread]
    public static void Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        if (args is ["--forecast-worker"]) { ForecastWorker.Execute(); return; }
        if (args.Contains("--self-test"))
        {
            Checks.Run();
            return;
        }
        // A single writer per user profile protects settings, card layout and window position.
        var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DXAdvisor");
        FileStream lease;
        try
        {
            Directory.CreateDirectory(profile);
            lease = new FileStream(Path.Combine(profile,"instance.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("DX Advisor is already running or cannot lock its settings: "+ex.Message);
            return;
        }
        using (lease) AppLog.Run(profile,() => AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args));
    }

    public override void Initialize()
    {
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        Styles.Add(new FluentTheme());
        var switches = new Uri("avares://DXAdvisor/Switches.axaml");
        Styles.Add(new StyleInclude(switches) { Source=switches });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new DXAdvisor.MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
