using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using WpfImage = System.Windows.Controls.Image;
using WpfColor = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using FontFamily = System.Windows.Media.FontFamily;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--privilege-test"))
        {
            try { NativeShutdown.EnableShutdownPrivilege(); Console.WriteLine("PRIVILEGE TEST PASS; no shutdown requested"); return 0; }
            catch (Exception ex) { Console.Error.WriteLine("PRIVILEGE TEST FAIL: " + ex.Message); return 1; }
        }
        bool captureTest = args.Contains("--capture-test");
        bool selfTest = captureTest || args.Contains("--selftest");
        bool preview = selfTest || (args.Length != 0 && !(args.Length == 1 && args[0] == "--run"));
        var screen = Forms.Screen.PrimaryScreen ?? throw new InvalidOperationException("No primary display");
        using var bitmap = new Drawing.Bitmap(screen.Bounds.Width, screen.Bounds.Height);
        using (var graphics = Drawing.Graphics.FromImage(bitmap))
        {
            if (selfTest)
            {
                var bounds = new Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height);
                using var gradient = new Drawing.Drawing2D.LinearGradientBrush(bounds, Drawing.Color.FromArgb(24, 43, 75), Drawing.Color.FromArgb(112, 92, 125), 35);
                graphics.FillRectangle(gradient, bounds);
                using var pen = new Drawing.Pen(Drawing.Color.FromArgb(140, 200, 230), 16);
                for (int x = -bitmap.Height; x < bitmap.Width; x += 120) graphics.DrawLine(pen, x, 0, x + bitmap.Height, bitmap.Height);
            }
            else graphics.CopyFromScreen(screen.Bounds.Location, Drawing.Point.Empty, screen.Bounds.Size);
        }
        using var stream = new MemoryStream();
        bitmap.Save(stream, Drawing.Imaging.ImageFormat.Png);
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = stream; image.EndInit(); image.Freeze();
        // Application.Run closes WPF windows during WM_QUERYENDSESSION, before
        // Windows commits to ending the session. Run this window directly.
        var dispatcher = Dispatcher.CurrentDispatcher;
        var window = new SlideWindow(image, preview, selfTest, captureTest);
        window.Closed += (_, _) => dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
        window.Show();
        Dispatcher.Run();
        return window.ExitCode;
    }
}

