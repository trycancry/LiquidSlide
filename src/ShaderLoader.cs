using System.Windows.Media.Effects;

internal static class ShaderLoader
{
    internal static PixelShader Load(string name)
    {
        using var stream = typeof(ShaderLoader).Assembly.GetManifestResourceStream(name)
            ?? throw new System.IO.FileNotFoundException(name);
        var shader = new PixelShader();
        shader.SetStreamSource(stream);
        return shader;
    }
}
