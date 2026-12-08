using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using ModePartiel.App.Systeme;
using ModePartiel.Core;
using static ModePartiel.App.Systeme.NativeMethods;

namespace ModePartiel.App;

public sealed record AppChip(string Name, string Label, bool IsKeep);
public sealed record RunningApp(string Name, string Label);

/// <summary>Une ligne « à voir » (problème ou info de simulation), avec un bouton facultatif.</summary>
public sealed record Issue(string Text, string? ActionKey = null, string? ActionLabel = null, bool Info = false);

public partial class MainWindow : Window
{
    readonly JsonStore<StudiaSettings> _settingsStore = new(AppPaths.SettingsFile);
    readonly JsonStore<SessionState> _sessionStore = new(AppPaths.SessionFile);
    readonly ObservableCollection<Issue> _issues = [];
    readonly ObservableCollection<Issue> _endProblems = [];
    readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly DispatcherTimer _monitor = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly DispatcherTimer _homeTimer = new() { Interval = TimeSpan.FromSeconds(20) };
    readonly DispatcherTimer _closeTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    StudiaSettings _settings = new();
    SessionState? _session;
    ExamMode _mode = ExamMode.Partiel;
    int _hours = 2, _minutes;
    bool _busy, _monitorBusy, _editingPermissions, _closingAfterRestore;
    int _closeCountdown;
    AlertTracker _alerts = new();
    SaveReminder _reminder = new();
    MiniChronoWindow? _mini;
    bool _miniHiddenByUser;

    // Surveillance pendant l'épreuve
    readonly HashSet<string> _alertedApps = new(StringComparer.OrdinalIgnoreCase);
    bool _netAlerted, _chargerAlerted, _battery20Alerted, _battery10Alerted;
    int _monitorTicks;

    const int HotkeyId = 0x5354;

    internal bool AutotestMode { get; set; }
    internal bool SessionEnding { get; set; }
    internal IReadOnlyList<Issue> Issues => _issues;

    public MainWindow()
    {
        InitializeComponent();
        IssuesList.ItemsSource = _issues;
        EndProblems.ItemsSource = _endProblems;
        EndReminders.ItemsSource = new[]
        {
            "Enregistre ta copie (Ctrl + S)",
            "Exporte-la en PDF si on te le demande",
            "Vérifie la pièce jointe dans Outlook",
            "Envoie ta copie",
        };
        _issues.CollectionChanged += (_, _) => IssuesCard.Visibility = _issues.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _clock.Tick += (_, _) => ClockTick();
        _monitor.Tick += async (_, _) => await MonitorTick();
        _homeTimer.Tick += async (_, _) => { UpdateDurationTexts(); await RefreshStatusAsync(); };
        _closeTimer.Tick += (_, _) => CloseTick();
        Loaded += OnLoaded;
        StateChanged += (_, _) => Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        // Le chrono rétrécit sur les petits écrans (150 %) pour rester visible sans défiler.
        SizeChanged += (_, _) => ChronoBox.MaxHeight = Math.Clamp(ActualHeight * 0.45, 180, 340);
        try
        {
            var icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/icon-256.png"));
            Icon = icon;
            Logo.Source = WelcomeLogo.Source = EndLogo.Source = icon;
        }
        catch { /* sans icône, l'appli marche quand même */ }
    }

    // ---------------------------------------------------------------- Démarrage et reprise

    async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        FitToScreen();
        _settings = AutotestMode ? new StudiaSettings() : LoadSettings();
        _mode = _settings.LastMode;
        _session = AutotestMode ? null : _sessionStore.Load();
        UpdateSimulationBadge();

        if (_session is { Phase: SessionPhase.Running, Start: not null, End: { } end })
        {
            _mode = _session.Mode;
            if (end > DateTimeOffset.Now)
            {
                if (!_session.Simulation && _session.SleepBlocked) PowerService.BlockSleep();
                ShowRunning();
                ShowPill($"Chrono repris : fin toujours prévue à {ExamTiming.FormatClock(end.ToLocalTime())}.");
            }
            else await FinishExamAsync(timeUp: true);
            return;
        }
        if (_session is { HasChangesToRestore: true })
        {
            // Studia s'était fermé avant d'avoir tout remis : on le fait maintenant, sans bruit.
            await RestorePcAsync();
        }
        _session = null;
        TryDeleteSession();

