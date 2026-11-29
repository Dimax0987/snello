using System.Windows;
using System.Windows.Threading;
using Snello.Core;
using Wpf.Ui.Appearance;

namespace Snello;

public partial class App : Application
{
    /// <summary>Modalità test: --shot &lt;cartella&gt; salva uno screenshot di ogni pagina ed esce.</summary>
    public static string? ShotDir { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Error("crash: " + a.ExceptionObject);

        // --lang it|en: lingua solo per questa esecuzione (test con screenshot)
        var li = Array.IndexOf(e.Args, "--lang");
        if (li >= 0 && li + 1 < e.Args.Length) L.Set(e.Args[li + 1]);

        var ci = Array.IndexOf(e.Args, "--i18n-check");
        if (ci >= 0 && ci + 1 < e.Args.Length) { Shutdown(I18nCheck.Run(e.Args[ci + 1])); return; }

        var i = Array.IndexOf(e.Args, "--shot");
        if (i >= 0 && i + 1 < e.Args.Length) ShotDir = e.Args[i + 1];

        ApplyTheme(AppSettings.Current.Theme);
        Log.Info($"Snello avviato (admin={Sys.IsAdmin}, lingua={(L.English ? "en" : "it")})");
        if (ShotDir is null) Task.Run(SelfSetup.Ensure);
        new MainWindow().Show();
    }

    public static void ApplyTheme(string theme)
    {
        switch (theme)
        {
            case "light": ApplicationThemeManager.Apply(ApplicationTheme.Light); break;
            case "dark": ApplicationThemeManager.Apply(ApplicationTheme.Dark); break;
            default: ApplicationThemeManager.ApplySystemTheme(); break;
        }
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("errore interfaccia: " + e.Exception);
        if (ShotDir is not null) { Environment.Exit(3); return; }
        MessageBox.Show(L.T("Si è verificato un errore imprevisto:") + "\n\n" + e.Exception.Message + "\n\n" + L.T("I dettagli sono nel registro: ") + Log.FilePath,
            "Snello", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
