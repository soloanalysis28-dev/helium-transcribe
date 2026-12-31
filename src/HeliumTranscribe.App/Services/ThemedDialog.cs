using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using HeliumTranscribe.Core;

namespace HeliumTranscribe.App.Services;

/// <summary>
/// The app's own dialog (Halo, 2026-12-31: the native grey MessageBox with
/// its yellow triangle broke the design language). Every confirmation in
/// the app goes through here so future dialogs inherit the look:
/// borderless themed card (radius 16) over a dimmed owner, drawn vector
/// warning mark in theme colours, buttons labelled with the actual
/// choices — primary accent-filled, secondary outlined, both 40px and
/// equal width on the 8px grid. Esc takes the safe (secondary) choice,
/// Enter the primary. Returns true when the primary choice is picked.
/// </summary>
public static class ThemedDialog
{
    public static bool Show(Window owner, ThemeChoice theme, string title, string body,
        string primaryLabel, string secondaryLabel)
    {
        var dialog = new Window
        {
            Owner = owner,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.Manual,
            // Cover the owner exactly: the backdrop dims it and the card
            // centres on it, wherever the main window sits.
            Left = owner.Left,
            Top = owner.Top,
            Width = owner.ActualWidth,
            Height = owner.ActualHeight,
            FontFamily = new FontFamily("Segoe UI"),
        };
        WindowChromeTheme.Apply(dialog, theme);

        var result = false;
        var primary = new Button
        {
            Content = primaryLabel,
            Style = (Style)Application.Current.Resources["PrimaryButton"],
            IsDefault = true,
        };
        var secondary = new Button
        {
            Content = secondaryLabel,
            IsCancel = true,
        };
        primary.Click += (_, _) => { result = true; dialog.Close(); };
        secondary.Click += (_, _) => { result = false; dialog.Close(); };

        // Equal-width choices: two star columns, 12px gap, same 40px height
        // from the shared button styles — fill is the only difference.
        var buttons = new Grid();
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(primary, 0);
        Grid.SetColumn(secondary, 2);
        buttons.Children.Add(primary);
        buttons.Children.Add(secondary);

        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        heading.Children.Add(WarningMark());
        var titleText = new TextBlock
        {
            Text = title,
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            LineHeight = 24,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        heading.Children.Add(titleText);

        var content = new StackPanel();
        content.Children.Add(heading);
        content.Children.Add(new TextBlock
        {
            Text = body,
            FontSize = 14,
            LineHeight = 20,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0),
            Foreground = Dynamic("InkBrush"),
        });
        buttons.Margin = new Thickness(0, 24, 0, 0);
        content.Children.Add(buttons);

        var card = new Border
        {
            Width = 440,
            Padding = new Thickness(24),
            CornerRadius = new CornerRadius(16),
            Background = Dynamic("SurfaceBrush"),
            BorderBrush = Dynamic("LineBrush"),
            BorderThickness = new Thickness(1),
            Child = content,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
            Effect = new DropShadowEffect
            {
                BlurRadius = 32,
                ShadowDepth = 8,
                Opacity = 0.35,
                Color = Colors.Black,
            },
        };
        var scale = new ScaleTransform(0.94, 0.94);
        var rise = new TranslateTransform(0, 14);
        card.RenderTransform = new TransformGroup { Children = { scale, rise } };

        var backdrop = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0)),
            Child = card,
            Opacity = 0,
        };
        dialog.Content = backdrop;

        dialog.Loaded += (_, _) =>
        {
            if (!Motion.Enabled)
            {
                backdrop.Opacity = 1;
                scale.ScaleX = scale.ScaleY = 1;
                rise.Y = 0;
                primary.Focus();
                return;
            }
            backdrop.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, Motion.Fast) { EasingFunction = Motion.EaseOut });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(0.94, 1, Motion.Standard) { EasingFunction = Motion.EaseOut });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(0.94, 1, Motion.Standard) { EasingFunction = Motion.EaseOut });
            rise.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(14, 0, Motion.Standard) { EasingFunction = Motion.EaseOut });
            primary.Focus();
        };
        // Esc is wired via IsCancel; make the safe choice explicit too.
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { result = false; dialog.Close(); }
        };

        dialog.ShowDialog();
        return result;
    }

    private static Brush Dynamic(string key) =>
        (Brush)Application.Current.Resources[key];

    /// <summary>Drawn warning mark: true-geometry triangle outline in the
    /// theme warning colour over a soft accent disc — no OS bitmap.</summary>
    private static UIElement WarningMark()
    {
        const double size = 40;
        var canvas = new Canvas { Width = size, Height = size };
        var disc = new Ellipse
        {
            Width = size,
            Height = size,
            Fill = Dynamic("AccentSoftBrush"),
        };
        canvas.Children.Add(disc);

        // Equilateral triangle centred in the disc (side 20, height 17.3).
        var triangle = new Polygon
        {
            Points = new PointCollection
            {
                new(size / 2, size / 2 - 10),
                new(size / 2 - 10, size / 2 + 7.3),
                new(size / 2 + 10, size / 2 + 7.3),
            },
            Stroke = Dynamic("WarningBrush"),
            StrokeThickness = 2,
            StrokeLineJoin = PenLineJoin.Round,
            Fill = Brushes.Transparent,
        };
        canvas.Children.Add(triangle);

        var stem = new Line
        {
            X1 = size / 2, X2 = size / 2,
            Y1 = size / 2 - 3.5, Y2 = size / 2 + 1.5,
            Stroke = Dynamic("WarningBrush"),
            StrokeThickness = 2.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        canvas.Children.Add(stem);
        var dot = new Ellipse
        {
            Width = 2.8,
            Height = 2.8,
            Fill = Dynamic("WarningBrush"),
        };
        Canvas.SetLeft(dot, size / 2 - 1.4);
        Canvas.SetTop(dot, size / 2 + 3.8);
        canvas.Children.Add(dot);
        return canvas;
    }
}
