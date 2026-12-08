using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace ModePartiel.App;

public partial class App : Application
{
    Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;

        // Mode test automatique (utilisé par GitHub Actions) : captures d'écran en simulation, puis fermeture.
        int at = Array.IndexOf(e.Args, "--autotest");
        if (at >= 0)
        {
            Autotest.Run(this, e.Args.Length > at + 1 ? e.Args[at + 1] : "autotest");
            return;
        }

        _singleInstance = new Mutex(true, @"Local\ModePartiel-unique", out bool first);
        if (!first)
        {
            MessageBox.Show("Mode Partiel est déjà ouvert. Regarde dans la barre des tâches.", "Mode Partiel",
                            MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // Arrêt ou redémarrage de Windows : ne pas bloquer avec une question. La session reste enregistrée.
        if (MainWindow is MainWindow w) w.SessionEnding = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogError("Erreur inattendue", e.Exception);
        e.Handled = true; // l'appli continue : une erreur ne doit pas arrêter le chrono
        if (Autotest.Active) { Autotest.Fail(e.Exception); return; }
        try
        {
            MessageBox.Show("Un problème est survenu, mais Mode Partiel continue de fonctionner.\n\nDétail : " + e.Exception.Message,
                            "Mode Partiel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch { /* rien de plus à faire */ }
    }

    public static void LogError(string where, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Folder);
            File.AppendAllText(AppPaths.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{where}] {ex}\n\n");
        }
        catch { /* le journal n'est pas indispensable */ }
    }
}
