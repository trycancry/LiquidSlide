// The blurred surface and desktop share the same UVs. Do the compositing in
// floating point before the single output quantization, including at the seam.
sampler2D Frost : register(s0);
sampler2D Desktop : register(s1);
float2 SurfaceSize : register(c0);
float3 Fade : register(c1); // bottom, feather depth, corner radius in DIPs
float Shade : register(c2);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = uv * SurfaceSize;
    float side = min(p.x, SurfaceSize.x - p.x);
    float x = max(Fade.z - side, 0.0);
    float corner = Fade.z - sqrt(max(0.0, Fade.z * Fade.z - x * x));
    float amount = smoothstep(0.0, Fade.y, Fade.x - corner - p.y);

    float3 sharp = lerp(tex2D(Desktop, uv).rgb, float3(8, 11, 18) / 255.0, 0.38);
    float3 soft = lerp(tex2D(Frost, uv).rgb, float3(14, 18, 27) / 255.0, 0.46);
    // Both sides of the feather darken together, before final dithering.
    float3 rgb = lerp(lerp(sharp, soft, amount), float3(3, 5, 10) / 255.0, Shade);

    // Screen-anchored, monochrome interleaved gradient noise. Never animate the
    // grain with the pull, and leave the clear desktop below the edge untouched.
    float noise = frac(52.9829189 * frac(dot(floor(p), float2(0.06711056, 0.00583715)))) - 0.5;
    rgb += noise * (1.4 / 255.0) * smoothstep(0.0, 0.14, amount);
    return float4(rgb, 1.0);
}
