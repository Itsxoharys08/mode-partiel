using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using ModePartiel.Core;

namespace ModePartiel.App;

internal static class Ui
{
    public static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);
    public static Style Style(string key) => (Style)Application.Current.FindResource(key);

    public static TextBlock Text(string text, double size = 16, bool bold = false, string brush = "TextBrush") => new()
    {
        Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Foreground = Brush(brush),
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
    };

    /// <summary>Couleur du chrono selon le temps restant (jamais de son).</summary>
    public static string LevelBrush(TimeLevel level) => level switch
    {
        TimeLevel.Under30 => "SkyBrush",
        TimeLevel.Under10 => "PeachBrush",
        TimeLevel.Under5 or TimeLevel.Over => "RoseBrush",
        _ => "AccentBrush",
    };

    /// <summary>Fenêtre sans bordure Windows, coins arrondis, fond sombre.</summary>
    public static Border Frame(UIElement child, double radius = 22) => new()
    {
        CornerRadius = new CornerRadius(radius),
        Background = Brush("CardBrush"),
        BorderBrush = Brush("CardBorderBrush"),
        BorderThickness = new Thickness(1),
        Child = child,
        Margin = new Thickness(14),
        Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Opacity = 0.6, Color = Color.FromRgb(0x05, 0x02, 0x0C) },
    };

    public static void Borderless(Window w)
    {
        w.WindowStyle = WindowStyle.None;
        w.AllowsTransparency = true;
        w.Background = Brushes.Transparent;
        w.ResizeMode = ResizeMode.NoResize;
        w.FontFamily = new FontFamily("Segoe UI");
    }
}

/// <summary>Questions oui / non aux couleurs de Studia.</summary>
internal static class Dialogs
{
    public static bool Confirm(Window owner, string title, string message, string yes, string no) => Ask(owner, title, message, yes, no) == 0;

    public static void Info(Window owner, string title, string message) => Ask(owner, title, message, "OK");

    /// <summary>Renvoie l'index du bouton choisi (le premier est le bouton principal), -1 si fermé.</summary>
    public static int Ask(Window owner, string title, string message, params string[] buttons)
    {
        int result = -1;
        var win = new Window
        {
            Title = "Studia",
            Width = 500,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ShowInTaskbar = false,
            Topmost = owner.Topmost,
        };
        Ui.Borderless(win);
        if (owner.IsVisible) win.Owner = owner;
        win.Width = Math.Min(500, SystemParameters.WorkArea.Width - 40);

        var panel = new StackPanel { Margin = new Thickness(28, 24, 28, 22) };
        panel.Children.Add(Ui.Text(title, 22, bold: true));
        var msg = Ui.Text(message, 16, brush: "SubtleTextBrush");
        msg.Margin = new Thickness(0, 10, 0, 0);
        panel.Children.Add(msg);

        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        for (int i = buttons.Length - 1; i >= 0; i--)
        {
            int index = i;
            var b = new Button
            {
                Content = buttons[i], Style = Ui.Style(i == 0 ? "PrimaryButton" : "GhostButton"),
                Margin = new Thickness(10, 6, 0, 0), IsDefault = i == 0, IsCancel = i == buttons.Length - 1 && buttons.Length > 1,
                MinHeight = 48, FontSize = 16, Padding = new Thickness(22, 10, 22, 10),
            };
            b.Click += (_, _) => { result = index; win.Close(); };
            row.Children.Add(b);
        }
        panel.Children.Add(row);
        win.Content = Ui.Frame(panel);
        win.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { win.DragMove(); } catch { } };
        win.ShowDialog();
        return result;
    }
}

