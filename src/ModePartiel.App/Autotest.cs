using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ModePartiel.Core;

namespace ModePartiel.App;

/// <summary>
/// Test automatique lancé par GitHub Actions avec « --autotest dossier ».
/// Tout se passe en SIMULATION : rien n'est fermé ni modifié. Il parcourt les écrans et enregistre des captures à 100 %, 125 % et 150 %.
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
            await Task.Delay(800);
            SnapAll(w, "0-bienvenue");

            await w.GrantAsync();
            await Task.Delay(1500); // voyants internet / batterie
            w.SelectMode(ExamMode.Partiel);
            w.TiersBox.IsChecked = true;
            w.UpdateDurationTexts();
            Expect(w.TotalTextValue.Contains("2 h 40"), "Temps total attendu 2 h 40, obtenu : " + w.TotalTextValue);
            Line("Accueil Partiel : " + w.TotalTextValue);
            SnapAll(w, "1-accueil");

            w.SelectMode(ExamMode.Eval);
            Line("Accueil Éval : " + w.TotalTextValue);
            Expect(w.StartButton.Content as string == "Lancer l'éval", "Bouton Éval incorrect.");
            SnapAll(w, "1-accueil-eval");
            w.SelectMode(ExamMode.Partiel);

            w.ShowSettings();
            await Task.Delay(1200);
            SnapAll(w, "4-reglages");

            w.SetSimulation(true);
            w.ShowHome();
            w.SubjectBox.Text = "Droit des contrats";
            await w.LaunchAsync();
            Line("Lancement (simulation) :");
            foreach (var i in w.Issues) Line("  - " + i.Text);
            await Task.Delay(1200);
            Expect(w.ChronoValue.StartsWith("2:39") || w.ChronoValue.StartsWith("2:40"), "Chrono attendu vers 2:40, obtenu : " + w.ChronoValue);
            Line("Chrono au démarrage : " + w.ChronoValue);
            SnapAll(w, "2-partiel");
            w.ShowPill("Plus que 10 minutes. Pense à enregistrer régulièrement.");
            SnapAll(w, "2-partiel-alerte");

            var mini = new MiniChronoWindow();
            mini.Show();
            mini.Update("2:39:58", TimeLevel.Calm);
            await Task.Delay(300);
            Snap((FrameworkElement)((System.Windows.Controls.Border)mini.Content).Child, Path.Combine(_dir, "5-mini-chrono.png"), 1.25, null);
            mini.Update("0:04:12", TimeLevel.Under5);
            mini.Hint("Pense à enregistrer (Ctrl + S)");
            await Task.Delay(300);
            Snap((FrameworkElement)((System.Windows.Controls.Border)mini.Content).Child, Path.Combine(_dir, "5-mini-chrono-5min.png"), 1.25, null);
            mini.Close();

            await w.FinishExamAsync(timeUp: true);
            await Task.Delay(500);
            SnapAll(w, "3-fin");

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
