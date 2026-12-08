using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ModePartiel.App;

/// <summary>Anneau de progression lumineux autour du chrono (dessiné à la main, net à toutes les échelles).</summary>
public sealed class Ring : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(Ring), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Ring), new FrameworkPropertyMetadata(Brushes.MediumPurple, FrameworkPropertyMetadataOptions.AffectsRender, OnStroke));
    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(
        nameof(Track), typeof(Brush), typeof(Ring), new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness), typeof(double), typeof(Ring), new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Part de l'anneau remplie, de 0 à 1.</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    public Ring()
    {
        Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Opacity = 0.7, Color = Colors.MediumPurple };
    }

    static void OnStroke(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Ring r && r.Effect is DropShadowEffect fx && e.NewValue is SolidColorBrush b) fx.Color = b.Color;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= Thickness * 2) return;
        double r = (size - Thickness) / 2 - 2;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(Track, Thickness), c, r, r);

        double v = Math.Clamp(Value, 0, 1);
        if (v <= 0) return;
        var pen = new Pen(Stroke, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (v >= 0.9999) { dc.DrawEllipse(null, pen, c, r, r); return; }

        double angle = v * 360;
        Point At(double deg)
        {
            double rad = (deg - 90) * Math.PI / 180;
            return new Point(c.X + r * Math.Cos(rad), c.Y + r * Math.Sin(rad));
        }
        var fig = new PathFigure { StartPoint = At(0), IsClosed = false };
        fig.Segments.Add(new ArcSegment(At(angle), new Size(r, r), 0, angle > 180, SweepDirection.Clockwise, true));
        var geo = new PathGeometry([fig]);
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }
}
