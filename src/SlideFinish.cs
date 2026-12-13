using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using ShapePath = System.Windows.Shapes.Path;

internal static class SlideFinish
{
    private static LinearGradientBrush Gradient(Point from, Point to, params (double At, uint Argb)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = from, EndPoint = to };
        foreach (var (at, value) in stops)
            brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(value >> 24),
                (byte)(value >> 16), (byte)(value >> 8), (byte)value), at));
        brush.Freeze();
        return brush;
    }

    // Mirror the outside of the screenshot so the blur never samples transparent
    // pixels at the top or sides. Keep the image registered with the desktop.
    public static UIElement Frost(BitmapSource source, double width, double height)
    {
        const double pad = 48;
        var surface = new Canvas { ClipToBounds = true };
        var image = new Border {
            Width = width + 2 * pad, Height = height + 2 * pad,
            Background = new ImageBrush(source) {
                ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(pad, pad, width, height),
                TileMode = TileMode.FlipXY, Stretch = Stretch.Fill
            },
            Effect = new BlurEffect { Radius = 46, RenderingBias = RenderingBias.Performance }
        };
        Canvas.SetLeft(image, -pad);
        Canvas.SetTop(image, -pad);
        surface.Children.Add(image);
        return surface;
    }

    // The end caps follow u^3 + v^2 = 1 (see GlassPort). A uniform cubic
    // B-spline gives C2 joins. Three collinear controls at either end make
    // both the tangent horizontal and the curvature zero at the straight.
    public static Geometry Outline(double width, double height)
    {
        const int count = 32;
        double r = height * .5, reach = 1.5 * r;
        System.Windows.Vector Sample(int i)
        {
            double t = Math.PI * i / count, u = Math.Sin(t);
            double v = -Math.Cos(t) * Math.Sqrt(1 + u * u / (1 + u));
            return new System.Windows.Vector(reach * u, r * v);
        }
        var controls = new System.Windows.Vector[count + 3];
        for (int i = 0; i <= count; i++)
        {
            // Compensate for the spline's averaging of neighboring controls.
            var p = (8 * Sample(i) - Sample(i - 1) - Sample(i + 1)) / 6;
            if (i <= 1) p.Y = -r;
            if (i >= count - 1) p.Y = r;
            if (i == 0 || i == count) p.X = 0;
            controls[i + 1] = p;
        }
        // The reflected end control puts the last knot exactly on the flat.
        controls[count + 2] = 2 * controls[count + 1] - controls[count];
        var outline = new StreamGeometry();
        using (var ctx = outline.Open())
        {
            ctx.BeginFigure(new Point(reach, 0), true, true);
            foreach (int sign in new[] { 1, -1 })
            {
                var origin = new Point(sign > 0 ? width - reach : reach, r);
                ctx.LineTo(origin + sign * controls[1], true, true);
                for (int i = 1; i <= count; i++)
                {
                    var p = controls[i];
                    var q = controls[i + 1];
                    var a = (2 * p + q) / 3;
                    var b = (p + 2 * q) / 3;
                    var end = (p + 4 * q + controls[i + 2]) / 6;
                    ctx.BezierTo(origin + sign * a, origin + sign * b, origin + sign * end, true, true);
                }
            }
        }
        outline.Freeze();
        return outline;
    }

    public static void AddLens(Grid shell, Grid glass, Geometry outline, bool shaderActive)
    {
        shell.Children.Add(new ShapePath {
            Data = outline, IsHitTestVisible = false,
            Fill = new SolidColorBrush(Color.FromArgb(61, 5, 9, 19)),
            RenderTransform = new TranslateTransform(0, 5),
            Effect = new BlurEffect { Radius = 21, RenderingBias = RenderingBias.Performance }
        });
        shell.Children.Add(glass);
        // The GPU handles transmission and the single specular edge. The
        // software path uses a uniform tint and a single vector stroke.
        if (!shaderActive)
            glass.Children.Add(new Border {
                Background = new SolidColorBrush(Color.FromArgb(125, 17, 24, 32))
            });
        glass.Children.Add(new Border {
            IsHitTestVisible = false,
            Background = Gradient(new Point(.49, 0), new Point(.51, 1),
                (0, 0x27F5FAFF), (.32, 0x14E4F1FF), (.73, 0x0CCEE5FF), (1, 0x19D7E9FF))
        });
    }

    public static ShapePath FallbackGlint(Geometry outline) => new ShapePath {
        Data = outline, StrokeThickness = 1.5,
        Stroke = Gradient(new Point(0, .15), new Point(1, .85),
            (0, 0x54D3E2FF), (.10, 0xA5FCFEFF), (.34, 0x40E6F5FF),
            (.63, 0x1DD6E2FF), (.91, 0x8FEAF5FF), (1, 0x45D3DCFF)),
        IsHitTestVisible = false
    };
}
