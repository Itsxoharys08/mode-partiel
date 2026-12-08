using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ModePartiel.Core;

namespace ModePartiel.App;

/// <summary>
/// Test automatique lancé par GitHub Actions avec « --autotest dossier ».
/// Tout se passe en SIMULATION : rien n'est fermé ni modifié. Il parcourt les trois écrans,
/// lance les vraies vérifications (lecture seule) et enregistre des captures à 100 %, 125 % et 150 %.
/// </summary>
internal static class Autotest
{
    public static bool Active { get; private set; }
    static string _dir = "autotest";
    static readonly StringBuilder Report = new();
    static App? _app;

    static readonly (string Name, double Width, double Height, double Scale)[] Sizes =
    [
        ("100", 900, 760, 1.0),
        ("125", 870, 600, 1.25),
        ("150", 860, 470, 1.5),
    ];

    public static void Run(App app, string dir)
    {
        Active = true;
        _app = app;
        _dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(_dir);
        var guard = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
        guard.Tick += (_, _) => { guard.Stop(); Fail(new TimeoutException("Le test automatique a dépassé 3 minutes.")); };
        guard.Start();
        _ = RunAsync();
    }

    static async Task RunAsync()
    {
        try
        {
            var w = new MainWindow { AutotestMode = true };
            _app!.MainWindow = w;
            w.Show();
            await WaitFor(() => w.Checks.Count > 0, 30);
            Line("Vérifications au démarrage :");
            foreach (var c in w.Checks) Line($"  [{c.StatusText}] {c.Title} : {c.Detail}");

            w.SubjectBox.Text = "Droit des contrats";
            w.TiersBox.IsChecked = true;
            w.SimulationBox.IsChecked = true;
            w.UpdateDurationTexts();
            w.UpdateSimulationBadge();
            Expect(w.TotalText.Text.Contains("2 h 40"), "Temps total attendu 2 h 40, obtenu : " + w.TotalText.Text);

            await w.PrepareAsync(askConfirmation: false);
            await WaitFor(() => w.PrepLog.Count > 0, 10);
            Line("Préparation (simulation) :");
            foreach (var l in w.PrepLog) Line("  " + l);
            Expect(!w.PrepLog.Any(l => l.Contains("Erreur inattendue")), "Erreur pendant la préparation.");
            await Task.Delay(1000);
            SnapAll(w, "1-preparation");
            SnapContent(w, w.ScreenPrep, "1-preparation-complete");

            w.ShowSettings();
            await Task.Delay(1500);
            SnapAll(w, "4-reglages");

            w.ShowPrep();
            w.StartExam(120);
            await Task.Delay(1200);
            Expect(w.ChronoText.Text.StartsWith("2:39") || w.ChronoText.Text.StartsWith("2:40"), "Chrono attendu vers 2:40, obtenu : " + w.ChronoText.Text);
            Line("Chrono au démarrage : " + w.ChronoText.Text);
            SnapAll(w, "2-partiel");
            w.ShowAlert("Plus que 10 minutes", "Fin à 16 h 40. Pense à enregistrer régulièrement.");
            SnapAll(w, "2-partiel-alerte");

            var mini = new MiniChronoWindow();
            mini.Show();
            mini.Update("2:39:58", TimeLevel.Calm);
            await Task.Delay(300);
            Snap((FrameworkElement)mini.Content, Path.Combine(_dir, "5-mini-chrono.png"), 1.25, null);
            mini.Update("0:04:12", TimeLevel.Under5);
            await Task.Delay(300);
            Snap((FrameworkElement)mini.Content, Path.Combine(_dir, "5-mini-chrono-5min.png"), 1.25, null);
            mini.Close();

            w.FinishExam(timeUp: true);
            await Task.Delay(500);
            SnapAll(w, "3-termine");
            foreach (var l in w.RestorePc()) Line("Restauration : " + l);

            File.WriteAllText(Path.Combine(_dir, "rapport.txt"), Report.ToString());
            w.Close();
            _app.Shutdown(0);
        }
        catch (Exception ex) { Fail(ex); }
    }

    public static void Fail(Exception ex)
    {
        Line("ÉCHEC : " + ex);
        try { File.WriteAllText(Path.Combine(_dir, "rapport.txt"), Report.ToString()); } catch { }
        Console.Error.WriteLine(ex);
        _app?.Shutdown(1);
    }

    static void Line(string s) => Report.AppendLine(s);

    static void Expect(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }

    static async Task WaitFor(Func<bool> condition, int seconds)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException("Attente trop longue dans le test automatique.");
            await Task.Delay(200);
        }
    }

    static void SnapAll(MainWindow w, string name)
    {
        foreach (var (size, width, height, scale) in Sizes)
        {
            w.Width = width;
            w.Height = height;
            w.UpdateLayout();
            Snap((FrameworkElement)w.Content, Path.Combine(_dir, $"{name}-{size}.png"), scale, w.Background);
        }
    }

    /// <summary>Tout le contenu d'un écran, sans être limité par la hauteur de la fenêtre.</summary>
    static void SnapContent(MainWindow w, System.Windows.Controls.ScrollViewer screen, string name)
    {
        w.Width = 900;
        w.Height = 760;
        w.UpdateLayout();
        if (screen.Content is FrameworkElement content)
            Snap(content, Path.Combine(_dir, name + ".png"), 1.0, w.Background);
    }

    static void Snap(FrameworkElement element, string file, double scale, Brush? background)
    {
        element.UpdateLayout();
        double width = Math.Max(1, element.ActualWidth), height = Math.Max(1, element.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            if (background is not null) dc.DrawRectangle(background, null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                             null, new Rect(0, 0, width, height));
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
