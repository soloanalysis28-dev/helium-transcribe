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

    // ===== Quirky micro-animations (Alpha 8, Halo: "create quirky
    // animations in the side bar options just like the muse ones").
    // Hover/select only, transform/opacity, 250-450 ms, springy
    // BackEase overshoot, reduced-motion = instant/none. No loops:
    // nothing moves while transcribing unless Halo pokes it.

    private static TransformGroup Group(FrameworkElement element)
    {
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        if (element.RenderTransform is TransformGroup existing) return existing;
        var group = new TransformGroup();
        group.Children.Add(new ScaleTransform(1, 1));
        group.Children.Add(new RotateTransform(0));
        group.Children.Add(new TranslateTransform(0, 0));
        element.RenderTransform = group;
        return group;
    }

    private static DoubleAnimationUsingKeyFrames Keys(params (double value, double ms, IEasingFunction? ease)[] keys)
    {
        var frames = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        foreach (var (value, ms, ease) in keys)
            frames.KeyFrames.Add(new EasingDoubleKeyFrame(value,
                KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)))
                { EasingFunction = ease });
        return frames;
    }

    /// <summary>Playful wiggle: rotate -deg -> +deg -> 0 with a scale
    /// bounce, BackEase overshoot. Nav icons, tile artwork.</summary>
    public static void Wiggle(FrameworkElement element, double degrees = 6, double peak = 1.15)
    {
        if (!Enabled) return;
        var group = Group(element);
        var scale = (ScaleTransform)group.Children[0];
        var rotate = (RotateTransform)group.Children[1];
        var back = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 };
        rotate.BeginAnimation(RotateTransform.AngleProperty, Keys(
            (0, 0, null), (-degrees, 90, EaseOut), (degrees, 200, EaseInOut),
            (-degrees / 2, 300, EaseInOut), (0, 420, back)));
        var pop = Keys((1, 0, null), (peak, 140, EaseOut), (1, 420, back));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop.Clone());
    }

    /// <summary>Selected pop with overshoot (scale + slight tilt).</summary>
    public static void QuirkyPop(FrameworkElement element) => Wiggle(element, 4, 1.18);

    /// <summary>Sun/moon spin-flip for the theme toggle.</summary>
    public static void SpinFlip(FrameworkElement element)
    {
        if (!Enabled) return;
        var group = Group(element);
        var scale = (ScaleTransform)group.Children[0];
        var rotate = (RotateTransform)group.Children[1];
        rotate.BeginAnimation(RotateTransform.AngleProperty, Keys(
            (0, 0, null), (360, 450, new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 })));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Keys(
            (1, 0, null), (0.1, 200, EaseInOut), (1, 450, EaseOut)));
    }

    /// <summary>Logo balloon bob + sway on hover (one gentle cycle).</summary>
    public static void Bob(FrameworkElement element)
    {
        if (!Enabled) return;
        var group = Group(element);
        var rotate = (RotateTransform)group.Children[1];
        var move = (TranslateTransform)group.Children[2];
        move.BeginAnimation(TranslateTransform.YProperty, Keys(
            (0, 0, null), (-5, 160, EaseOut), (2, 320, EaseInOut), (0, 450, EaseOut)));
        rotate.BeginAnimation(RotateTransform.AngleProperty, Keys(
            (0, 0, null), (-4, 160, EaseOut), (3, 320, EaseInOut), (0, 450, EaseOut)));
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