internal sealed class SlideWindow : Window
{
    private const int WmQueryEndSession = 0x0011;
    private const int WmEndSession = 0x0016;

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendTestMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    private static readonly DependencyProperty MotionOffsetProperty = DependencyProperty.Register(
        "MotionOffset", typeof(double), typeof(SlideWindow),
        new PropertyMetadata(0d, (owner, args) => ((SlideWindow)owner).ApplyMotionOffset((double)args.NewValue)));
    private double MotionOffset { get => (double)GetValue(MotionOffsetProperty); set => SetValue(MotionOffsetProperty, value); }
    private const double TransitionMs = 420, FadeMs = 180;
    private static readonly DependencyProperty TransitionPhaseProperty = DependencyProperty.Register(
        "TransitionPhase", typeof(double), typeof(SlideWindow),
        new PropertyMetadata(0d, (owner, _) => ((SlideWindow)owner).ApplyTransition()));
    private double TransitionPhase { get => (double)GetValue(TransitionPhaseProperty); set => SetValue(TransitionPhaseProperty, value); }
    private double reveal, exitOffset;
    private const double BreathingDistance = 28;
    private const double MaskFeatherDepth = 112;
    private readonly EdgeEffect? matte;
    private readonly LinearGradientBrush? fallbackFade;
    private const double MaxShade = .68;
    private readonly Border? fallbackShade;
    private readonly LensSpring spring = new();
    private readonly GlassEffect? lensEffect;
    private double pull, lastLensOffset;
    private double pointerStartX, pointerX, pointerY, initialSide;
    private AnimationClock? breathingClock, returnClock;
    private TimeSpan? pausedBreath;
    private readonly RadialGradientBrush touchLight = new() {
        RadiusX = .30, RadiusY = 1.02,
        GradientStops = {
            new GradientStop(WpfColor.FromArgb(32, 226, 241, 255), 0),
            new GradientStop(WpfColor.FromArgb(26, 214, 234, 255), .36),
            new GradientStop(WpfColor.FromArgb(0, 212, 231, 255), 1)
        }
    };
    private TimeSpan? lastFrame;
    private bool animatingLens;
    private readonly Border grip = new() { Width = 30, Height = 3, CornerRadius = new CornerRadius(2),
        HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 0, 6), Background = new SolidColorBrush(WpfColor.FromArgb(166, 240, 246, 255)) };
    private const double ShutdownThreshold = .90;
    private const string SlideLabel = "下滑关机";
    private readonly bool preview, selfTest;
    private readonly Canvas scene = new() { Background = Brushes.Transparent };
    private readonly Grid slider = new() { Cursor = System.Windows.Input.Cursors.Hand, Background = Brushes.Transparent };
    private readonly TranslateTransform slideTransform = new();
    private const double MaskCornerRadius = 44;
    private readonly RectangleGeometry maskClip = new();
    private readonly ImageBrush glassSource;

    private readonly Border pressHighlight = new() { IsHitTestVisible = false, Opacity = 0 };
    private readonly Border releaseHighlight = new() { IsHitTestVisible = false, Opacity = 0 };
    private readonly Grid mask;
    private readonly TextBlock label = new();
    private readonly TextBlock testStatus = new();
    private double baseX, baseY, barWidth, barHeight, initialMaskHeight, maxTravel, pointerStart, dragStartOffset, dragOffset;
    private bool dragging, completed, entering = true, exiting;
    private int previewActivations;
    internal int ExitCode { get; private set; }

    public SlideWindow(BitmapSource snapshot, bool preview, bool selfTest, bool captureTest)
    {
        this.preview = preview; this.selfTest = selfTest;
        Title = "滑动关机"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        Left = 0; Top = 0; Width = SystemParameters.PrimaryScreenWidth; Height = SystemParameters.PrimaryScreenHeight;
        Topmost = true; ShowInTaskbar = preview; Background = Brushes.Black;
        scene.Width = Width; scene.Height = Height; UseLayoutRounding = true; SnapsToDevicePixels = true;
        scene.Children.Add(new WpfImage { Source = snapshot, Width = Width, Height = Height, Stretch = Stretch.Fill, IsHitTestVisible = false });
        mask = new Grid { Width = Width, Height = Height, IsHitTestVisible = false, Opacity = 0 };
        var surface = new Grid();
        surface.Children.Add(SlideFinish.Frost(snapshot, Width, Height));
        if (RenderCapability.Tier >= 0x20000 && RenderCapability.IsPixelShaderVersionSupported(3, 0))
        {
            try { matte = new EdgeEffect(snapshot, Width, Height); }
            catch (Exception ex) { Console.Error.WriteLine("Using software feather: " + ex.Message); }
        }
        if (matte != null) surface.Effect = matte;
        else
        {
            // Use the same flat tints and smooth feather on systems without ps_3_0.
            mask.Children.Add(new Border { Background = new SolidColorBrush(WpfColor.FromArgb(97, 8, 11, 18)) });
            surface.Children.Add(new Border { Background = new SolidColorBrush(WpfColor.FromArgb(117, 14, 18, 27)) });
            fallbackFade = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute };
            for (int i = 0; i <= 32; i++)
            {
                double u = i / 32d;
                byte alpha = (byte)Math.Round(255 * u * u * (3 - 2 * u));
                fallbackFade.GradientStops.Add(new GradientStop(WpfColor.FromArgb(alpha, 255, 255, 255), u));
            }
            surface.OpacityMask = fallbackFade;
            surface.Clip = maskClip;
        }
        mask.Children.Add(surface);
        if (matte == null)
        {
            fallbackShade = new Border { Background = new SolidColorBrush(WpfColor.FromRgb(3, 5, 10)), Opacity = 0 };
            mask.Children.Add(fallbackShade);
        }
        scene.Children.Add(mask);

        barWidth = Math.Min(260, Math.Max(200, Width - 64));
        barHeight = 64;
        initialMaskHeight = Math.Clamp(Height * .45, barHeight + 48, Height - 50);
        baseX = (Width - barWidth) / 2; baseY = initialMaskHeight - barHeight - 24;
        maxTravel = Height - initialMaskHeight;
        slider.Width = barWidth; slider.Height = barHeight; slider.RenderTransform = slideTransform; slider.Opacity = 0;
        Canvas.SetLeft(slider, baseX); Canvas.SetTop(slider, baseY);
        var shell = new Grid {
            IsHitTestVisible = false, RenderTransformOrigin = new System.Windows.Point(.5, .5),
            RenderTransform = spring.Scale
        };
        slider.Children.Add(shell);
        var outline = SlideFinish.Outline(barWidth, barHeight);
        var lens = new Grid { Clip = outline, IsHitTestVisible = false };
        // Clip after refraction to keep the texture sampler away from transparent corners.
        glassSource = new ImageBrush(snapshot) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
        var glass = new Border { Background = glassSource };
        // Keep the initial desktop crop pixel-sharp. Only the displaced UVs in
        // the glass shader need interpolation along the curved boundary.
        RenderOptions.SetBitmapScalingMode(glass, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetBitmapScalingMode(glassSource, BitmapScalingMode.NearestNeighbor);
        lens.Children.Add(glass);
        try
        {
            if (RenderCapability.Tier >= 0x20000)
            {
                lensEffect = new GlassEffect { Strength = .22, Aspect = barWidth / barHeight };
                glass.Effect = lensEffect;
            }
        }
        catch (Exception ex) { Console.Error.WriteLine("Glass refraction unavailable: " + ex.Message); }
        SlideFinish.AddLens(shell, lens, outline, lensEffect != null);
        pressHighlight.Background = touchLight;
        lens.Children.Add(pressHighlight);
        releaseHighlight.Background = new LinearGradientBrush(WpfColor.FromArgb(100, 205, 65, 76), WpfColor.FromArgb(155, 150, 39, 55), 90);
        lens.Children.Add(releaseHighlight);
        if (lensEffect == null) lens.Children.Add(SlideFinish.FallbackGlint(outline));
        var content = new Grid { IsHitTestVisible = false, Margin = new Thickness(5) };
        label.Text = SlideLabel; label.Foreground = Brushes.White; label.FontSize = 20; label.FontWeight = FontWeights.Normal;
        label.FontFamily = new FontFamily("Microsoft YaHei"); label.HorizontalAlignment = System.Windows.HorizontalAlignment.Center; label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(0, 0, 0, 8);
        label.Effect = new DropShadowEffect { Color = Colors.Black, ShadowDepth = .75, Direction = 270, BlurRadius = 3, Opacity = .34 };
        TextOptions.SetTextFormattingMode(label, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(label, TextRenderingMode.Grayscale);
        content.Children.Add(label);
        content.Children.Add(grip);
        slider.Children.Add(content); scene.Children.Add(slider);

        if (preview)
        {
            testStatus.Text = "预览模式 · 不会关机 · Esc 退出"; testStatus.Foreground = Brushes.White; testStatus.FontSize = 12;
            testStatus.Background = new SolidColorBrush(WpfColor.FromArgb(150,15,20,28)); testStatus.Padding = new Thickness(12,6,12,6);
            Canvas.SetLeft(testStatus, 24); Canvas.SetTop(testStatus, Height - 48); scene.Children.Add(testStatus);
        }
        UpdateOffset(0);
        Content = scene;
        Closed += (_, _) => StopLensAnimation();
        KeyDown += (_, e) => {
            if (e.Key != Key.Escape) return;
            if (completed) Close();
            else ExitAnimated();
            e.Handled = true;
        };
        scene.MouseLeftButtonDown += (_, e) => {
            var point = e.GetPosition(scene);
            if (entering || exiting) { e.Handled = true; return; }
            if (!TryBeginDrag(point)) { ExitAnimated(); e.Handled = true; return; }
            scene.CaptureMouse(); e.Handled = true;
        };
        scene.MouseMove += (_, e) => { if (dragging && e.LeftButton == MouseButtonState.Pressed) TrackPointer(e.GetPosition(scene)); };
        scene.MouseLeftButtonUp += (_, e) => { if (!dragging) return; TrackPointer(e.GetPosition(scene)); EndDrag(); scene.ReleaseMouseCapture(); e.Handled = true; };
        scene.LostMouseCapture += (_, _) => { if (dragging) CancelDrag(); };
        ContentRendered += (_, _) => {
            if (exiting) return;
            Console.WriteLine($"READY preview={preview}, shader={glass.Effect != null}, matte={matte != null}");
            if (captureTest) {
                TransitionPhase = 1;
                SaveSyntheticPreview();
                TransitionPhase = 0;
            }
            PlayTransition(1, () => {
                if (exiting) return;
                entering = false;
                StartBreathing();
            });
            if (selfTest) {
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(950) };
                timer.Tick += (_, _) => { timer.Stop(); RunSelfTest(); };
                timer.Start();
            }
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(SessionMessage);
    }

    private IntPtr SessionMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int endSessionCloseApp = 0x1;
        if (message != WmEndSession) return IntPtr.Zero;

        if (wParam == IntPtr.Zero)
        {
            if (completed) Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(ResetShutdownPending));
        }
        else if ((lParam.ToInt64() & endSessionCloseApp) != 0)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Close));
        }
        // Leave normal session termination to Windows; return without blocking it.
        return IntPtr.Zero;
    }

    // A single linear playhead drives both opacity and travel. Running it
    // backwards retraces even a partially completed entrance frame for frame.
    private void ApplyTransition()
    {
        double t = TransitionPhase;
        double remaining = 1 - t;
        reveal = 1 - remaining * remaining * remaining;
        mask.Opacity = slider.Opacity = Math.Min(1, t * TransitionMs / FadeMs);
        ApplyMotionOffset(MotionOffset);
    }

    private void PlayTransition(double target, Action finished)
    {
        double from = TransitionPhase;
        double ms = Math.Abs(target - from) * TransitionMs;
        if (ms == 0) { finished(); return; }
        var animation = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(ms));
        animation.Completed += (_, _) => finished();
        BeginAnimation(TransitionPhaseProperty, animation);
    }

    private void ExitAnimated()
    {
        if (exiting || completed) return;
        exiting = true; dragging = false;
        if (scene.IsMouseCaptured) scene.ReleaseMouseCapture();
        exitOffset = MotionOffset;
        StopReturn();
        BeginAnimation(MotionOffsetProperty, null);
        UpdateOffset(0);
        PlayTransition(0, () => {
            if (selfTest) {
                if (TransitionPhase > .01 || MotionOffset > .01 || slider.Opacity > .01 || mask.Opacity > .01) {
                    Console.Error.WriteLine("SELFTEST FAIL exit animation did not finish");
                    ExitCode = 1;
                    Close();
                    return;
                }
                Console.WriteLine("SELFTEST PASS: exit animation completed");
            }
            Close();
        });
    }

    private void UpdateOffset(double offset)
    {
        // A re-grab can happen while the return spring is above the resting line.
        dragOffset = Math.Clamp(offset, -PageReturn.MaxOvershoot, maxTravel);
        MotionOffset = dragOffset;
        ApplyMotionOffset(MotionOffset);
    }
    private void ApplyMotionOffset(double offset)
    {
        if (exiting) offset = exitOffset * reveal;
        var edgeY = Math.Max(MaskCornerRadius, initialMaskHeight * reveal + offset);
        slideTransform.Y = edgeY - initialMaskHeight;
        // Subtract the breathing range so the grip only grows during a pull.
        double progress = Math.Clamp((offset - BreathingDistance) / Math.Max(1, maxTravel * ShutdownThreshold - BreathingDistance), 0, 1);
        grip.Width = 30 + 46 * progress;
        grip.Opacity = .78 + .22 * progress;
        double travel = Math.Clamp((offset - BreathingDistance) / Math.Max(1, maxTravel - BreathingDistance), 0, 1);
        pull = travel * travel * (3 - 2 * travel);
        if (matte != null) matte.Shade = MaxShade * pull;
        if (fallbackShade != null) fallbackShade.Opacity = MaxShade * pull;
        if (lensEffect != null) lensEffect.Pull = pull;
        AlignLens();
        // Shrink the feather at the end of travel instead of sliding the fade
        // past a hard clip. At full travel even the last row and corners are covered.
        double remaining = Math.Max(0, Height - edgeY);
        double depth = Math.Clamp(remaining, .01, MaskFeatherDepth);
        double radius = Math.Min(remaining, MaskCornerRadius);
        maskClip.Rect = new Rect(0, -MaskCornerRadius, Width, edgeY + MaskCornerRadius);
        maskClip.RadiusX = maskClip.RadiusY = radius;
        if (matte != null) matte.Fade = new System.Windows.Media.Media3D.Point3D(edgeY, depth, radius);
        if (fallbackFade != null)
        {
            fallbackFade.StartPoint = new System.Windows.Point(0, edgeY);
            fallbackFade.EndPoint = new System.Windows.Point(0, edgeY - depth);
        }
    }

    private void AlignLens()
    {
        // Sample the expanded (or compressed) area, not a stretched copy of
        // the resting rectangle. The center stays fixed under the label.
        double w = barWidth * spring.Scale.ScaleX, h = barHeight * spring.Scale.ScaleY;
        glassSource.Viewbox = new Rect((baseX + slideTransform.X + (barWidth - w) * .5) / Width,
            (baseY + slideTransform.Y + (barHeight - h) * .5) / Height, w / Width, h / Height);
    }

    private void AnimateLens(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (lastFrame == now) return;
        double dt = lastFrame.HasValue ? (now - lastFrame.Value).TotalSeconds : 1.0 / 60;
        lastFrame = now;
        spring.Step(dt, dragging, pull, MotionOffset - lastLensOffset, pointerX - pointerStartX + initialSide);
        slideTransform.X = 22 * spring.Side;
        lastLensOffset = MotionOffset;
        if (dragging) UpdateContact();
        var contact = touchLight.Center;
        pressHighlight.Opacity = spring.Pressure;
        if (lensEffect != null)
        {
            lensEffect.Strength = .22 + .125 * spring.Tension;
            lensEffect.Contact = new System.Windows.Media.Media3D.Point4D(contact.X, contact.Y, spring.Pressure, spring.Side);
        }
        AlignLens();
        if (!dragging && spring.AtRest) StopLensAnimation();
    }

    private void StopLensAnimation()
    {
        CompositionTarget.Rendering -= AnimateLens;
        animatingLens = false;
        lastFrame = null;
    }

    private void CheckFeather()
    {
        var y = maskClip.Rect.Bottom;
        double depth = Math.Clamp(Height - y, .01, MaskFeatherDepth);
        if (matte != null && (Math.Abs(matte.Fade.X - y) > .01 || Math.Abs(matte.Fade.Y - depth) > .01 ||
            Math.Abs(matte.Fade.Z - maskClip.RadiusX) > .01)) throw new Exception("Shader feather detached from mask");
        if (fallbackFade != null && (Math.Abs(fallbackFade.StartPoint.Y - y) > .01 ||
            Math.Abs(fallbackFade.EndPoint.Y - y + depth) > .01)) throw new Exception("Software feather detached from mask");
    }
    private void StartBreathing(TimeSpan? resumeAt = null)
    {
        if (dragging || completed || exiting || !IsLoaded) return;
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        var animation = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(BreathingDistance, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.8)), ease));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(BreathingDistance, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2))));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.8)), ease));
        breathingClock = animation.CreateClock();
        ApplyAnimationClock(MotionOffsetProperty, breathingClock);
        if (resumeAt.HasValue)
            breathingClock.Controller!.SeekAlignedToLastTick(resumeAt.Value, TimeSeekOrigin.BeginTime);
    }
    private void UpdateContact()
    {
        double x = .5 + (pointerX - baseX - slideTransform.X - barWidth * .5) / (barWidth * spring.Scale.ScaleX);
        double y = .5 + (pointerY - baseY - slideTransform.Y - barHeight * .5) / (barHeight * spring.Scale.ScaleY);
        touchLight.GradientOrigin = touchLight.Center = new System.Windows.Point(Math.Clamp(x, .03, .97), Math.Clamp(y, .08, .92));
    }
    private void BeginDrag(System.Windows.Point point)
    {
        if (completed) return;
        var current = MotionOffset;
        pausedBreath = breathingClock?.CurrentTime;
        breathingClock = null;
        StopReturn();
        BeginAnimation(MotionOffsetProperty, null);
        UpdateOffset(current);
        dragStartOffset = dragOffset; pointerStart = pointerY = point.Y; dragging = true;
        pointerStartX = pointerX = point.X;
        initialSide = 115 * Math.Atanh(Math.Clamp(spring.Side, -.99, .99));
        UpdateContact();
        lastLensOffset = current;
        if (!animatingLens)
        {
            animatingLens = true;
            CompositionTarget.Rendering += AnimateLens;
        }
    }
    private bool TryBeginDrag(System.Windows.Point point)
    {
        var top = baseY + slideTransform.Y;
        // Keep the original hit area, plus any visible overshoot during a re-grab.
        double dx = Math.Abs(point.X - baseX - slideTransform.X - barWidth * .5);
        double dy = Math.Abs(point.Y - top - barHeight * .5);
        bool onSlider = dx <= barWidth * .5 * Math.Max(1, spring.Scale.ScaleX)
                     && dy <= barHeight * .5 * Math.Max(1, spring.Scale.ScaleY);
        if (onSlider) BeginDrag(point);
        return onSlider;
    }
    private void TrackPointer(System.Windows.Point point)
    {
        if (!dragging) return;
        pointerX = point.X;
        MoveDrag(point.Y);
    }
    private void MoveDrag(double y)
    {
        if (!dragging) return;
        pointerY = y;
        UpdateOffset(Math.Max(Math.Min(0, dragStartOffset), dragStartOffset + (y - pointerStart)));
        bool ready = dragOffset >= maxTravel * ShutdownThreshold;
        string nextLabel = ready ? "松开以关机" : SlideLabel;
        if (label.Text == nextLabel) return;
        label.Text = nextLabel;
        releaseHighlight.BeginAnimation(OpacityProperty, new DoubleAnimation(ready ? 1 : 0, TimeSpan.FromMilliseconds(120)));
    }
    private void StopReturn()
    {
        // Replacing an animation on a property does not necessarily prevent
        // its detached clock from raising Completed later.
        if (returnClock == null) return;
        returnClock.Completed -= FinishReturn;
        returnClock.Controller?.Remove();
        returnClock = null;
    }
    private void FinishReturn(object? sender, EventArgs e)
    {
        if (sender != returnClock) return;
        StopReturn();
        StartBreathing();
    }
    private void CancelDrag()
    {
        dragging = false;
        var oldOffset = MotionOffset;
        StopReturn();
        label.Text = SlideLabel;
        releaseHighlight.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(120)));
        var phase = pausedBreath;
        pausedBreath = null;
        dragOffset = 0;
        if (phase.HasValue && oldOffset >= 0 && oldOffset <= BreathingDistance &&
            Math.Abs(oldOffset - dragStartOffset) <= 4)
        {
            // A sideways drag often drifts a few pixels vertically. Resume at
            // the matching position on the same half of the sine cycle.
            if (Math.Abs(oldOffset - dragStartOffset) >= .01)
            {
                double time = 1.8 * Math.Acos(1 - 2 * oldOffset / BreathingDistance) / Math.PI;
                phase = TimeSpan.FromSeconds(phase.Value.TotalSeconds < 1.8 ? time : 3.8 - time);
            }
            StartBreathing(phase);
            return;
        }
        if (Math.Abs(oldOffset) < .01) { StartBreathing(); return; }
        var returning = new PageReturn(oldOffset, maxTravel);
        var animation = new DoubleAnimation(oldOffset, 0, returning.Duration) { EasingFunction = returning };
        if (selfTest) Console.WriteLine($"RETURN from={oldOffset:F1} duration={returning.Duration.TotalMilliseconds:F1}");
        returnClock = animation.CreateClock();
        returnClock.Completed += FinishReturn;
        ApplyAnimationClock(MotionOffsetProperty, returnClock);
    }
    private void EndDrag()
    {
        if (!dragging) return;
        if (dragOffset < maxTravel * ShutdownThreshold) { CancelDrag(); return; }
        dragging = false;
        if (preview) { previewActivations++; testStatus.Text = "预览成功 · 电脑不会关机"; CancelDrag(); return; }
        RequestShutdown(NativeShutdown.RequestPowerOff);
    }

    private void RequestShutdown(Action requestPowerOff)
    {
        completed = true;
        try
        {
            ShowShutdownPending();
            requestPowerOff();
            }
        catch (Exception ex)
        {
            ResetShutdownPending();
            System.Windows.MessageBox.Show(this, "无法发起关机：" + ex.Message);
        }
    }

    private void ResetShutdownPending()
    {
        if (!completed || !IsVisible) return;
        completed = false;
        slider.Cursor = System.Windows.Input.Cursors.Hand;
        CancelDrag();
    }
    private void ShowShutdownPending()
    {
        UpdateOffset(maxTravel);
        label.Text = "正在关机…";
        slider.Cursor = System.Windows.Input.Cursors.Arrow;
    }
    private void CheckLensAlignment()
    {
        Rect sample = glassSource.Viewbox;
        if (Math.Abs((sample.X + sample.Width * .5) * Width - Width * .5 - slideTransform.X) > .01 ||
            Math.Abs((sample.Y + sample.Height * .5) * Height - (baseY + slideTransform.Y + barHeight * .5)) > .01 ||
            Math.Abs(sample.Width * Width - barWidth * spring.Scale.ScaleX) > .01 ||
            Math.Abs(sample.Height * Height - barHeight * spring.Scale.ScaleY) > .01)
            throw new Exception("Glass sample detached from its deformed bounds");
    }

    private async void RunSelfTest()
    {
        try
        {
            if (!preview) throw new Exception("Self-test must use preview mode");
            if (MotionOffset < .1 || MotionOffset > BreathingDistance + .1) throw new Exception("Idle breathing did not advance");
            if (Math.Abs(maskClip.Rect.Bottom - (initialMaskHeight + MotionOffset)) > .01 || Math.Abs(glassSource.Viewbox.Y * Height - (baseY + MotionOffset)) > .01) throw new Exception("Idle elements not synchronized");
            CheckFeather();
            if (pull != 0 || !spring.AtRest) throw new Exception("Idle breathing changed shade or lens");
            if (maskClip.RadiusX != MaskCornerRadius || maskClip.RadiusY != MaskCornerRadius) throw new Exception("Idle corners not rounded");
            var restingOffset = MotionOffset;
            var sliderHit = scene.InputHitTest(new System.Windows.Point(baseX + barWidth / 2, baseY + restingOffset + barHeight / 2));
            if (sliderHit != slider) throw new Exception("Slider is not hit-testable: " + sliderHit?.GetType().FullName);
            var blankHit = scene.InputHitTest(new System.Windows.Point(10, Height / 2));
            if (blankHit != scene) throw new Exception("Background cancellation area is not hit-testable");
            if (!TryBeginDrag(new System.Windows.Point(baseX + barWidth / 2, baseY + restingOffset + barHeight / 2)) || !dragging) throw new Exception("Slider center did not start a drag");
            if (Math.Abs(MotionOffset - restingOffset) > .1) throw new Exception("Slider jumped when drag started");
            if (TryBeginDrag(new System.Windows.Point(10, Height / 2))) throw new Exception("Blank area started a drag");
            var testStart = pointerStart;
            await Task.Delay(160);
            CheckLensAlignment();
            if (spring.Scale.ScaleX >= .99 || spring.Scale.ScaleY >= .99) throw new Exception("Missing press compression");
            foreach (int direction in new[] { -1, 1 })
            {
                TrackPointer(new System.Windows.Point(Width * .5 + 105 * direction, testStart));
                await Task.Delay(200);
                CheckLensAlignment();
                if (direction * slideTransform.X < 10 || direction * (touchLight.Center.X - .5) < .22 ||
                    Math.Abs(MotionOffset - restingOffset) > .01 || pull != 0 || label.Text != SlideLabel)
                    throw new Exception("Horizontal feedback changed vertical progress or lost contact");
            }
            double minX = 0;
            void SampleSide(object? sender, EventArgs e) => minX = Math.Min(minX, slideTransform.X);
            CompositionTarget.Rendering += SampleSide;
            try
            {
                EndDrag();
                if (Math.Abs(MotionOffset - restingOffset) > .1)
                    throw new Exception("Horizontal release disturbed breathing position");
                await Task.Delay(1050);
            }
            finally { CompositionTarget.Rendering -= SampleSide; }
            Console.WriteLine($"REBOUND horizontal min={minX:F2} DIP");
            if (minX > -.5 || minX < -4) throw new Exception("Lateral spring overshoot out of range");
            if (!spring.AtRest || slideTransform.X != 0 || previewActivations != 0 || pressHighlight.Opacity != 0)
                throw new Exception("Horizontal release failed to return to idle");
            Console.WriteLine("SELFTEST PASS: lateral pressure, bounds, return and unchanged vertical progress");
            restingOffset = MotionOffset;
            testStart = baseY + restingOffset + barHeight * .5;
            if (!TryBeginDrag(new System.Windows.Point(Width * .5, testStart))) throw new Exception("Re-grab failed");
            MoveDrag(testStart + maxTravel * .4);
            await Task.Delay(180);
            if (spring.Scale.ScaleY <= 1.01 || pull <= .15 || pull >= .6) throw new Exception("Pull feedback failed");
            CheckLensAlignment();
            if (Math.Abs(maskClip.Rect.Bottom - (initialMaskHeight + restingOffset + maxTravel * .4)) > .01) throw new Exception("Mask does not follow slider");
            if (Math.Abs(maskClip.Rect.Bottom - (baseY + slideTransform.Y + barHeight + 24)) > .01) throw new Exception("Slider detached from mask edge");
            CheckFeather();
            EndDrag();
            if (previewActivations != 0 || dragOffset != 0) throw new Exception("Short drag failed");
            await Task.Delay(160);
            var returningOffset = MotionOffset;
            if (returningOffset < .16 * maxTravel) throw new Exception("Page returned too abruptly");
            await Task.Delay(320);
            var apex = MotionOffset;
            Console.WriteLine($"REBOUND vertical offset at ~160ms={returningOffset:F2}, near apex={apex:F2} DIP");
            if (apex >= -1 || apex < -PageReturn.MaxOvershoot - .01)
                throw new Exception("Missing or excessive vertical spring overshoot");
            CheckLensAlignment();
            CheckFeather();
            var grab = new System.Windows.Point(Width * .5, baseY + apex + barHeight * .5);
            if (!TryBeginDrag(grab) || Math.Abs(MotionOffset - apex) > .01) throw new Exception("Re-grab jumped at apex");
            TrackPointer(grab);
            if (Math.Abs(MotionOffset - apex) > .01) throw new Exception("Stationary re-grab jumped");
            MoveDrag(grab.Y + maxTravel * .55);
            if (Math.Abs(MotionOffset - apex - maxTravel * .55) > .01) throw new Exception("Re-grab lost motion");
            double minY = 0;
            int samples = 0;
            void SamplePage(object? sender, EventArgs e)
            {
                minY = Math.Min(minY, MotionOffset);
                samples++;
            }
            CompositionTarget.Rendering += SamplePage;
            try { EndDrag(); await Task.Delay(1200); }
            finally { CompositionTarget.Rendering -= SamplePage; }
            Console.WriteLine($"REBOUND frames={samples} minY={minY:F2} current={MotionOffset:F2} breath={breathingClock?.CurrentTime} activations={previewActivations}");
            if (minY >= -1 || minY < -PageReturn.MaxOvershoot - .01 || breathingClock == null ||
                MotionOffset <= 0 || MotionOffset > BreathingDistance || previewActivations != 0)
                throw new Exception("Rebound did not settle into breathing");
            Console.WriteLine($"SELFTEST PASS: interruptible page spring, minimum {minY:F2} DIP, breathing resumed");
            CheckLensAlignment();
            if (!spring.AtRest || animatingLens || pull > .001) throw new Exception("Lens or shade failed to settle");
            Console.WriteLine("SELFTEST PASS: press compression, stretch, sample alignment and shade recovery");
            BeginDrag(new System.Windows.Point(Width * .5, 0)); MoveDrag(maxTravel);
            if (Math.Abs((matte?.Shade ?? fallbackShade!.Opacity) - MaxShade) > .001) throw new Exception("Missing final shade");
            if (label.Text != "松开以关机") throw new Exception("The slider did not indicate the release threshold");
            if (Math.Abs(maskClip.Rect.Bottom - Height) > .01) throw new Exception("Mask does not cover screen at the bottom");
            CheckFeather();
            if (maskClip.RadiusX > .01 || maskClip.RadiusY > .01) throw new Exception("Full-screen corners not covered");
            EndDrag();
            if (previewActivations != 1 || dragOffset != 0) throw new Exception("Complete drag failed");
            StopReturn();
            BeginAnimation(MotionOffsetProperty, null);
            RequestShutdown(static () => { });
            // These messages target only this preview window. No system shutdown is requested.
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (SendTestMessage(hwnd, WmQueryEndSession, IntPtr.Zero, IntPtr.Zero) == IntPtr.Zero)
                throw new Exception("Overlay rejected the session query");
            await Task.Delay(350);
            if (!IsVisible || !completed || Math.Abs(maskClip.Rect.Bottom - Height) > .01 || label.Text != "正在关机…")
                throw new Exception("Overlay did not stay visible after the shutdown request");
            SendTestMessage(hwnd, WmEndSession, IntPtr.Zero, IntPtr.Zero);
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (completed) throw new Exception("Overlay did not recover after a canceled shutdown");
            Console.WriteLine("SELFTEST PASS: overlay stays open after request and recovers after cancellation");
            var resumeTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1350) };
            resumeTimer.Tick += (_, _) => {
                resumeTimer.Stop();
                try {
                    if (MotionOffset < .1 || MotionOffset > BreathingDistance + .1) throw new Exception("Breathing did not resume after rebound");
                    if (Math.Abs(maskClip.Rect.Bottom - (initialMaskHeight + MotionOffset)) > .01 || Math.Abs(glassSource.Viewbox.Y * Height - (baseY + MotionOffset)) > .01) throw new Exception("Resumed animation is not synchronized");
                    CheckFeather();
                    Console.WriteLine("SELFTEST PASS: idle breathing synchronized; no jump on drag; mask follows slider; rebound resumes breathing; preview safe");
                    ExitAnimated();
                } catch (Exception ex) { Console.Error.WriteLine("SELFTEST FAIL " + ex); ExitCode = 1; Close(); }
            };
            resumeTimer.Start();
        }
        catch (Exception ex) { Console.Error.WriteLine("SELFTEST FAIL " + ex); ExitCode = 1; Close(); }
    }
    private void SaveSyntheticPreview()
    {
        void Save(string name)
        {
            var render = new RenderTargetBitmap((int)Width, (int)Height, 96, 96, PixelFormats.Pbgra32);
            render.Render(scene);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(render));
            using var output = File.Create(System.IO.Path.Combine(AppContext.BaseDirectory, name));
            png.Save(output);
        }
        Save("synthetic-preview.png");
        UpdateOffset(maxTravel * .55);
        scene.UpdateLayout();
        Save("synthetic-preview-drag.png");
        UpdateOffset(0);
    }
}

