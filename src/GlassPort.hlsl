// Port of selected liquidDX11 shader techniques to WPF ps_3_0.
// Source: https://github.com/poncippg-spec/liquidDX11
// File: examples/example_win32_directx11/src/glass/shaders.h
// The project README identifies its original application code as MIT licensed.
// See accompanying liquidDX11-LICENSE.txt and GlassPort-NOTICE.txt.
// Rounded-rectangle distance and edge refraction are adapted from kGlassHLSL.
// All shape values are normalized by panel half-height.
sampler2D Source : register(s0);
float Aspect : register(c0);   // panel width / height
float Strength : register(c1); // displacement in normalized vertical coordinates
float Pull : register(c2); // progress through the pull
float4 Contact : register(c3); // local UV, simulated pressure, signed horizontal spring

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float aspect = max(Aspect, 1.0);
    float2 axes = float2(aspect, 1.0);
    float2 p = (uv * 2.0 - 1.0) * axes;
    // Same curve as SlideFinish.Outline: u^3 + y^2 = 1. Both derivatives
    // of u^3 vanish at the join, so the glint turns smoothly off the flat.
    float u = max(0.0, (abs(p.x) - aspect + 1.5) / 1.5);
    float2 grad = float2(sign(p.x) * u * u, p.y);
    float len = max(0.0001, length(grad));
    float2 n = grad / len;
    float depth = saturate(1.0 - sqrt(u*u*u + p.y*p.y));
    float bevel = 1.0 - smoothstep(0.0, 0.53, depth);
    float tension = saturate((Strength - 0.22) * 8.0);
    // A fingertip creates a shallow depression with a raised meniscus.
    // Follow the local contact point, never slide the entire texture.
    float2 delta = (uv - Contact.xy) * axes;
    float dist2 = dot(delta, delta);
    float dent = Contact.z * exp2(-3.9 * dist2);
    float side = Contact.w * n.x;
    // Snell's law for the sloped lip (air to glass, n = 1.50). The flat
    // interior has zero slope and therefore no optical displacement.
    float slope = bevel * (1.35 + 0.16 * side + 0.16 * dent);
    float cosI = rsqrt(1.0 + slope * slope);
    float sinI = slope * cosI;
    float sinT = sinI / 1.50;
    float cosT = sqrt(1.0 - sinT * sinT);
    float tanDelta = (sinI * cosT - cosI * sinT) / (cosI * cosT + sinI * sinT);
    float bend = tanDelta * (0.103 + Strength * 0.34);
    float2 at = uv + (delta * dent * 0.085 - n * bend) / axes;
    // Use the screen-aligned crop from AlignLens. Never scale the whole
    // desktop into a lens-sized sampler. No blur underneath the caption.
    float4 c = tex2D(Source, saturate(at));

    // Transmitted light follows the dimming desktop, while glints stay bright.
    float focus = 1.0 - smoothstep(0.14, 0.49, abs(uv.x - 0.5));
    float luma = dot(c.rgb, float3(0.2126, 0.7152, 0.0722));
    c.rgb *= (1.0 - Pull * 0.43) / (1.0 + luma * (0.57 + 0.32 * focus));
    float2 light = normalize(lerp(float2(-0.65, -0.76), float2(-0.96, -0.28), tension));
    float key = saturate(dot(n, light));
    float fill = saturate(dot(n, -light));
    float shine = pow(key, 4) * 0.60 + pow(fill, 5) * 0.48;
    // A single highlight that fades continuously inward, with no dark trough
    // or secondary ring. Keep it on the same contour at every press depth.
    float lip = exp2(-38.0 * depth);
    float reflection = (0.29 + shine * 0.98) * lip + shine * 0.15 * bevel;
    float nearRim = Contact.z * exp2(-2.5 * delta.x * delta.x);
    float facing = saturate(0.58 + dot(n, (Contact.xy - 0.5) * 1.65));
    reflection += nearRim * (0.47 * lip + 0.18 * bevel) * facing
                + saturate(side) * (0.24 * lip + 0.14 * bevel)
                + 0.11 * dent * saturate(delta.x * -0.9 + delta.y * 1.7);
    c.rgb = lerp(c.rgb, float3(0.93, 0.97, 1.0) * c.a, saturate(reflection));
    return c;
}
