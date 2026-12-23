using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Path = System.Windows.Shapes.Path;

namespace ForcepointNotify.Ui;

/// <summary>Stroke icon drawn from a 24x24 geometry (stroke icons from the mockup), sized by Width/Height.</summary>
public sealed class StrokeIcon : Viewbox
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(Geometry), typeof(StrokeIcon), new PropertyMetadata(null, (d, e) => ((StrokeIcon)d)._path.Data = (Geometry)e.NewValue));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(StrokeIcon), new PropertyMetadata(Brushes.Black, (d, e) => ((StrokeIcon)d)._path.Stroke = (Brush)e.NewValue));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(StrokeIcon), new PropertyMetadata(2.0, (d, e) => ((StrokeIcon)d)._path.StrokeThickness = (double)e.NewValue));

    private readonly Path _path;

    public StrokeIcon()
    {
        _path = new Path
        {
            Stroke = Brushes.Black,
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(_path);
        Child = canvas;
        Stretch = Stretch.Uniform;
        Focusable = false;
    }

    public Geometry? Data { get => (Geometry?)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }

    /// <summary>Dashes for the "in progress" ring (mockup: stroke-dasharray 40 20).</summary>
    public DoubleCollection? Dashes { get => _path.StrokeDashArray; set => _path.StrokeDashArray = value; }

    public RotateTransform? Rotation
    {
        get => _path.RenderTransform as RotateTransform;
        set { _path.RenderTransformOrigin = new Point(0.5, 0.5); _path.RenderTransform = value; }
    }
}