/// <summary>Petit chrono déplaçable, toujours au premier plan, qui ne vole jamais le clavier.</summary>
internal sealed class MiniChronoWindow : Window
{
    readonly TextBlock _time = new() { FontSize = 28, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _hint = new() { FontSize = 13, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 220 };
    readonly Ellipse _dot = new() { Width = 10, Height = 10, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly DispatcherTimer _hintTimer = new() { Interval = TimeSpan.FromSeconds(12) };
    public event EventHandler? OpenMainRequested;
    public event EventHandler? HideRequested;

    public MiniChronoWindow()
    {
        Title = "Studia – mini-chrono";
        Ui.Borderless(this);
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        _time.Foreground = Ui.Brush("TextBrush");
        _hint.Foreground = Ui.Brush("PeachBrush");
        _hintTimer.Tick += (_, _) => { _hintTimer.Stop(); _hint.Visibility = Visibility.Collapsed; };

        Button Icon(string glyph, string tip)
        {
            var b = new Button { Content = glyph, Style = Ui.Style("IconButton"), Width = 32, Height = 32, FontSize = 12, ToolTip = tip, Margin = new Thickness(4, 0, 0, 0) };
            return b;
        }
        var open = Icon("", "Ouvrir Studia");
        open.Click += (_, _) => OpenMainRequested?.Invoke(this, EventArgs.Empty);
        var hide = Icon("", "Masquer (Ctrl + Alt + M pour le remettre)");
        hide.Click += (_, _) => HideRequested?.Invoke(this, EventArgs.Empty);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_dot);
        row.Children.Add(_time);
        row.Children.Add(new Border { Width = 10 });
        row.Children.Add(open);
        row.Children.Add(hide);
        var stack = new StackPanel();
        stack.Children.Add(row);
        stack.Children.Add(_hint);

        var frame = Ui.Frame(stack, 18);
        frame.Padding = new Thickness(16, 8, 8, 8);
        frame.Cursor = Cursors.SizeAll;
        frame.ToolTip = "Fais-le glisser où tu veux";
        Content = frame;
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } } };
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 10;
            Top = area.Top + 10;
        };
    }

    public void Update(string time, TimeLevel level)
    {
        _time.Text = time;
        _dot.Fill = Ui.Brush(Ui.LevelBrush(level));
    }

    /// <summary>Petit texte sous le chrono pendant quelques secondes (ex. rappel d'enregistrer).</summary>
    public void Hint(string text)
    {
        _hint.Text = text;
        _hint.Visibility = Visibility.Visible;
        _hintTimer.Stop();
        _hintTimer.Start();
    }
}

/// <summary>Petite alerte silencieuse en bas à droite, qui ne vole pas le clavier et disparaît seule.</summary>
internal sealed class ToastWindow : Window
{
    static readonly List<ToastWindow> Open = [];

    public static void Show(string title, string text, bool ok = false)
    {
        try
        {
            var t = new ToastWindow(title, text, ok);
            Open.Add(t);
            t.Closed += (_, _) => Open.Remove(t);
            t.Show();
        }
        catch (Exception ex) { App.LogError("Alerte", ex); }
    }

    public static void CloseAll() { foreach (var t in Open.ToList()) t.Close(); }

    ToastWindow(string title, string text, bool ok)
    {
        Ui.Borderless(this);
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Width = 380;
        SizeToContent = SizeToContent.Height;

        var stack = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = Ui.Brush(ok ? "MintBrush" : "PeachBrush"), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(Ui.Text(title, 16, bold: true));
        stack.Children.Add(head);
        var body = Ui.Text(text, 14, brush: "SubtleTextBrush");
        body.Margin = new Thickness(19, 4, 0, 0);
        stack.Children.Add(body);
        var frame = Ui.Frame(stack, 18);
        frame.Padding = new Thickness(16, 12, 16, 12);
        frame.ToolTip = "Clique pour fermer";
        Content = frame;
        MouseLeftButtonUp += (_, _) => Close();
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            int index = Open.IndexOf(this);
            Left = area.Right - Width - 6;
            Top = Math.Max(area.Top, area.Bottom - (ActualHeight - 6) * (index + 1) - 6);
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timer.Tick += (_, _) => { timer.Stop(); Close(); };
        timer.Start();
    }
}
