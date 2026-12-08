using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ModePartiel.Core;

namespace ModePartiel.App;

internal static class Ui
{
    public static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);
    public static Style Style(string key) => (Style)Application.Current.FindResource(key);

    public static TextBlock Text(string text, double size = 17, bool bold = false, string brush = "TextBrush") => new()
    {
        Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, Foreground = Brush(brush),
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
    };
}

/// <summary>Boîtes de confirmation aux couleurs de l'appli.</summary>
internal static class Dialogs
{
    public static bool Confirm(Window owner, string title, string message, IEnumerable<string>? bullets, string yes, string no) =>
        Ask(owner, title, message, bullets, yes, no) == 0;

    public static void Info(Window owner, string title, string message) => Ask(owner, title, message, null, "OK");

    /// <summary>Renvoie l'index du bouton choisi (le premier est le bouton principal), -1 si fermé.</summary>
    public static int Ask(Window owner, string title, string message, IEnumerable<string>? bullets, params string[] buttons)
    {
        int result = -1;
        var win = new Window
        {
            Title = "Mode Partiel",
            Width = 560,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Background = Ui.Brush("BgBrush"),
            FontFamily = new FontFamily("Segoe UI"),
            ShowInTaskbar = false,
            Icon = owner.Icon,
        };
        if (owner.IsVisible) win.Owner = owner;
        var area = SystemParameters.WorkArea;
        win.Width = Math.Min(560, area.Width - 40);
        win.MaxHeight = area.Height - 40;

        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
        panel.Children.Add(Ui.Text(title, 22, bold: true));
        panel.Children.Add(new Border { Height = 10 });
        panel.Children.Add(Ui.Text(message));

        var list = bullets?.ToList();
        if (list is { Count: > 0 })
        {
            var items = new StackPanel();
            foreach (var b in list) items.Children.Add(new TextBlock { Text = b, FontSize = 16, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3), Foreground = Ui.Brush("TextBrush") });
            panel.Children.Add(new Border
            {
                Background = Ui.Brush("CardBrush"), CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 12, 16, 12),
                Margin = new Thickness(0, 14, 0, 0), BorderBrush = Ui.Brush("CardBorderBrush"), BorderThickness = new Thickness(1),
                Child = new ScrollViewer { Content = items, MaxHeight = Math.Max(140, area.Height - 380), VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            });
        }

        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            var b = new Button { Content = buttons[i], Style = Ui.Style(i == 0 ? "PrimaryButton" : "SoftButton"), Margin = new Thickness(10, 6, 0, 0), IsDefault = i == 0, IsCancel = i == buttons.Length - 1 && buttons.Length > 1 };
            b.Click += (_, _) => { result = index; win.Close(); };
            row.Children.Add(b);
        }
        panel.Children.Add(row);
        win.Content = panel;
        win.ShowDialog();
        return result;
    }
}

/// <summary>Petit chrono déplaçable, toujours au premier plan, qui ne vole pas le clavier.</summary>
internal sealed class MiniChronoWindow : Window
{
    readonly TextBlock _time = new() { FontSize = 30, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
    readonly Border _frame;
    public event EventHandler? OpenMainRequested;
    public event EventHandler? HideRequested;

    public MiniChronoWindow()
    {
        Title = "Mini-chrono";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI");
        _time.Foreground = Ui.Brush("TextBrush");

        var open = new Button { Content = "Ouvrir", Style = Ui.Style("SmallButton"), MinHeight = 30, Padding = new Thickness(10, 2, 10, 2), FontSize = 13, ToolTip = "Ouvrir Mode Partiel" };
        open.Click += (_, _) => OpenMainRequested?.Invoke(this, EventArgs.Empty);
        var hide = new Button { Content = "✕", Style = Ui.Style("SmallButton"), MinHeight = 30, Padding = new Thickness(10, 2, 10, 2), FontSize = 13, Margin = new Thickness(6, 0, 0, 0), ToolTip = "Masquer le mini-chrono" };
        hide.Click += (_, _) => HideRequested?.Invoke(this, EventArgs.Empty);

        var stack = new StackPanel();
        stack.Children.Add(_time);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
        buttons.Children.Add(open);
        buttons.Children.Add(hide);
        stack.Children.Add(buttons);

        _frame = new Border
        {
            CornerRadius = new CornerRadius(18), Padding = new Thickness(18, 8, 18, 10), MinWidth = 190,
            Background = Ui.Brush("LavenderSoftBrush"), BorderBrush = Ui.Brush("LavenderStrongBrush"), BorderThickness = new Thickness(2),
            Child = stack, Cursor = Cursors.SizeAll, ToolTip = "Fais-le glisser où tu veux",
        };
        Content = _frame;
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } } };
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 24;
            Top = area.Top + 24;
        };
    }

    public void Update(string time, TimeLevel level)
    {
        _time.Text = time;
        _frame.Background = Ui.Brush(MainWindow.LevelBrush(level));
    }
}

/// <summary>Alerte silencieuse en bas à droite, sans voler le clavier. Disparaît seule.</summary>
internal sealed class ToastWindow : Window
{
    static readonly List<ToastWindow> Open = [];

    public static void Show(string title, string text, bool ok)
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
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Width = 380;
        SizeToContent = SizeToContent.Height;
        FontFamily = new FontFamily("Segoe UI");

        var stack = new StackPanel();
        stack.Children.Add(Ui.Text(title, 18, bold: true, brush: ok ? "MintStrongBrush" : "PeachStrongBrush"));
        stack.Children.Add(Ui.Text(text, 15));
        stack.Children.Add(Ui.Text("Clique pour fermer", 12, brush: "SubtleTextBrush"));
        Content = new Border
        {
            CornerRadius = new CornerRadius(18), Padding = new Thickness(18, 14, 18, 12),
            Background = Ui.Brush(ok ? "MintSoftBrush" : "PeachSoftBrush"),
            BorderBrush = Ui.Brush(ok ? "MintStrongBrush" : "PeachStrongBrush"), BorderThickness = new Thickness(2),
            Child = stack,
        };
        MouseLeftButtonUp += (_, _) => Close();
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            int index = Open.IndexOf(this);
            Left = area.Right - Width - 20;
            Top = Math.Max(area.Top, area.Bottom - (ActualHeight + 12) * (index + 1) - 8);
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        timer.Tick += (_, _) => { timer.Stop(); Close(); };
        timer.Start();
    }
}
