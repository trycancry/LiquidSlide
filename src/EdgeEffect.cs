using System;
using System.IO;
using System.Windows.Media.Media3D;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

// A single, screen-aligned blend. The two samples always have the same coordinates.
internal sealed class EdgeEffect : ShaderEffect
{
    private static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty("Input", typeof(EdgeEffect), 0);
    private static readonly DependencyProperty DesktopProperty =
        RegisterPixelShaderSamplerProperty("Desktop", typeof(EdgeEffect), 1);
    private static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        "SurfaceSize", typeof(System.Windows.Point), typeof(EdgeEffect),
        new UIPropertyMetadata(new System.Windows.Point(1, 1), PixelShaderConstantCallback(0)));
    private static readonly DependencyProperty FadeProperty = DependencyProperty.Register(
        "Fade", typeof(Point3D), typeof(EdgeEffect),
        new UIPropertyMetadata(new Point3D(1, 1, 1), PixelShaderConstantCallback(1)));
    private static readonly DependencyProperty ShadeProperty = DependencyProperty.Register(
        "Shade", typeof(double), typeof(EdgeEffect), new UIPropertyMetadata(0d, PixelShaderConstantCallback(2)));

    public EdgeEffect(BitmapSource snapshot, double width, double height)
    {
        PixelShader = ShaderLoader.Load("Edge.ps");
        var desktop = new ImageBrush(snapshot) { Stretch = Stretch.Fill };
        desktop.Freeze();
        SetValue(DesktopProperty, desktop);
        SetValue(SizeProperty, new System.Windows.Point(width, height));
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(DesktopProperty);
        UpdateShaderValue(SizeProperty);
        UpdateShaderValue(FadeProperty);
        UpdateShaderValue(ShadeProperty);
    }

    public Point3D Fade { get => (Point3D)GetValue(FadeProperty); set => SetValue(FadeProperty, value); }
    public double Shade { get => (double)GetValue(ShadeProperty); set => SetValue(ShadeProperty, value); }
}

