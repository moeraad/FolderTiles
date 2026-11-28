using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FolderTiles;

/// <summary>
/// The app's motion language, in one place so everything moves the same way: quick, eased, and always built from
/// transforms and opacity (cheap to draw). Every effect is skipped when Windows' "Animation effects" setting is off.
/// </summary>
internal static class Motion
{
    public static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(140);   // hovers, presses, fades out
    public static readonly TimeSpan Normal = TimeSpan.FromMilliseconds(220); // things appearing
    public static readonly TimeSpan Slow = TimeSpan.FromMilliseconds(340);   // whole-screen moves

    /// <summary>Decelerates into place: the default for almost everything.</summary>
    public static readonly IEasingFunction EaseOut = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });

    /// <summary>Overshoots a little and settles, for things that pop into existence.</summary>
    public static readonly IEasingFunction Spring = Frozen(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 });

    private const double PressFactor = 0.94;

    /// <summary>False when the user has turned animation off in Windows; every effect then jumps straight to its end.</summary>
    public static bool Enabled => SystemParameters.ClientAreaAnimation;

    private static T Frozen<T>(T easing) where T : Freezable, IEasingFunction
    {
        easing.Freeze();
        return easing;
    }

    // ------------------------------------------------------------------------------------------------ building block

    /// <summary>
    /// Animates a number property from wherever it is now to <paramref name="to"/>. Starting from the current (possibly
    /// still moving) value makes reversals smooth, and the finished value is committed so later code can set the
    /// property normally. <paramref name="delay"/> staggers effects; until it passes the property keeps its start value.
    /// </summary>
    public static void Animate(
        DependencyObject target, DependencyProperty property, double to, TimeSpan? duration = null,
        IEasingFunction? easing = null, TimeSpan? delay = null, Action? completed = null)
    {
        var animatable = (IAnimatable)target;
        var from = (double)target.GetValue(property);
        var running = Running.GetOrCreateValue(target);

        if (!Enabled || (from == to && delay is null))
        {
            running.Remove(property); // a newer animation than any still running: they must not finish over this
            animatable.BeginAnimation(property, null);
            target.SetValue(property, to);
            completed?.Invoke();
            return;
        }

        target.SetValue(property, from);
        var animation = new DoubleAnimation(from, to, duration ?? Normal)
        {
            // BeginTime must be a real time: null means "never start" in WPF, so no delay is zero.
            EasingFunction = easing ?? EaseOut, BeginTime = delay ?? TimeSpan.Zero, FillBehavior = FillBehavior.HoldEnd,
        };
        running[property] = animation;
        animation.Completed += (_, _) =>
        {
            // A replaced animation still reports completion; only the newest one for the property may commit.
            if (!running.TryGetValue(property, out var latest) || latest != animation) return;

            running.Remove(property);
            animatable.BeginAnimation(property, null);
            target.SetValue(property, to);
            completed?.Invoke();
        };
        animatable.BeginAnimation(property, animation);
    }

    // The newest animation started on each property of each element, so a stale one can tell it was replaced.
    private static readonly ConditionalWeakTable<DependencyObject, Dictionary<DependencyProperty, DoubleAnimation>> Running = new();

    // ------------------------------------------------------------------------------------------------ transforms

    /// <summary>
    /// The element's scale and slide transforms, created on first use and scaled about its centre (or
    /// <paramref name="origin"/>). Elements that use these helpers must not have a render transform of their own.
    /// </summary>
    public static (ScaleTransform Scale, TranslateTransform Move) TransformsOf(FrameworkElement element, Point? origin = null)
    {
        if (element.RenderTransform is TransformGroup { Children.Count: 2 } group
            && group.Children[0] is ScaleTransform existingScale && group.Children[1] is TranslateTransform existingMove)
        {
            return (existingScale, existingMove);
        }

        var scale = new ScaleTransform(1, 1);
        var move = new TranslateTransform();
        element.RenderTransformOrigin = origin ?? new Point(0.5, 0.5);
        element.RenderTransform = new TransformGroup { Children = { scale, move } };
        return (scale, move);
    }

    public static void ScaleTo(
        FrameworkElement element, double scale, TimeSpan? duration = null, IEasingFunction? easing = null,
        TimeSpan? delay = null)
    {
        var (transform, _) = TransformsOf(element);
        Animate(transform, ScaleTransform.ScaleXProperty, scale, duration ?? Fast, easing, delay);
        Animate(transform, ScaleTransform.ScaleYProperty, scale, duration ?? Fast, easing, delay);
    }

    public static void FadeTo(UIElement element, double opacity, TimeSpan? duration = null, TimeSpan? delay = null,
        Action? completed = null) =>
        Animate(element, UIElement.OpacityProperty, opacity, duration ?? Normal, EaseOut, delay, completed);

    // ------------------------------------------------------------------------------------------------ appearances

    /// <summary>Fades the element in while it rises from <paramref name="riseFrom"/> pixels below (above, if negative).</summary>
    public static void Appear(
        FrameworkElement element, double riseFrom = 10, TimeSpan? delay = null, TimeSpan? duration = null,
        Point? origin = null)
    {
        var (_, move) = TransformsOf(element, origin);
        element.Opacity = 0;
        move.Y = riseFrom;
        FadeTo(element, 1, duration ?? Normal, delay);
        Animate(move, TranslateTransform.YProperty, 0, duration ?? Normal, EaseOut, delay);
    }

    /// <summary>Pops the element into place: it grows from slightly small with a gentle overshoot while fading in.</summary>
    public static void PopIn(FrameworkElement element, TimeSpan? delay = null, double from = 0.86, Point? origin = null)
    {
        var (scale, move) = TransformsOf(element, origin);
        move.X = move.Y = 0;
        scale.ScaleX = scale.ScaleY = from;
        element.Opacity = 0;
        ScaleTo(element, 1, Normal, Spring, delay);
        FadeTo(element, 1, Fast, delay);
    }

    /// <summary>Shrinks and fades the element out; completes when it has gone.</summary>
    public static Task FadeOutAsync(FrameworkElement element)
    {
        var done = new TaskCompletionSource();
        ScaleTo(element, 0.88, Fast);
        FadeTo(element, 0, Fast, completed: () => done.TrySetResult());
        return done.Task;
    }

    /// <summary>Fades the element out, then collapses it (and restores its opacity for next time).</summary>
    public static void FadeOutAndCollapse(UIElement element) =>
        FadeTo(element, 0, Fast, completed: () =>
        {
            element.Visibility = Visibility.Collapsed;
            element.Opacity = 1;
        });

    // ------------------------------------------------------------------------------------------------ windows

    /// <summary>Fades a window in when it first appears.</summary>
    public static void FadeWindowIn(Window window, TimeSpan? duration = null)
    {
        window.Opacity = 0;
        window.Loaded += (_, _) => FadeTo(window, 1, duration ?? Normal);
    }

    private static readonly DependencyProperty IsClosingProperty =
        DependencyProperty.RegisterAttached("IsClosing", typeof(bool), typeof(Motion), new PropertyMetadata(false));

    /// <summary>Fades a window out and then closes it. A second call while it is fading does nothing.</summary>
    public static void CloseWithFade(Window window, TimeSpan? duration = null)
    {
        if ((bool)window.GetValue(IsClosingProperty)) return;
        window.SetValue(IsClosingProperty, true);
        FadeTo(window, 0, duration ?? Fast, completed: window.Close);
    }

    // ------------------------------------------------------------------------------------------------ hover / press

    public static readonly DependencyProperty HoverScaleProperty = DependencyProperty.RegisterAttached(
        "HoverScale", typeof(double), typeof(Motion), new PropertyMetadata(1.0, OnHoverScaleChanged));

    /// <summary>
    /// Set on an element to make it grow to this scale under the pointer and dip slightly while pressed. 1 (the
    /// default) leaves the element alone.
    /// </summary>
    public static double GetHoverScale(DependencyObject element) => (double)element.GetValue(HoverScaleProperty);

    public static void SetHoverScale(DependencyObject element, double value) => element.SetValue(HoverScaleProperty, value);

    private static void OnHoverScaleChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FrameworkElement element) return;

        // Unhook first so setting the value twice doesn't double up the handlers.
        element.MouseEnter -= OnPointerEnter;
        element.MouseLeave -= OnPointerLeave;
        element.RemoveHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnPress));
        element.RemoveHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnRelease));
        if ((double)e.NewValue == 1) return;

        element.MouseEnter += OnPointerEnter;
        element.MouseLeave += OnPointerLeave;
        element.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnPress), handledEventsToo: true);
        element.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnRelease), handledEventsToo: true);
    }

    private static void OnPointerEnter(object sender, MouseEventArgs e) =>
        ScaleTo((FrameworkElement)sender, GetHoverScale((FrameworkElement)sender));

    private static void OnPointerLeave(object sender, MouseEventArgs e) => ScaleTo((FrameworkElement)sender, 1);

    private static void OnPress(object sender, MouseButtonEventArgs e) =>
        ScaleTo((FrameworkElement)sender, GetHoverScale((FrameworkElement)sender) * PressFactor);

    private static void OnRelease(object sender, MouseButtonEventArgs e)
    {
        var element = (FrameworkElement)sender;
        ScaleTo(element, element.IsMouseOver ? GetHoverScale(element) : 1);
    }
}
