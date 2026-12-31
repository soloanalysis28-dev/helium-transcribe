using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace HeliumTranscribe.App.Services;

/// <summary>
/// Console-grade motion system (Alpha 7, Halo: "transitions and
/// animations should be smooth game console level"). One language for
/// every surface: opacity + RenderTransform only (GPU-friendly, no
/// layout thrash), quintic ease-out, 180–320 ms. Nothing here ever
/// blocks transcription — animations are fire-and-forget on the UI
/// thread and heavy work stays off it.
///
/// Reduced motion: if the user turned client-area animation off in
/// Windows (Settings → Accessibility → Visual effects → Animation
/// effects), every helper lands instantly on its final state.
/// </summary>
public static class Motion
{
    public static bool Enabled => SystemParameters.ClientAreaAnimation;

    public static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(180);
    public static readonly TimeSpan Standard = TimeSpan.FromMilliseconds(260);
    public static readonly TimeSpan Slow = TimeSpan.FromMilliseconds(320);

    public static QuinticEase EaseOut => new() { EasingMode = EasingMode.EaseOut };
    public static CubicEase EaseInOut => new() { EasingMode = EasingMode.EaseInOut };

    private static DoubleAnimation Anim(double from, double to, TimeSpan duration,
        IEasingFunction? ease = null, TimeSpan begin = default) => new(from, to, duration)
        {
            EasingFunction = ease ?? EaseOut,
            BeginTime = begin,
            FillBehavior = FillBehavior.Stop,
        };

    private static AnimationTimeline Delayed(double from, double to, TimeSpan duration, TimeSpan begin)
    {
        if (begin <= TimeSpan.Zero) return Anim(from, to, duration);
        var frames = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        frames.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        frames.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(begin)));
        frames.KeyFrames.Add(new EasingDoubleKeyFrame(to,
            KeyTime.FromTimeSpan(begin + duration)) { EasingFunction = EaseOut });
        return frames;
    }

    /// <summary>Fade + rise/slide in. Final state is set first, so a
    /// reduced-motion user (or an interrupted animation) never sees a
    /// half-transparent element stuck on screen.</summary>
    public static void FadeSlideIn(FrameworkElement element, double dx = 0, double dy = 10,
        TimeSpan? duration = null, TimeSpan begin = default)
    {
        var d = duration ?? Standard;
        element.Opacity = 1;
        var move = new TranslateTransform(0, 0);
        element.RenderTransform = move;
        if (!Enabled) return;
        // Stagger delay must hold the start state: a plain BeginTime
        // animation shows the base value (visible) until it starts,
        // then snaps to 0 — the Alpha 7 export-button flash. Keyframes
        // pin 0/dx/dy from t=0 until the delay elapses.
        element.BeginAnimation(UIElement.OpacityProperty, Delayed(0, 1, d, begin));
        if (dx != 0) move.BeginAnimation(TranslateTransform.XProperty, Delayed(dx, 0, d, begin));
        if (dy != 0) move.BeginAnimation(TranslateTransform.YProperty, Delayed(dy, 0, d, begin));
    }

    public static void FadeOut(FrameworkElement element, TimeSpan? duration = null,
        Action? completed = null)
    {
        var d = duration ?? Fast;
        if (!Enabled) { element.Opacity = 0; completed?.Invoke(); return; }
        // Base value = final state BEFORE animating: FillBehavior.Stop
        // otherwise snaps opacity back to the old base (1) the frame
        // the fade ends — the Alpha 7 export collapse flash.
        var from = element.Opacity;
        element.Opacity = 0;
        var fade = Anim(from, 0, d, EaseInOut);
        fade.Completed += (_, _) => completed?.Invoke();
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>Selection pop: 1.00 → 1.04 → 1.00, the console "you
    /// picked this" tick. Scale only, centred.</summary>
    public static void Pop(FrameworkElement element, double peak = 1.04)
    {
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = new ScaleTransform(1, 1);
        element.RenderTransform = scale;
        if (!Enabled) return;
        var frames = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        frames.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        frames.KeyFrames.Add(new EasingDoubleKeyFrame(peak,
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110)))
            { EasingFunction = EaseOut });
        frames.KeyFrames.Add(new EasingDoubleKeyFrame(1,
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260)))
            { EasingFunction = EaseInOut });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, frames);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, frames.Clone());
    }

    /// <summary>Glides an element's translate Y (nav indicator, chevron
    /// companions) to a target with the shared ease.</summary>
    public static void GlideY(TranslateTransform move, double to, TimeSpan? duration = null)
    {
        if (!Enabled) { move.BeginAnimation(TranslateTransform.YProperty, null); move.Y = to; return; }
        var from = move.Y; move.Y = to; // base = final, no snap-back
        move.BeginAnimation(TranslateTransform.YProperty,
            Anim(from, to, duration ?? Slow, EaseInOut));
    }

    public static void Rotate(RotateTransform rotate, double to, TimeSpan? duration = null)
    {
        if (!Enabled)
        {
            rotate.BeginAnimation(RotateTransform.AngleProperty, null);
            rotate.Angle = to;
            return;
        }
        var from = rotate.Angle; rotate.Angle = to; // base = final:
        // chevron must STAY at 180, not snap back to 0 (Alpha 7 bug)
        rotate.BeginAnimation(RotateTransform.AngleProperty,
            Anim(from, to, duration ?? Standard, EaseInOut));
    }

    /// <summary>Fades an image/icon between opacity states (selected vs
    /// unselected tile artwork).</summary>
    public static void FadeTo(UIElement element, double to, TimeSpan? duration = null)
    {
        if (!Enabled)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = to;
            return;
        }
        var fade = Anim(element.Opacity, to, duration ?? Standard);
        fade.FillBehavior = FillBehavior.HoldEnd;
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>Crossfades a text swap: out, change, back in with a
    /// 4 px rise. Used for status lines so updates feel alive, not
    /// teleported.</summary>
    public static void SwapText(System.Windows.Controls.TextBlock label, string text)
    {
        if (!Enabled || label.Text == text || label.Text.Length == 0)
        {
            label.BeginAnimation(UIElement.OpacityProperty, null);
            label.Opacity = 1;
            label.Text = text;
            return;
        }
        var fadeOut = Anim(label.Opacity, 0, TimeSpan.FromMilliseconds(90), EaseInOut);
        fadeOut.Completed += (_, _) =>
        {
            label.Text = text;
            FadeSlideIn(label, dy: 4, duration: Fast);
        };
        label.BeginAnimation(UIElement.OpacityProperty, fadeOut);
    }
}