        if (_settings.PermissionsGranted) ShowHome();
        else ShowWelcome(edit: false);
    }

    StudiaSettings LoadSettings()
    {
        var s = _settingsStore.Load();
        if (s is null)
        {
            s = new StudiaSettings();
            // Reprend ta liste d'applis de l'ancienne version (Mode Partiel), si elle existe.
            try { if (new JsonStore<AppLists>(AppPaths.OldSettingsFile).Load() is { } old) s.Lists = old; }
            catch { /* tant pis, liste par défaut */ }
        }
        s.Sanitize();
        return s;
    }

    void SaveSettings()
    {
        if (AutotestMode) return;
        try { _settingsStore.Save(_settings); }
        catch (Exception ex) { App.LogError("Enregistrement des réglages", ex); }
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

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (AutotestMode) return;
        try
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source?.AddHook(WndProc);
            // Ctrl + Alt + M : afficher ou cacher le mini-chrono, depuis n'importe quelle appli.
            RegisterHotKey(source!.Handle, HotkeyId, 0x0001 | 0x0002 | 0x4000, 0x4D);
        }
        catch (Exception ex) { App.LogError("Raccourci clavier", ex); }
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0312 && wParam.ToInt32() == HotkeyId && _session?.Phase == SessionPhase.Running)
        {
            ToggleMini_Click(this, new RoutedEventArgs());
            handled = true;
        }
        return IntPtr.Zero;
    }

    // ---------------------------------------------------------------- Navigation

    void ShowScreen(FrameworkElement screen)
    {
        foreach (var s in new FrameworkElement[] { ScreenWelcome, ScreenHome, ScreenLaunching, ScreenRun, ScreenEnd, ScreenSettings })
            s.Visibility = s == screen ? Visibility.Visible : Visibility.Collapsed;
        (screen as ScrollViewer)?.ScrollToTop();
        bool examOn = _session?.Phase == SessionPhase.Running || screen == ScreenLaunching;
        SettingsButton.IsEnabled = !examOn && screen != ScreenWelcome;
        if (screen == ScreenHome) _homeTimer.Start(); else _homeTimer.Stop();
        SpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, screen == ScreenLaunching
            ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever }
            : null);
    }

    internal void ShowWelcome(bool edit)
    {
        _editingPermissions = edit;
        var p = _settings.Permissions;
        PermCloseApps.IsChecked = p.CloseApps;
        PermBluetooth.IsChecked = p.Bluetooth;
        PermNotifications.IsChecked = p.Notifications;
        PermSound.IsChecked = p.Sound;
        PermSleep.IsChecked = p.Sleep;
        PermOpenApps.IsChecked = p.OpenApps;
        WelcomeTitle.Text = edit ? "Autorisations" : "Bienvenue sur Studia";
        WelcomeText.Text = edit
            ? "Choisis ce que Studia peut faire tout seul quand tu lances un partiel."
            : "Un clic, et ton PC se prépare tout seul pour ton partiel. Pour ça, Studia a besoin de ton accord, une seule fois.";
        GrantButton.Content = edit ? "Enregistrer" : "J'autorise";
        ShowScreen(ScreenWelcome);
    }

    async void Grant_Click(object sender, RoutedEventArgs e) => await GrantAsync();

    internal async Task GrantAsync()
    {
        var p = _settings.Permissions;
        p.CloseApps = PermCloseApps.IsChecked == true;
        p.Bluetooth = PermBluetooth.IsChecked == true;
        p.Notifications = PermNotifications.IsChecked == true;
        p.Sound = PermSound.IsChecked == true;
        p.Sleep = PermSleep.IsChecked == true;
        p.OpenApps = PermOpenApps.IsChecked == true;
        _settings.PermissionsGranted = true;
        SaveSettings();
        if (p.Bluetooth && !AutotestMode)
        {
            // Demande à Windows le droit de piloter le Bluetooth maintenant, pas pendant le partiel.
            try { await BluetoothService.RequestAccessAsync(); }
            catch (Exception ex) { App.LogError("Autorisation Bluetooth", ex); }
        }
        if (_editingPermissions) ShowSettings(); else ShowHome();
    }

    internal void ShowHome()
    {
        ShowScreen(ScreenHome);
        TabPartiel.IsChecked = _mode == ExamMode.Partiel;
        TabEval.IsChecked = _mode == ExamMode.Eval;
        ApplyMode();
        _ = RefreshStatusAsync();
    }

    internal void ShowSettings()
    {
        SimulationBox.IsChecked = _settings.Simulation;
        ReminderBox.IsChecked = _settings.SaveReminder;
        ShowScreen(ScreenSettings);
        RefreshSettingsLists();
        _ = RefreshRunningAppsAsync();
    }

    void OpenSettings_Click(object sender, RoutedEventArgs e) => ShowSettings();
    void CloseSettings_Click(object sender, RoutedEventArgs e) { SettingsMessage.Text = ""; ShowHome(); }
    void EditPermissions_Click(object sender, RoutedEventArgs e) => ShowWelcome(edit: true);
    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ---------------------------------------------------------------- Accueil

    int? BaseMinutes => ExamTiming.BaseMinutes(_hours, _minutes);

    void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _mode = TabEval.IsChecked == true ? ExamMode.Eval : ExamMode.Partiel;
        _settings.LastMode = _mode;
        SaveSettings();
        ApplyMode();
    }

    internal void SelectMode(ExamMode mode)
    {
        _mode = mode;
        TabPartiel.IsChecked = mode == ExamMode.Partiel;
        TabEval.IsChecked = mode == ExamMode.Eval;
        ApplyMode();
    }

    void ApplyMode()
    {
        int m = _settings.MinutesFor(_mode);
        _hours = m / 60;
        _minutes = m % 60 / 5 * 5;
        TiersBox.IsChecked = _settings.TiersTemps;
        StartButton.Content = _mode == ExamMode.Eval ? "Lancer l'éval" : "Lancer le partiel";
        ModeNote.Text = _mode == ExamMode.Eval
            ? "Éval : chrono, son et notifications coupés. Tes applis restent ouvertes."
            : "Partiel : Studia ferme les applis inutiles, coupe tout ce qui dérange et ouvre Outlook et ONLYOFFICE.";
        UpdateDurationTexts();
    }

    internal void UpdateDurationTexts()
    {
        HoursText.Text = $"{_hours} h";
        MinutesText.Text = $"{_minutes:00}";
        if (BaseMinutes is not int b)
        {
            TotalText.Text = "Choisis une durée.";
            StartButton.IsEnabled = false;
            return;
        }
        int total = ExamTiming.TotalMinutes(b, TiersBox.IsChecked == true);
        string end = ExamTiming.FormatClock(ExamTiming.EndTime(DateTimeOffset.Now, total));
        TotalText.Text = TiersBox.IsChecked == true
            ? $"Avec tiers-temps : {ExamTiming.FormatDuration(total)} · fin à {end}"
            : $"Fin à {end}";
        StartButton.IsEnabled = !_busy;
    }

    internal string TotalTextValue => TotalText.Text;

    void StoreDuration()
    {
        if (BaseMinutes is not int b) return;
        if (_mode == ExamMode.Eval) _settings.EvalMinutes = b; else _settings.PartielMinutes = b;
        _settings.TiersTemps = TiersBox.IsChecked == true;
        UpdateDurationTexts();
    }

    void HoursMinus_Click(object s, RoutedEventArgs e) { _hours = Math.Max(0, _hours - 1); StoreDuration(); }
    void HoursPlus_Click(object s, RoutedEventArgs e) { _hours = Math.Min(ExamTiming.MaxHours, _hours + 1); StoreDuration(); }
    void MinutesMinus_Click(object s, RoutedEventArgs e) { _minutes = _minutes == 0 ? 55 : _minutes - 5; StoreDuration(); }
    void MinutesPlus_Click(object s, RoutedEventArgs e) { _minutes = _minutes == 55 ? 0 : _minutes + 5; StoreDuration(); }
    void Tiers_Click(object s, RoutedEventArgs e) { StoreDuration(); SaveSettings(); }

    /// <summary>Petits voyants de l'accueil : internet, chargeur, Windows Update, disque.</summary>
    internal async Task RefreshStatusAsync()
    {
        var problems = new List<string>();
        void Dot(Ellipse dot, bool? ok) => dot.Fill = Ui.Brush(ok switch { true => "MintBrush", false => "RoseBrush", _ => "FaintTextBrush" });
        try
        {
            bool wifi = NetworkService.WifiConnected();
            bool internet = await NetworkService.InternetWorks();
            Dot(WifiDot, internet);
            WifiText.Text = internet ? (wifi ? "Wi-Fi" : "Internet") : "Pas d'internet";
            if (!internet) problems.Add(wifi ? "Le Wi-Fi est connecté mais internet ne marche pas." : "Connecte-toi au Wi-Fi.");
        }
        catch (Exception ex) { Dot(WifiDot, null); App.LogError("État internet", ex); }

        try
        {
            var p = PowerService.Read();
            if (!p.HasBattery) { Dot(PowerDot, true); PowerText.Text = "Secteur"; }
            else
            {
                bool charging = p.OnCharger == true;
                string pct = p.Percent is int v ? $" {v} %" : "";
                PowerText.Text = (charging ? "En charge" : "Batterie") + pct;
                bool low = p.Percent is int v2 && v2 < 30;
                Dot(PowerDot, charging || !low ? (charging ? true : null) : false);
                if (!charging) problems.Add("Branche ton chargeur.");
            }
        }
        catch (Exception ex) { Dot(PowerDot, null); App.LogError("État batterie", ex); }

        try
        {
            bool reboot = await Task.Run(WindowsUpdateService.RebootPending);
            double disk = await Task.Run(DiskService.FreeGigabytes);
            Dot(UpdateDot, !reboot && disk >= 1);
            UpdateText.Text = reboot ? "Redémarrage en attente" : disk < 1 ? "Disque presque plein" : "Windows à jour";
            if (reboot) problems.Add("Windows attend un redémarrage : redémarre le PC AVANT le partiel.");
            if (disk < 1) problems.Add($"Il ne reste que {disk:0.#} Go sur le disque.");
        }
        catch (Exception ex) { Dot(UpdateDot, null); App.LogError("État Windows Update", ex); }

        StatusDetail.Text = string.Join("  ·  ", problems);
        StatusDetail.Visibility = problems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- Lancement automatique

    async void Start_Click(object sender, RoutedEventArgs e) => await LaunchAsync();

    internal async Task LaunchAsync()
    {
        if (_busy || BaseMinutes is not int baseMinutes) return;
        _busy = true;
        StoreDuration();
        SaveSettings();
        bool sim = _settings.Simulation;
        _issues.Clear();
        _session = new SessionState
        {
            Mode = _mode, Subject = SubjectBox.Text.Trim(), BaseMinutes = baseMinutes,
            TiersTemps = TiersBox.IsChecked == true, Simulation = sim, Phase = SessionPhase.Prepared,
        };
        SaveSession();
        LaunchTitle.Text = _mode == ExamMode.Eval ? "On prépare ton éval…" : "On prépare ton PC…";
        ShowScreen(ScreenLaunching);
        var started = DateTime.UtcNow;

        foreach (var step in LaunchPlan.For(_mode, _settings.Permissions))
        {
            try { await RunStepAsync(step, sim); }
            catch (Exception ex)
            {
                App.LogError("Lancement : " + step, ex);
                _issues.Add(new Issue($"Une étape n'a pas marché ({StepName(step)}) : {ex.Message}"));
            }
        }
        if (sim) _issues.Insert(0, new Issue("Simulation : rien n'a été fermé ni modifié sur ton PC.", Info: true));

        // Laisse le temps de voir l'écran de préparation, sans le faire durer.
        var shown = DateTime.UtcNow - started;
        if (!AutotestMode && shown < TimeSpan.FromSeconds(1.5)) await Task.Delay(TimeSpan.FromSeconds(1.5) - shown);
        _busy = false;
        StartExam(baseMinutes);
    }

    static string StepName(LaunchStep s) => s switch
    {
        LaunchStep.CloseApps => "fermeture des applis",
        LaunchStep.Sound => "son",
        LaunchStep.Sleep => "mise en veille",
        LaunchStep.Notifications => "Ne pas déranger",
        LaunchStep.Bluetooth => "Bluetooth",
        LaunchStep.OpenOutlook => "Outlook",
        _ => "ONLYOFFICE",
    };

    async Task RunStepAsync(LaunchStep step, bool sim)
    {
        var s = _session!;
        switch (step)
        {
            case LaunchStep.CloseApps:
                LaunchStepText.Text = "Fermeture des applis…";
                if (sim)
                {
                    var preview = await Task.Run(() =>
                    {
                        var windows = AppScanner.VisibleWindows();
                        return ClosePlanner.PlanWindows(windows, _settings.Lists, Environment.ProcessId)
                            .Concat(ClosePlanner.PlanBackground(AppScanner.Processes(), AppScanner.VisibleWindows(includeOwned: true),
                                                                _settings.Lists, Environment.ProcessId, AppScanner.CurrentSessionId))
                            .Select(t => t.FriendlyName).Distinct().ToList();
                    });
                    _issues.Add(new Issue(preview.Count == 0 ? "Simulation : aucune appli à fermer."
                        : $"Simulation : Studia aurait fermé {string.Join(", ", preview.Take(8))}{(preview.Count > 8 ? "…" : "")}.", Info: true));
                    return;
                }
                var report = await Task.Run(() => AppCloser.Close(_settings.Lists));
                foreach (var still in report.StillOpen.Distinct())
                    _issues.Add(new Issue($"« {Short(still)} » est resté ouvert : il a sûrement un travail non enregistré. Enregistre, puis ferme-le."));
                foreach (var err in report.Errors) _issues.Add(new Issue(err));
                break;

            case LaunchStep.Sound:
                LaunchStepText.Text = "Son coupé…";
                if (sim) return;
                bool before = AudioService.IsMuted();
                s.OriginalMuted ??= before;
                SaveSession();
                AudioService.SetMute(true);
                if (!AudioService.IsMuted()) _issues.Add(new Issue("Le son n'a pas pu être coupé : coupe-le toi-même."));
                break;

            case LaunchStep.Sleep:
                if (sim) return;
                if (PowerService.BlockSleep()) { s.SleepBlocked = true; SaveSession(); }
                else _issues.Add(new Issue("Windows a refusé de bloquer la mise en veille : touche la souris de temps en temps."));
                break;

            case LaunchStep.Notifications:
                LaunchStepText.Text = "Ne pas déranger…";
                if (sim) return;
                int? current = FocusService.Read();
                if (current is int c && c != FocusService.Off) return; // déjà activé par toi
                s.OriginalDndProfile = current ?? FocusService.Off;
                SaveSession();
                bool dnd = await Task.Run(() => FocusService.Set(FocusService.On));
                if (!dnd) _issues.Add(new Issue("Windows n'a pas laissé Studia activer « Ne pas déranger ».", "open-dnd", "Ouvrir le réglage"));
                break;

            case LaunchStep.Bluetooth:
                LaunchStepText.Text = "Bluetooth coupé…";
                var (on, present) = await BluetoothService.ReadAsync();
                if (!present || !on) return;
                if (sim) { _issues.Add(new Issue("Simulation : le Bluetooth est allumé, Studia l'aurait coupé.", Info: true)); return; }
                s.OriginalBluetoothOn = true;
                SaveSession();
                if (!await BluetoothService.SetAsync(false))
                    _issues.Add(new Issue("Le Bluetooth n'a pas pu être coupé.", "open-bluetooth", "Ouvrir le réglage"));
                break;

            case LaunchStep.OpenOutlook:
                LaunchStepText.Text = "Ouverture d'Outlook…";
                OpenApp("Outlook", AppLauncher.OutlookProcesses, AppLauncher.FindOutlook(), sim);
                break;

            case LaunchStep.OpenOnlyoffice:
                LaunchStepText.Text = "Ouverture d'ONLYOFFICE…";
                OpenApp("ONLYOFFICE", AppLauncher.OnlyofficeProcesses, AppLauncher.FindOnlyoffice(), sim);
                break;
        }
    }

    static string Short(string label) => label.Length <= 60 ? label : label[..57] + "…";

    void OpenApp(string name, string[] processes, AppLauncher.Found? found, bool sim)
    {
        if (AppScanner.IsRunning(processes)) return;
        if (found is null) { _issues.Add(new Issue($"{name} est introuvable sur ce PC : ouvre-le depuis le menu Démarrer.")); return; }
        if (sim) { _issues.Add(new Issue($"Simulation : {found.Name} aurait été ouvert.", Info: true)); return; }
        try { AppLauncher.Start(found); }
        catch (Exception ex) { _issues.Add(new Issue($"{name} n'a pas pu s'ouvrir ({ex.Message}) : ouvre-le toi-même.")); }
    }

    void IssueAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        try
        {
            switch (key)
            {
                case "open-dnd": SettingsPages.Open(SettingsPages.Notifications); break;
                case "open-bluetooth": SettingsPages.Open(SettingsPages.Bluetooth); break;
            }
        }
        catch (Exception ex) { Dialogs.Info(this, "Action impossible", "Ça n'a pas marché : " + ex.Message); }
    }

    internal void StartExam(int baseMinutes)
    {
        var s = _session ??= new SessionState { Mode = _mode, Simulation = _settings.Simulation };
        var now = DateTimeOffset.Now;
        s.BaseMinutes = baseMinutes;
        s.TotalMinutes = ExamTiming.TotalMinutes(baseMinutes, s.TiersTemps);
        s.Start = now;
        s.End = ExamTiming.EndTime(now, s.TotalMinutes);
        s.Phase = SessionPhase.Running;
        if (!s.Simulation && !AutotestMode)
        {
            try { AutoStartService.Add(); s.AutoStartAdded = true; }
            catch (Exception ex) { App.LogError("Relance automatique", ex); }
        }
        SaveSession();
        _miniHiddenByUser = false;
        ShowRunning();
    }

    void SaveSession()
    {
        if (_session is null || AutotestMode) return;
        try { _sessionStore.Save(_session); }
        catch (Exception ex) { App.LogError("Enregistrement de la session", ex); }
    }

    void TryDeleteSession()
    {
        if (AutotestMode) return;
        try { _sessionStore.Delete(); } catch (Exception ex) { App.LogError("Suppression de la session", ex); }
    }

    // ---------------------------------------------------------------- Chrono

    internal void ShowRunning()
    {
        if (_session?.Start is not { } start || _session.End is not { } end) return;
        ShowScreen(ScreenRun);
        string what = _session.Mode == ExamMode.Eval ? "Éval" : "Partiel";
        RunTitle.Text = string.IsNullOrWhiteSpace(_session.Subject) ? what : $"{what} · {_session.Subject}";
        RunEndText.Text = $"fin à {ExamTiming.FormatClock(end.ToLocalTime())}";
        AlertPill.Visibility = Visibility.Collapsed;
        _alerts = new AlertTracker();
        _alerts.Check(Countdown.Remaining(end, DateTimeOffset.Now)); // pas d'alerte pour un seuil déjà passé
        _reminder = new SaveReminder();
        _reminder.Skip(start, DateTimeOffset.Now);
        ResetMonitorFlags();
        UpdateSimulationBadge();
        ClockTick();
        _clock.Start();
        _monitor.Start();
        if (!_miniHiddenByUser) ShowMini();
    }

    internal string ChronoValue => ChronoText.Text;

    void ClockTick()
    {
        if (_session?.End is not { } end || _session.Start is not { } start || _session.Phase != SessionPhase.Running) return;
        var now = DateTimeOffset.Now;
        var remaining = Countdown.Remaining(end, now);
        var level = Countdown.Level(remaining);
        string text = Countdown.Format(remaining);
        ChronoText.Text = text;
        RunRing.Value = 1 - Countdown.Progress(start, end, now);
        RunRing.Stroke = Ui.Brush(Ui.LevelBrush(level));
        _mini?.Update(text, level);

        // Alertes 100 % visuelles : jamais de son.
        if (_alerts.Check(remaining) is int minutes)
        {
            string tip = minutes == 5 ? "Enregistre ta copie maintenant (Ctrl + S)." : "Pense à enregistrer régulièrement.";
            ShowPill($"Plus que {minutes} minutes. {tip}");
            _mini?.Hint($"Plus que {minutes} min");
            if (!AutotestMode) ToastWindow.Show($"Plus que {minutes} minutes", tip);
        }
        else if (_settings.SaveReminder && _reminder.Check(start, end, now))
        {
            ShowPill("Pense à enregistrer ta copie (Ctrl + S).");
            _mini?.Hint("Pense à enregistrer (Ctrl + S)");
        }

        if (remaining == TimeSpan.Zero) _ = FinishExamAsync(timeUp: true);
    }

    internal void ShowPill(string text)
    {
        AlertText.Text = $"{text}  ·  {DateTime.Now:HH:mm}";
        AlertPill.Visibility = Visibility.Visible;
    }

    void ResetMonitorFlags()
    {
        _alertedApps.Clear();
        _netAlerted = _chargerAlerted = _battery20Alerted = _battery10Alerted = false;
        _monitorTicks = 0;
    }

    async Task MonitorTick()
    {
        if (_monitorBusy || _session is not { Phase: SessionPhase.Running } s) return;
        _monitorBusy = true;
        try
        {
            if (s.Mode == ExamMode.Partiel)
            {
                var (windows, processes) = await Task.Run(() => (AppScanner.VisibleWindows(), AppScanner.Processes()));
                var forbidden = ClosePlanner.ForbiddenRunning(processes, windows, _settings.Lists, Environment.ProcessId, AppScanner.CurrentSessionId);
                foreach (var app in forbidden.Where(a => !_alertedApps.Contains(a)))
                    Alert($"{app} s'est rouvert", "Ferme-le si tu n'en as pas besoin pendant l'épreuve.");
                _alertedApps.Clear();
                _alertedApps.UnionWith(forbidden);
            }

            bool wifi = NetworkService.WifiConnected();
            bool internet = true;
            if (!wifi || _netAlerted || _monitorTicks % 12 == 0) internet = wifi && await NetworkService.InternetWorks();
            if ((!wifi || !internet) && !_netAlerted)
            {
                _netAlerted = true;
                Alert(wifi ? "Plus d'accès à internet" : "Le Wi-Fi est coupé", "Tu en auras besoin pour envoyer ta copie. Continue à composer en attendant.");
            }
            else if (wifi && internet && _netAlerted)
            {
                _netAlerted = false;
                Alert("Connexion revenue", "Le Wi-Fi et internet marchent de nouveau.", ok: true);
            }

            var power = PowerService.Read();
            if (power.HasBattery)
            {
                if (power.OnCharger == false && !_chargerAlerted) { _chargerAlerted = true; Alert("Chargeur débranché", "Rebranche ton chargeur."); }
                if (power.OnCharger == true) _chargerAlerted = false;
                if (power.OnCharger != true && power.Percent is int pct)
                {
                    if (pct <= 10 && !_battery10Alerted) { _battery10Alerted = _battery20Alerted = true; Alert($"Batterie très faible ({pct} %)", "Branche ton chargeur et enregistre ta copie."); }
                    else if (pct <= 20 && !_battery20Alerted) { _battery20Alerted = true; Alert($"Batterie faible ({pct} %)", "Branche ton chargeur."); }
                }
            }
            _monitorTicks++;
        }
        catch (Exception ex) { App.LogError("Surveillance", ex); }
        finally { _monitorBusy = false; }
    }

    /// <summary>Petite alerte silencieuse (dans Studia et en bas à droite de l'écran).</summary>
    void Alert(string title, string text, bool ok = false)
    {
        ShowPill($"{title} : {text}");
        if (!AutotestMode) ToastWindow.Show(title, text, ok);
    }

    void ShowMini()
    {
        if (_mini is null)
        {
            _mini = new MiniChronoWindow();
            _mini.OpenMainRequested += (_, _) => BringToFront();
            _mini.Closed += (_, _) => { _mini = null; MiniButtonText.Text = "Mini-chrono"; };
            _mini.HideRequested += (_, _) => { _miniHiddenByUser = true; _mini?.Close(); };
        }
        MiniButtonText.Text = "Cacher le mini-chrono";
        if (!AutotestMode) _mini.Show();
    }

    void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        // Windows ne laisse pas toujours une appli passer devant : on passe brièvement au premier plan.
        Topmost = true;
        Activate();
        Topmost = false;
    }

    void ToggleMini_Click(object sender, RoutedEventArgs e)
    {
        if (_mini is not null) { _miniHiddenByUser = true; _mini.Close(); }
        else { _miniHiddenByUser = false; ShowMini(); ClockTick(); }
    }

    async void Stop_Click(object sender, RoutedEventArgs e)
    {
        string what = _session?.Mode == ExamMode.Eval ? "l'éval" : "le partiel";
        if (!Dialogs.Confirm(this, $"Fin {(_session?.Mode == ExamMode.Eval ? "de l'éval" : "du partiel")} ?",
                $"Le chrono s'arrête et ton PC revient comme avant.", "Oui, c'est fini", $"Non, je continue {what}")) return;
        await FinishExamAsync(timeUp: false);
    }

    // ---------------------------------------------------------------- Fin

    internal async Task FinishExamAsync(bool timeUp)
    {
        if (_session is null || _session.Phase == SessionPhase.Finished) return;
        _clock.Stop();
        _monitor.Stop();
        _session.Phase = SessionPhase.Finished;
        SaveSession();
        bool eval = _session.Mode == ExamMode.Eval;
        _mini?.Close();
        ToastWindow.CloseAll();

        var problems = await RestorePcAsync();
        _endProblems.Clear();
        foreach (var p in problems) _endProblems.Add(p);

        EndTitle.Text = eval ? "Fin de l'éval" : "Fin du partiel";
        EndText.Text = problems.Count == 0 ? "Ton PC est revenu comme avant." : "Ton PC est presque revenu comme avant :";
        ShowScreen(ScreenEnd);
        BringToFront();
        if (!AutotestMode)
        {
            _closeCountdown = 60;
            CloseCountdownText.Text = $"Studia se ferme tout seul dans {_closeCountdown} s.";
            _closeTimer.Start();
        }
    }

    void CloseTick()
    {
        _closeCountdown--;
        CloseCountdownText.Text = $"Studia se ferme tout seul dans {_closeCountdown} s.";
        if (_closeCountdown <= 0) { _closeTimer.Stop(); Close(); }
    }

    void CloseNow_Click(object sender, RoutedEventArgs e) { _closeTimer.Stop(); Close(); }

    void Stay_Click(object sender, RoutedEventArgs e)
    {
        _closeTimer.Stop();
        CloseCountdownText.Text = "";
        _session = null;
        ShowHome();
    }

    /// <summary>
    /// Remet son, veille, Ne pas déranger, Bluetooth et relance automatique comme avant, sans notification.
    /// Chaque étape est indépendante. Renvoie seulement ce qui n'a pas pu être remis.
    /// </summary>
    internal async Task<List<Issue>> RestorePcAsync()
    {
        var problems = new List<Issue>();
        var s = _session;
        if (s is null) return problems;
        if (s.OriginalMuted is bool wasMuted)
        {
            try { AudioService.SetMute(wasMuted); s.OriginalMuted = null; }
            catch (Exception ex) { problems.Add(new Issue($"Le son n'a pas pu être remis ({ex.Message}) : remets-le toi-même.")); }
        }
        if (s.SleepBlocked) { PowerService.AllowSleep(); s.SleepBlocked = false; }
        if (s.OriginalDndProfile is int profile)
        {
            try
            {
                if (await Task.Run(() => FocusService.Set(profile))) s.OriginalDndProfile = null;
                else problems.Add(new Issue("Désactive « Ne pas déranger » toi-même.", "open-dnd", "Ouvrir le réglage"));
            }
            catch (Exception ex) { problems.Add(new Issue($"Ne pas déranger : {ex.Message}", "open-dnd", "Ouvrir le réglage")); }
        }
        if (s.OriginalBluetoothOn == true)
        {
            try
            {
                if (await BluetoothService.SetAsync(true)) s.OriginalBluetoothOn = null;
                else problems.Add(new Issue("Rallume le Bluetooth toi-même si tu en as besoin.", "open-bluetooth", "Ouvrir le réglage"));
            }
            catch (Exception ex) { problems.Add(new Issue($"Bluetooth : {ex.Message}", "open-bluetooth", "Ouvrir le réglage")); }
        }
        if (s.AutoStartAdded)
        {
            try { AutoStartService.Remove(); s.AutoStartAdded = false; }
            catch (Exception ex) { App.LogError("Relance automatique", ex); }
        }
        // Les points non remis ne bloquent pas : on n'insistera pas au prochain lancement.
        s.OriginalDndProfile = null;
        s.OriginalBluetoothOn = null;
        TryDeleteSession();
        UpdateSimulationBadge();
        return problems;
    }

    // ---------------------------------------------------------------- Réglages

    void UpdateSimulationBadge() =>
        SimBadge.Visibility = (_session?.Simulation ?? _settings.Simulation) ? Visibility.Visible : Visibility.Collapsed;

    internal void SetSimulation(bool on)
    {
        _settings.Simulation = on;
        SaveSettings();
        UpdateSimulationBadge();
    }

    void Simulation_Click(object s, RoutedEventArgs e) => SetSimulation(SimulationBox.IsChecked == true);
    void Reminder_Click(object s, RoutedEventArgs e) { _settings.SaveReminder = ReminderBox.IsChecked == true; SaveSettings(); }

    void RefreshSettingsLists()
    {
        var lists = _settings.Lists;
        ToCloseList.ItemsSource = lists.ToClose.OrderBy(n => AppCatalog.FriendlyName(n)).Select(n => new AppChip(n, ChipLabel(n), false)).ToList();
        KeepList.ItemsSource = lists.Keep.OrderBy(n => AppCatalog.FriendlyName(n)).Select(n => new AppChip(n, ChipLabel(n), true)).ToList();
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
        var lists = _settings.Lists;
        var (target, other) = keep ? (lists.Keep, lists.ToClose) : (lists.ToClose, lists.Keep);
        other.RemoveAll(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        if (!AppCatalog.Contains(target, name)) target.Add(name);
        SaveLists();
        SettingsMessage.Text = "";
    }

    void SaveLists()
    {
        _settings.Lists.Sanitize();
        SaveSettings();
        RefreshSettingsLists();
    }

    void AddClose_Click(object sender, RoutedEventArgs e) { AddEntry(AddCloseBox.Text, keep: false); AddCloseBox.Clear(); }
    void AddKeep_Click(object sender, RoutedEventArgs e) { AddEntry(AddKeepBox.Text, keep: true); AddKeepBox.Clear(); }
    void RunningToClose_Click(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string n }) AddEntry(n, keep: false); }
    void RunningToKeep_Click(object sender, RoutedEventArgs e) { if (sender is Button { Tag: string n }) AddEntry(n, keep: true); }

    void RemoveChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AppChip chip }) return;
        (chip.IsKeep ? _settings.Lists.Keep : _settings.Lists.ToClose).RemoveAll(n => string.Equals(n, chip.Name, StringComparison.OrdinalIgnoreCase));
        SaveLists();
    }

    void ResetLists_Click(object sender, RoutedEventArgs e)
    {
        if (!Dialogs.Confirm(this, "Revenir à la liste par défaut ?", "Tes ajouts et retraits seront oubliés.", "Oui", "Annuler")) return;
        _settings.Lists = AppLists.CreateDefault();
        SaveLists();
    }

    // ---------------------------------------------------------------- Fermeture

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (AutotestMode || SessionEnding || _closingAfterRestore) return;
        if (_busy) { e.Cancel = true; return; } // préparation en cours : quelques secondes
        if (_session?.Phase == SessionPhase.Running)
        {
            if (!Dialogs.Confirm(this, "Quitter Studia ?",
                    "Le chrono continue et reprendra quand tu rouvriras Studia, mais ton PC reste en mode partiel jusque-là.",
                    "Quitter quand même", "Rester")) e.Cancel = true;
        }
        else if (_session is { HasChangesToRestore: true })
        {
            // Remettre le PC comme avant, puis fermer.
            e.Cancel = true;
            _ = RestoreThenCloseAsync();
        }
    }

    async Task RestoreThenCloseAsync()
    {
        await RestorePcAsync();
        _closingAfterRestore = true;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        _clock.Stop();
        _monitor.Stop();
        _closeTimer.Stop();
        _mini?.Close();
        ToastWindow.CloseAll();
        try { UnregisterHotKey(new WindowInteropHelper(this).Handle, HotkeyId); } catch { }
        base.OnClosed(e);
    }
}

internal static class AppPaths
{
    static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    public static readonly string Folder = System.IO.Path.Combine(Local, "Studia");
    public static readonly string SettingsFile = System.IO.Path.Combine(Folder, "reglages.json");
    public static readonly string SessionFile = System.IO.Path.Combine(Folder, "session.json");
    public static readonly string LogFile = System.IO.Path.Combine(Folder, "erreurs.log");
    public static readonly string OldSettingsFile = System.IO.Path.Combine(Local, "ModePartiel", "reglages.json");
}
