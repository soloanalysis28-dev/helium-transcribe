using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using HeliumTranscribe.Core;

namespace HeliumTranscribe.App.Services;

/// <summary>
/// Draws the two official logos with native WPF shapes (same true-circle
/// geometry as Assets/logo-a.svg and logo-d.svg: balloon centre 17,16 r 15
/// in a 60x44 box, 2D radial gradient, mic + sound waves).
/// A = talking face. D = Halo's side-profile sketch (default).
/// </summary>
public static class LogoFactory
{
    public static UIElement Create(LogoChoice choice, double width)
    {
        var scale = width / 60.0;
        var canvas = new Canvas { Width = width, Height = 44 * scale };
        var gradient = new RadialGradientBrush
        {
            Center = new Point(0.34, 0.28),
            GradientOrigin = new Point(0.34, 0.28),
            RadiusX = 0.8,
            RadiusY = 0.8,
            GradientStops =
            {
                new GradientStop(Color.FromRgb(0xFF, 0xC3, 0x9B), 0),
                new GradientStop(Color.FromRgb(0xF4, 0x83, 0x5A), 0.42),
                new GradientStop(Color.FromRgb(0xE0, 0x65, 0x3F), 0.78),
                new GradientStop(Color.FromRgb(0xC9, 0x4E, 0x2C), 1),
            }
        };
        // Mic + stand follow the theme ink colour so the logo stays visible
        // on dark surfaces too; balloon/waves are brand colours on both.
        var blue = new SolidColorBrush(Color.FromRgb(0x3B, 0x6F, 0xE0));
        var coralDark = new SolidColorBrush(Color.FromRgb(0xC9, 0x4E, 0x2C));

        Path BalloonPath(string data) => new()
        {
            Data = Geometry.Parse(data),
            Fill = gradient,
            Stretch = Stretch.None,
            RenderTransform = new ScaleTransform(scale, scale)
        };

        if (choice == LogoChoice.D)
        {
            // Circle with rounded open mouth; lips sit exactly on the circle.
            canvas.Children.Add(BalloonPath(
                "M28.82,6.77 A15,15 0 1 0 30.24,23.04 Q24.6,19.4 19.4,16.4 Q24.2,12.6 28.82,6.77 Z"));
        }
        else
        {
            canvas.Children.Add(BalloonPath(
                "M2,16 A15,15 0 1 0 32,16 A15,15 0 1 0 2,16 Z"));
            Add(canvas, scale, "M12.6,15 m-1.8,0 a1.8,1.8 0 1 0 3.6,0 a1.8,1.8 0 1 0 -3.6,0", Brushes.White);
            Add(canvas, scale, "M21.4,15 m-1.8,0 a1.8,1.8 0 1 0 3.6,0 a1.8,1.8 0 1 0 -3.6,0", Brushes.White);
            AddStroke(canvas, scale, "M12.6,20.4 Q17,23.6 21.4,20.4", Brushes.White, 2.2);
            Add(canvas, scale, "M14,30.4 L20,30.4 L17,33.8 Z", coralDark);
        }

        // Highlight, string, mic, sound waves (shared).
        var highlight = new Ellipse
        {
            Width = 7 * scale, Height = 10.8 * scale,
            Fill = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)),
            RenderTransform = new RotateTransform(-26, 3.5 * scale, 5.4 * scale)
        };
        Canvas.SetLeft(highlight, 6.9 * scale);
        Canvas.SetTop(highlight, 3.6 * scale);
        canvas.Children.Add(highlight);

        AddStroke(canvas, scale, "M15.6,31.6 Q14.6,35 14.2,39", coralDark, 1.9);
        var mic = new Border
        {
            Width = 7.8 * scale, Height = 13.4 * scale,
            CornerRadius = new CornerRadius(3.9 * scale)
        };
        mic.SetResourceReference(Border.BackgroundProperty, "InkBrush");
        Canvas.SetLeft(mic, 40 * scale);
        Canvas.SetTop(mic, 10.6 * scale);
        canvas.Children.Add(mic);
        AddStrokeThemed(canvas, scale, "M37.2,19.2 A6.6,6.6 0 0 0 50.4,19.2", 2.2);
        AddStrokeThemed(canvas, scale, "M43.9,26.2 L43.9,31 M39.3,32.6 L48.5,32.6", 2.2);
        AddStroke(canvas, scale, "M47.5,7.5 A11.5,11.5 0 0 1 52.1,17.9", blue, 2.1);
        AddStroke(canvas, scale, "M51,4.6 A15.5,15.5 0 0 1 57.2,19.2", blue, 2.1);
        return canvas;
    }

    private static void Add(Canvas canvas, double scale, string data, Brush fill) =>
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse(data), Fill = fill,
            RenderTransform = new ScaleTransform(scale, scale)
        });

    private static void AddStrokeThemed(Canvas canvas, double scale, string data, double thickness)
    {
        var path = new Path
        {
            Data = Geometry.Parse(data),
            StrokeThickness = thickness * scale,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            RenderTransform = new ScaleTransform(scale, scale)
        };
        path.SetResourceReference(Shape.StrokeProperty, "InkBrush");
        canvas.Children.Add(path);
    }

    private static void AddStroke(Canvas canvas, double scale, string data, Brush brush, double thickness) =>
        canvas.Children.Add(new Path
        {
            Data = Geometry.Parse(data), Stroke = brush,
            StrokeThickness = thickness * scale,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            RenderTransform = new ScaleTransform(scale, scale)
        });
}
