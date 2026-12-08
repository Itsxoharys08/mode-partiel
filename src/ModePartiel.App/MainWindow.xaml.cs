using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ModePartiel.App.Systeme;
using ModePartiel.Core;

namespace ModePartiel.App;

public sealed record AppChip(string Name, string Label, bool IsKeep);
public sealed record RunningApp(string Name, string Label);

public partial class MainWindow : Window
{
    readonly JsonStore<AppLists> _settingsStore = new(AppPaths.SettingsFile);
    readonly JsonStore<SessionState> _sessionStore = new(AppPaths.SessionFile);
    readonly ObservableCollection<CheckItem> _checks = [];
    readonly ObservableCollection<string> _prepLog = [];
    readonly ObservableCollection<string> _restoreLog = [];
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly DispatcherTimer _monitor = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromSeconds(20) };

    AppLists _lists = AppLists.CreateDefault();
    SessionState? _session;
    int _hours = 2, _minutes;
    bool _dndConfirmed, _busy, _checking, _monitorBusy;
    AlertTracker _alerts = new();
    MiniChronoWindow? _mini;
    bool _miniHiddenByUser;

    // Surveillance pendant l'épreuve
    readonly HashSet<string> _alertedApps = new(StringComparer.OrdinalIgnoreCase);
    bool _netAlerted, _chargerAlerted, _battery20Alerted, _battery10Alerted;
    int _monitorTicks;

    internal bool AutotestMode { get; set; }
    internal IReadOnlyList<CheckItem> Checks => _checks;
    internal IReadOnlyList<string> PrepLog => _prepLog;
    internal bool SessionEnding { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        ChecksList.ItemsSource = _checks;
        PrepLogList.ItemsSource = _prepLog;
        RestoreLogList.ItemsSource = _restoreLog;
        _clock.Tick += (_, _) => ClockTick();
        _monitor.Tick += async (_, _) => await MonitorTick();
        _previewTimer.Tick += (_, _) => UpdateDurationTexts();
        Loaded += OnLoaded;
        // Le gros chrono rétrécit sur les petits écrans (150 %) pour rester visible sans défiler.
        SizeChanged += (_, _) => ChronoBox.MaxHeight = Math.Clamp(ActualHeight * 0.24, 70, 170);
        try
        {
            var icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/icon-256.png"));
            Icon = icon;
            Logo.Source = icon;
        }
        catch { /* sans icône, l'appli marche quand même */ }
    }

    // ---------------------------------------------------------------- Démarrage et reprise

    async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        FitToScreen();
        _lists = _settingsStore.Load() ?? AppLists.CreateDefault();
        _lists.Sanitize();
        _session = AutotestMode ? null : _sessionStore.Load();

        if (_session is { } s)
        {
            SubjectBox.Text = s.Subject;
            if (s.BaseMinutes > 0) { _hours = Math.Min(s.BaseMinutes / 60, ExamTiming.MaxHours); _minutes = s.BaseMinutes % 60 / 5 * 5; }
            TiersBox.IsChecked = s.TiersTemps;
            SimulationBox.IsChecked = s.Simulation;
            _dndConfirmed = s.DndConfirmed;
            if (!s.Simulation && s.SleepBlocked) PowerService.BlockSleep();

            if (s.Phase == SessionPhase.Running && s.End is { } end && s.Start is not null)
            {
                ShowRunning();
                if (end > DateTimeOffset.Now)
                    ShowAlert("Chrono repris", $"Mode Partiel s'était fermé. Le chrono a continué : fin toujours prévue à {ExamTiming.FormatClock(end.ToLocalTime())}.", toast: false);
                else FinishExam(timeUp: true);
            }
            else if (s.Phase == SessionPhase.Finished) ShowDone(timeUp: true);
            else
            {
                ShowPrep();
                if (s.HasChangesToRestore)
                {
                    ResumeText.Text = "Ton PC avait déjà été préparé (son coupé, veille bloquée). Tu peux démarrer le partiel, ou tout remettre comme avant.";
                    ResumeBanner.Visibility = Visibility.Visible;
                }
            }
        }
        else ShowPrep();

        UpdateDurationTexts();
        UpdateSimulationBadge();
        _previewTimer.Start();
        await RunChecksAsync();
    }

    /// <summary>Taille de fenêtre adaptée à l'écran (100 %, 125 %, 150 %…).</summary>
    void FitToScreen()
    {
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, area.Width - 24);
        Height = Math.Min(Height, area.Height - 24);
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + (area.Height - Height) / 2;
    }

    // ---------------------------------------------------------------- Navigation

    void ShowScreen(ScrollViewer screen, int step)
    {
        foreach (var s in new[] { ScreenPrep, ScreenRun, ScreenDone, ScreenSettings })
            s.Visibility = s == screen ? Visibility.Visible : Visibility.Collapsed;
        var pills = new[] { Pill1, Pill2, Pill3 };
        for (int i = 0; i < pills.Length; i++)
            pills[i].Background = (Brush)FindResource(i + 1 == step ? "LavenderBrush" : "LavenderSoftBrush");
        screen.ScrollToTop();
    }

    internal void ShowPrep() => ShowScreen(ScreenPrep, 1);

    internal void ShowRunning()
    {
        if (_session?.Start is not { } start || _session.End is not { } end) return;
        ShowScreen(ScreenRun, 2);
        RunSubject.Text = string.IsNullOrWhiteSpace(_session.Subject) ? "Partiel" : _session.Subject;
        RunStart.Text = ExamTiming.FormatClock(start.ToLocalTime());
        RunEnd.Text = ExamTiming.FormatClock(end.ToLocalTime());
        RunDuration.Text = ExamTiming.FormatDuration(_session.TotalMinutes) + (_session.TiersTemps ? " (tiers-temps)" : "");
        _alerts = new AlertTracker();
        _alerts.Check(Countdown.Remaining(end, DateTimeOffset.Now)); // pas d'alerte immédiate pour un seuil déjà passé
        ResetMonitorFlags();
        ClockTick();
        _clock.Start();
        _monitor.Start();
        if (!_miniHiddenByUser) ShowMini();
    }

    internal void ShowDone(bool timeUp)
    {
        ShowScreen(ScreenDone, 3);
        DoneTitle.Text = timeUp ? "Temps écoulé : envoie ta copie" : "Partiel terminé : envoie ta copie";
        bool restored = _session is null || !_session.HasChangesToRestore;
        RestoreButton.IsEnabled = !restored;
        NewExamButton.Visibility = restored ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void ShowSettings()
    {
        ShowScreen(ScreenSettings, 1);
        RefreshSettingsLists();
        _ = RefreshRunningAppsAsync();
    }

    // ---------------------------------------------------------------- Écran Préparation

    int? BaseMinutes => ExamTiming.BaseMinutes(_hours, _minutes);

    internal void UpdateDurationTexts()
    {
        HoursText.Text = $"{_hours} h";
        MinutesText.Text = $"{_minutes:00} min";
        if (BaseMinutes is not int b)
        {
            TotalText.Text = "Choisis une durée.";
            EndPreviewText.Text = "";
            StartButton.IsEnabled = false;
            return;
        }
        int total = ExamTiming.TotalMinutes(b, TiersBox.IsChecked == true);
        TotalText.Text = $"Temps total : {ExamTiming.FormatDuration(total)}";
        EndPreviewText.Text = $"Si tu démarres maintenant, fin à {ExamTiming.FormatClock(ExamTiming.EndTime(DateTimeOffset.Now, total))}.";
        StartButton.IsEnabled = true;
    }

    void HoursMinus_Click(object s, RoutedEventArgs e) { _hours = Math.Max(0, _hours - 1); UpdateDurationTexts(); }
    void HoursPlus_Click(object s, RoutedEventArgs e) { _hours = Math.Min(ExamTiming.MaxHours, _hours + 1); UpdateDurationTexts(); }
    void MinutesMinus_Click(object s, RoutedEventArgs e) { _minutes = _minutes == 0 ? 55 : _minutes - 5; UpdateDurationTexts(); }
    void MinutesPlus_Click(object s, RoutedEventArgs e) { _minutes = _minutes == 55 ? 0 : _minutes + 5; UpdateDurationTexts(); }
    void Tiers_Click(object s, RoutedEventArgs e) => UpdateDurationTexts();

    void Simulation_Click(object s, RoutedEventArgs e)
    {
        if (_session is { HasChangesToRestore: true } && SimulationBox.IsChecked == true)
        {
            Dialogs.Info(this, "Simulation", "Ton PC a déjà été préparé pour de vrai. Remets-le comme avant pour passer en simulation.");
            SimulationBox.IsChecked = false;
        }
        UpdateSimulationBadge();
    }

    bool Simulating => SimulationBox.IsChecked == true;

    internal void UpdateSimulationBadge()
    {
        bool sim = _session?.Simulation ?? Simulating;
        SimBadge.Visibility = sim || Simulating ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Crée ou met à jour la session et l'enregistre tout de suite (pour la reprise).</summary>
    SessionState EnsureSession()
    {
        _session ??= new SessionState { Phase = SessionPhase.Prepared };
        _session.Subject = SubjectBox.Text.Trim();
        _session.BaseMinutes = BaseMinutes ?? 0;
        _session.TiersTemps = TiersBox.IsChecked == true;
        _session.Simulation = Simulating;
        _session.DndConfirmed = _dndConfirmed;
        SaveSession();
        return _session;
    }

    void SaveSession()
    {
        if (_session is null || AutotestMode) return;
        try { _sessionStore.Save(_session); }
        catch (Exception ex) { App.LogError("Enregistrement de la session", ex); }
    }

    async void Prepare_Click(object sender, RoutedEventArgs e) => await PrepareAsync(askConfirmation: true);

    internal async Task PrepareAsync(bool askConfirmation)
    {
        if (_busy) return;
        bool sim = Simulating;
        var preview = await Task.Run(() => ClosePlanner.Preview(AppScanner.VisibleWindows(), AppScanner.Processes(), _lists,
                                                               Environment.ProcessId, AppScanner.CurrentSessionId));
        if (askConfirmation)
        {
            var bullets = new List<string>();
            bullets.Add(preview.Count == 0 ? "Aucune application à fermer pour l'instant." : "Fermer proprement :");
            bullets.AddRange(preview.Select(p => "    • " + p));
            bullets.Add("Couper le son");
            bullets.Add("Empêcher la mise en veille de l'écran et du PC");
            bullets.Add("Ouvrir Outlook et ONLYOFFICE");
            bullets.Add("Ouvrir le réglage « Ne pas déranger »");
            var intro = sim
                ? "SIMULATION : rien ne sera fermé ni modifié. Voici ce qui serait fait :"
                : "Enregistre ton travail avant de continuer. Une appli qui demande « Enregistrer ? » ne sera jamais fermée de force : elle te sera signalée.";
            if (!Dialogs.Confirm(this, "Préparer mon PC ?", intro, bullets, sim ? "Lancer la simulation" : "Oui, préparer", "Annuler")) return;
        }

        _busy = true;
        PrepareButton.IsEnabled = false;
        _prepLog.Clear();
        try
        {
            var session = EnsureSession();
            UpdateSimulationBadge();

            // 1. Applications
            if (sim)
            {
                Log(preview.Count == 0 ? "✓ Simulation : aucune appli à fermer." : $"✓ Simulation : {preview.Count} élément(s) auraient été fermés (rien n'a été fermé).");
            }
            else
            {
                Log("… Fermeture des applications (quelques secondes)…");
                try
                {
                    var report = await Task.Run(() => AppCloser.Close(_lists));
                    _prepLog.RemoveAt(_prepLog.Count - 1);
                    Log(report.Closed.Count == 0 ? "✓ Aucune appli à fermer." : $"✓ Fermé : {string.Join(", ", report.Closed.Select(Short).Distinct())}.");
                    foreach (var still in report.StillOpen)
                        Log($"⚠ {Short(still)} ne s'est pas fermée : elle a peut-être un travail non enregistré. Enregistre puis ferme-la toi-même.");
                    foreach (var err in report.Errors) Log("⚠ " + err);
                }
                catch (Exception ex) { Log("⚠ La fermeture des applis a échoué : " + ex.Message); }
            }

            // 2. Son
            if (sim) Log("✓ Simulation : le son n'a pas été coupé.");
            else
            {
                try
                {
                    bool before = AudioService.IsMuted();
                    session.OriginalMuted ??= before;
                    SaveSession();
                    AudioService.SetMute(true);
                    Log(AudioService.IsMuted() ? "✓ Son coupé (vérifié)." : "⚠ Le son n'a pas pu être coupé : coupe-le toi-même.");
                }
                catch (Exception ex) { Log($"⚠ Le son n'a pas pu être coupé ({ex.Message}) : coupe-le toi-même."); }
            }

            // 3. Veille
            if (sim) Log("✓ Simulation : la mise en veille n'a pas été bloquée.");
            else if (PowerService.BlockSleep())
            {
                session.SleepBlocked = true;
                SaveSession();
                Log("✓ Mise en veille bloquée tant que Mode Partiel est ouvert. Ne referme pas l'écran du portable.");
            }
            else Log("⚠ Windows a refusé de bloquer la mise en veille : touche la souris de temps en temps.");

            // 4. Outlook et ONLYOFFICE
            OpenApp("Outlook", AppLauncher.OutlookProcesses, AppLauncher.FindOutlook(), sim);
            OpenApp("ONLYOFFICE", AppLauncher.OnlyofficeProcesses, AppLauncher.FindOnlyoffice(), sim);

            // 5. Ne pas déranger (pas de méthode fiable : on ouvre le réglage)
            try
            {
                if (!AutotestMode) SettingsPages.Open(SettingsPages.Notifications);
                Log("→ Dans Paramètres, active « Ne pas déranger », puis clique sur « C'est fait » dans la liste ci-dessous.");
                Log("→ Ensuite, clique sur « Ouvrir le réglage » à la ligne Bluetooth et coupe le Bluetooth.");
            }
            catch (Exception ex) { Log("⚠ Le réglage n'a pas pu s'ouvrir : " + ex.Message); }

            ResumeBanner.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Log("⚠ Erreur inattendue : " + ex.Message);
            App.LogError("Préparation", ex);
        }
        finally
        {
            _busy = false;
            PrepareButton.IsEnabled = true;
        }
        await Task.Delay(AutotestMode ? 0 : 2500); // laisse Outlook et ONLYOFFICE démarrer
        await RunChecksAsync();
    }

    static string Short(string label) => label.Length <= 70 ? label : label[..67] + "…";

    void Log(string line) => _prepLog.Add(line);

    void OpenApp(string name, string[] processes, AppLauncher.Found? found, bool sim)
    {
        try
        {
            if (AppScanner.IsRunning(processes)) { Log($"✓ {name} est déjà ouvert."); return; }
            if (found is null) { Log($"⚠ {name} est introuvable sur ce PC : ouvre-le toi-même depuis le menu Démarrer."); return; }
            if (sim) { Log($"✓ Simulation : {found.Name} a été trouvé (il n'a pas été ouvert)."); return; }
            AppLauncher.Start(found);
            Log($"✓ {found.Name} est en train de s'ouvrir.");
        }
        catch (Exception ex) { Log($"⚠ {name} n'a pas pu s'ouvrir ({ex.Message}) : ouvre-le toi-même."); }
    }

    async void Recheck_Click(object sender, RoutedEventArgs e) => await RunChecksAsync();

    internal async Task RunChecksAsync()
    {
        if (_checking) return;
        _checking = true;
        RecheckButton.IsEnabled = false;
        RecheckButton.Content = "Vérification…";
        try
        {
            var items = await SystemChecks.RunAllAsync(_lists, _dndConfirmed);
            _checks.Clear();
            foreach (var i in items) _checks.Add(i);
        }
        catch (Exception ex) { App.LogError("Vérifications", ex); }
        finally
        {
            _checking = false;
            RecheckButton.IsEnabled = true;
            RecheckButton.Content = "Revérifier";
        }
    }

    async void CheckAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        try
        {
            switch (key)
            {
                case "open-dnd": SettingsPages.Open(SettingsPages.Notifications); return;
                case "open-bluetooth": SettingsPages.Open(SettingsPages.Bluetooth); return;
                case "dnd-done":
                    _dndConfirmed = true;
                    if (_session is not null) { _session.DndConfirmed = true; SaveSession(); }
                    break;
                case "mute":
                    if (Simulating) { Dialogs.Info(this, "Simulation", "En simulation, le son n'est pas modifié."); return; }
                    var s = EnsureSession();
                    s.OriginalMuted ??= AudioService.IsMuted();
                    SaveSession();
                    AudioService.SetMute(true);
                    break;
                case "open-outlook":
                    if (AppLauncher.FindOutlook() is { } o) AppLauncher.Start(o);
                    await Task.Delay(2500);
                    break;
                case "open-onlyoffice":
                    if (AppLauncher.FindOnlyoffice() is { } oo) AppLauncher.Start(oo);
                    await Task.Delay(2500);
                    break;
            }
        }
        catch (Exception ex) { Dialogs.Info(this, "Action impossible", "Ça n'a pas marché : " + ex.Message); }
        await RunChecksAsync();
    }

    async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (BaseMinutes is not int b) return;
        if (_checking) await Task.Delay(300);
        var red = _checks.Where(c => c.Status == CheckStatus.Problem).Select(c => $"{c.Title} : {c.Detail}").ToList();
        if (red.Count > 0 && !Dialogs.Confirm(this, "Il reste des voyants à régler",
                "Tu peux démarrer quand même, mais vérifie d'abord :", red, "Démarrer quand même", "Revenir")) return;
        StartExam(b);
    }

    internal void StartExam(int baseMinutes)
    {
        var s = EnsureSession();
        var now = DateTimeOffset.Now;
        s.TotalMinutes = ExamTiming.TotalMinutes(baseMinutes, s.TiersTemps);
        s.Start = now;
        s.End = ExamTiming.EndTime(now, s.TotalMinutes);
        s.Phase = SessionPhase.Running;
        if (!s.Simulation)
        {
            if (PowerService.BlockSleep()) s.SleepBlocked = true;
            try { AutoStartService.Add(); s.AutoStartAdded = true; }
            catch (Exception ex) { App.LogError("Relance automatique", ex); }
        }
        SaveSession();
        _miniHiddenByUser = false;
        ShowRunning();
    }

    async void UndoPrep_Click(object sender, RoutedEventArgs e)
    {
        if (!Dialogs.Confirm(this, "Remettre mon PC comme avant ?", "Le son et la veille reprennent leur état d'avant.", null, "Oui", "Annuler")) return;
        _prepLog.Clear();
        foreach (var line in RestorePc()) _prepLog.Add(line);
        ResumeBanner.Visibility = Visibility.Collapsed;
        await RunChecksAsync();
    }

    // ---------------------------------------------------------------- Écran Partiel en cours

    void ClockTick()
    {
        if (_session?.End is not { } end || _session.Start is not { } start) return;
        var now = DateTimeOffset.Now;
        var remaining = Countdown.Remaining(end, now);
        var level = Countdown.Level(remaining);
        ChronoText.Text = Countdown.Format(remaining);
        RunProgress.Value = Countdown.Progress(start, end, now);
        ChronoCard.Background = (Brush)FindResource(LevelBrush(level));
        _mini?.Update(Countdown.Format(remaining), level);

        if (_alerts.Check(remaining) is int minutes)
            ShowAlert($"Plus que {minutes} minutes", minutes == 5
                ? "Enregistre ta copie maintenant (Ctrl + S) et prépare l'envoi."
                : $"Fin à {ExamTiming.FormatClock(end.ToLocalTime())}. Pense à enregistrer régulièrement.");

        if (remaining == TimeSpan.Zero) FinishExam(timeUp: true);
    }

    internal static string LevelBrush(TimeLevel level) => level switch
    {
        TimeLevel.Under30 => "SkySoftBrush",
        TimeLevel.Under10 => "PeachSoftBrush",
        TimeLevel.Under5 or TimeLevel.Over => "RoseSoftBrush",
        _ => "LavenderSoftBrush",
    };

    void ResetMonitorFlags()
    {
        _alertedApps.Clear();
        _netAlerted = _chargerAlerted = _battery20Alerted = _battery10Alerted = false;
        _monitorTicks = 0;
    }

    async Task MonitorTick()
    {
        if (_monitorBusy || _session?.Phase != SessionPhase.Running) return;
        _monitorBusy = true;
        try
        {
            var (windows, processes) = await Task.Run(() => (AppScanner.VisibleWindows(), AppScanner.Processes()));
            var forbidden = ClosePlanner.ForbiddenRunning(processes, windows, _lists, Environment.ProcessId, AppScanner.CurrentSessionId);
            foreach (var app in forbidden.Where(a => !_alertedApps.Contains(a)))
                ShowAlert($"{app} s'est rouvert", "Ferme-le si tu n'en as pas besoin pendant l'épreuve.");
            _alertedApps.Clear();
            _alertedApps.UnionWith(forbidden);

            bool wifi = NetworkService.WifiConnected();
            bool internet = true;
            if (!wifi || _netAlerted || _monitorTicks % 12 == 0) internet = wifi && await NetworkService.InternetWorks();
            if ((!wifi || !internet) && !_netAlerted)
            {
                _netAlerted = true;
                ShowAlert(wifi ? "Plus d'accès à internet" : "Le Wi-Fi est coupé", "Vérifie ta connexion : tu en as besoin pour envoyer ta copie. Continue à composer en attendant.");
            }
            else if (wifi && internet && _netAlerted)
            {
                _netAlerted = false;
                ShowAlert("Connexion revenue", "Le Wi-Fi et internet fonctionnent de nouveau.", level: "ok");
            }

            var power = PowerService.Read();
            if (power.HasBattery)
            {
                if (power.OnCharger == false && !_chargerAlerted) { _chargerAlerted = true; ShowAlert("Chargeur débranché", "Rebranche ton chargeur."); }
                if (power.OnCharger == true) _chargerAlerted = false;
                if (power.OnCharger != true && power.Percent is int pct)
                {
                    if (pct <= 10 && !_battery10Alerted) { _battery10Alerted = _battery20Alerted = true; ShowAlert($"Batterie très faible ({pct} %)", "Branche ton chargeur tout de suite et enregistre ta copie."); }
                    else if (pct <= 20 && !_battery20Alerted) { _battery20Alerted = true; ShowAlert($"Batterie faible ({pct} %)", "Branche ton chargeur."); }
                }
            }
            _monitorTicks++;
        }
        catch (Exception ex) { App.LogError("Surveillance", ex); }
        finally { _monitorBusy = false; }
    }

    internal void ShowAlert(string title, string text, bool toast = true, string level = "warn")
    {
        AlertTitle.Text = $"{title} · {DateTime.Now:HH:mm}";
        AlertText.Text = text;
        AlertBanner.Visibility = Visibility.Visible;
        if (toast && !AutotestMode) ToastWindow.Show(title, text, level == "ok");
    }

    void ShowMini()
    {
        if (_mini is null)
        {
            _mini = new MiniChronoWindow();
            _mini.OpenMainRequested += (_, _) => BringToFront();
            _mini.Closed += (_, _) => _mini = null;
            _mini.HideRequested += (_, _) => { _miniHiddenByUser = true; _mini?.Close(); };
        }
        if (!AutotestMode) _mini.Show();
    }

    void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    void ToggleMini_Click(object sender, RoutedEventArgs e)
    {
        if (_mini is not null) { _miniHiddenByUser = true; _mini.Close(); }
        else { _miniHiddenByUser = false; ShowMini(); ClockTick(); }
    }

    void Restart_Click(object sender, RoutedEventArgs e)
    {
        if (_session is null) return;
        if (!Dialogs.Confirm(this, "Relancer le chrono ?", $"Le chrono repart de zéro maintenant, pour {ExamTiming.FormatDuration(_session.TotalMinutes)}.",
                null, "Oui, relancer", "Annuler")) return;
        var now = DateTimeOffset.Now;
        _session.Start = now;
        _session.End = ExamTiming.EndTime(now, _session.TotalMinutes);
        SaveSession();
        AlertBanner.Visibility = Visibility.Collapsed;
        ShowRunning();
    }

    void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (!Dialogs.Confirm(this, "Arrêter le partiel ?", "Le chrono s'arrête et tu passes à l'envoi de ta copie.", null, "Oui, arrêter", "Continuer le partiel")) return;
        FinishExam(timeUp: false);
    }

    internal void FinishExam(bool timeUp)
    {
        _clock.Stop();
        _monitor.Stop();
        if (_session is not null)
        {
            _session.Phase = SessionPhase.Finished;
            if (_session.AutoStartAdded)
            {
                try { AutoStartService.Remove(); _session.AutoStartAdded = false; }
                catch (Exception ex) { App.LogError("Relance automatique", ex); }
            }
            SaveSession();
        }
        _mini?.Update(timeUp ? "Fini !" : "Terminé", TimeLevel.Over);
        if (timeUp && !AutotestMode) ToastWindow.Show("Temps écoulé", "Enregistre ta copie et envoie-la.", false);
        ShowDone(timeUp);
        if (timeUp) BringToFront();
    }

    // ---------------------------------------------------------------- Écran Terminé

    void Restore_Click(object sender, RoutedEventArgs e)
    {
        _restoreLog.Clear();
        foreach (var line in RestorePc()) _restoreLog.Add(line);
        _mini?.Close();
        RestoreButton.IsEnabled = false;
        NewExamButton.Visibility = Visibility.Visible;
    }

    /// <summary>Remet le son, la veille et la relance automatique comme avant. Chaque étape est indépendante.</summary>
    internal List<string> RestorePc()
    {
        var lines = new List<string>();
        var s = _session;
        if (s is null || s.Simulation || !s.HasChangesToRestore)
        {
            lines.Add("✓ Rien à remettre : Mode Partiel n'avait rien modifié.");
        }
        else
        {
            if (s.OriginalMuted is bool wasMuted)
            {
                try { AudioService.SetMute(wasMuted); lines.Add(wasMuted ? "✓ Son laissé coupé, comme avant." : "✓ Son remis."); s.OriginalMuted = null; }
                catch (Exception ex) { lines.Add($"⚠ Le son n'a pas pu être remis ({ex.Message}) : remets-le toi-même."); }
            }
            if (s.SleepBlocked)
            {
                PowerService.AllowSleep();
                s.SleepBlocked = false;
                lines.Add("✓ Mise en veille de nouveau autorisée.");
            }
            if (s.AutoStartAdded)
            {
                try { AutoStartService.Remove(); s.AutoStartAdded = false; }
                catch (Exception ex) { lines.Add("⚠ " + ex.Message); }
            }
        }
        lines.Add("→ Ne pas déranger et Bluetooth : remets-les toi-même si tu veux (Paramètres).");

        if (s is not null && !s.HasChangesToRestore)
        {
            try { _sessionStore.Delete(); } catch (Exception ex) { App.LogError("Suppression de la session", ex); }
            _session = null;
        }
        else SaveSession();
        UpdateSimulationBadge();
        return lines;
    }

    async void NewExam_Click(object sender, RoutedEventArgs e)
    {
        _session = null;
        _dndConfirmed = false;
        _prepLog.Clear();
        _restoreLog.Clear();
        AlertBanner.Visibility = Visibility.Collapsed;
        ShowPrep();
        UpdateDurationTexts();
        await RunChecksAsync();
    }

    // ---------------------------------------------------------------- Réglages

    void OpenSettings_Click(object sender, RoutedEventArgs e) => ShowSettings();

    async void CloseSettings_Click(object sender, RoutedEventArgs e)
    {
        SettingsMessage.Text = "";
        ShowPrep();
        await RunChecksAsync();
    }

    void RefreshSettingsLists()
    {
        ToCloseList.ItemsSource = _lists.ToClose.OrderBy(n => AppCatalog.FriendlyName(n))
            .Select(n => new AppChip(n, ChipLabel(n), false)).ToList();
        KeepList.ItemsSource = _lists.Keep.OrderBy(n => AppCatalog.FriendlyName(n))
            .Select(n => new AppChip(n, ChipLabel(n), true)).ToList();
    }

    static string ChipLabel(string name)
    {
        var f = AppCatalog.FriendlyName(name);
        return string.Equals(f, name, StringComparison.OrdinalIgnoreCase) ? f : $"{f} ({name})";
    }

    async Task RefreshRunningAppsAsync()
    {
        var windows = await Task.Run(() => AppScanner.VisibleWindows());
        RunningAppsList.ItemsSource = windows
            .Where(w => w.ProcessId != Environment.ProcessId && !AppCatalog.IsProtected(w.ProcessName))
            .GroupBy(w => w.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Select(g => new RunningApp(g.Key, $"{ChipLabel(g.Key)} – {g.First().Title}"))
            .OrderBy(a => a.Label)
            .ToList();
    }

    void AddEntry(string? raw, bool keep)
    {
        var error = AppCatalog.ValidateNewEntry(raw);
        if (error is not null) { SettingsMessage.Text = error; return; }
        var name = AppCatalog.Normalize(raw);
        var (target, other) = keep ? (_lists.Keep, _lists.ToClose) : (_lists.ToClose, _lists.Keep);
        other.RemoveAll(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        if (!AppCatalog.Contains(target, name)) target.Add(name);
        SaveLists();
        SettingsMessage.Text = "";
    }

    void SaveLists()
    {
        _lists.Sanitize();
        try { _settingsStore.Save(_lists); }
        catch (Exception ex) { SettingsMessage.Text = "La liste n'a pas pu être enregistrée : " + ex.Message; }
        RefreshSettingsLists();
    }

    void AddClose_Click(object sender, RoutedEventArgs e) { AddEntry(AddCloseBox.Text, keep: false); AddCloseBox.Clear(); }
    void AddKeep_Click(object sender, RoutedEventArgs e) { AddEntry(AddKeepBox.Text, keep: true); AddKeepBox.Clear(); }
    void RunningToClose_Click(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string n }) AddEntry(n, keep: false); }
    void RunningToKeep_Click(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string n }) AddEntry(n, keep: true); }

    void RemoveChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AppChip chip }) return;
        (chip.IsKeep ? _lists.Keep : _lists.ToClose).RemoveAll(n => string.Equals(n, chip.Name, StringComparison.OrdinalIgnoreCase));
        SaveLists();
    }

    void ResetLists_Click(object sender, RoutedEventArgs e)
    {
        if (!Dialogs.Confirm(this, "Revenir à la liste par défaut ?", "Tes ajouts et retraits seront oubliés.", null, "Oui", "Annuler")) return;
        _lists = AppLists.CreateDefault();
        SaveLists();
    }

    // ---------------------------------------------------------------- Fermeture

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (AutotestMode || SessionEnding) return;
        if (_session?.Phase == SessionPhase.Running)
        {
            if (!Dialogs.Confirm(this, "Quitter Mode Partiel ?",
                    "Le partiel est en cours. Le chrono continue et reprendra quand tu rouvriras Mode Partiel, mais tu n'auras plus d'alertes et la mise en veille ne sera plus bloquée.",
                    null, "Quitter quand même", "Rester")) e.Cancel = true;
        }
        else if (_session is { HasChangesToRestore: true, Simulation: false })
        {
            int choice = Dialogs.Ask(this, "Remettre ton PC comme avant ?", "Le son et la veille ont été modifiés par Mode Partiel.", null,
                                     "Remettre comme avant et quitter", "Quitter sans rien changer", "Annuler");
            if (choice == 0) RestorePc();
            else if (choice != 1) e.Cancel = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _clock.Stop();
        _monitor.Stop();
        _mini?.Close();
        ToastWindow.CloseAll();
        base.OnClosed(e);
    }
}

internal static class AppPaths
{
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ModePartiel");
    public static readonly string SettingsFile = Path.Combine(Folder, "reglages.json");
    public static readonly string SessionFile = Path.Combine(Folder, "session.json");
    public static readonly string LogFile = Path.Combine(Folder, "erreurs.log");
}
