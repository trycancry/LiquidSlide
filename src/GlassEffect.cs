using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

public sealed class GlassEffect : ShaderEffect {
    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(GlassEffect), 0, SamplingMode.Bilinear);
    public static readonly DependencyProperty AspectProperty = DependencyProperty.Register("Aspect", typeof(double), typeof(GlassEffect), new UIPropertyMetadata(1.0, PixelShaderConstantCallback(0)));
    public static readonly DependencyProperty StrengthProperty = DependencyProperty.Register("Strength", typeof(double), typeof(GlassEffect), new UIPropertyMetadata(0.014, PixelShaderConstantCallback(1)));
    public System.Windows.Media.Brush Input { get { return (System.Windows.Media.Brush)GetValue(InputProperty); } set { SetValue(InputProperty, value); } }
    public double Aspect { get { return (double)GetValue(AspectProperty); } set { SetValue(AspectProperty, value); } }
    public double Strength { get { return (double)GetValue(StrengthProperty); } set { SetValue(StrengthProperty, value); } }
    private static readonly DependencyProperty PullProperty = DependencyProperty.Register(
        "Pull", typeof(double), typeof(GlassEffect), new UIPropertyMetadata(0d, PixelShaderConstantCallback(2)));
    public double Pull { get => (double)GetValue(PullProperty); set => SetValue(PullProperty, value); }
    private static readonly DependencyProperty ContactProperty = DependencyProperty.Register(
        "Contact", typeof(Point4D), typeof(GlassEffect), new UIPropertyMetadata(new Point4D(.5, .5, 0, 0), PixelShaderConstantCallback(3)));
    public Point4D Contact { get => (Point4D)GetValue(ContactProperty); set => SetValue(ContactProperty, value); }
    public GlassEffect() {
        PixelShader = ShaderLoader.Load("Glass.ps");
        UpdateShaderValue(InputProperty); UpdateShaderValue(AspectProperty); UpdateShaderValue(StrengthProperty);
        UpdateShaderValue(PullProperty);
        UpdateShaderValue(ContactProperty);
    }
}

