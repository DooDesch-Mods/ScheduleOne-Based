// Shared helpers of the Based cursed looks.
//
// Plain CG on UnityCG.cginc, no URP HLSL includes: the game's URP package version is not pinnable, and URP
// draws a pass tagged SRPDefaultUnlit. The looks are unlit; the cheap fixed shading below only keeps forms
// readable in a dark cellar.
#ifndef BASED_CURSED_COMMON
#define BASED_CURSED_COMMON

#include "UnityCG.cginc"

float hash11(float n)
{
    return frac(sin(n * 127.1) * 43758.5453);
}

float hash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float noise2(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash21(i);
    float b = hash21(i + float2(1, 0));
    float c = hash21(i + float2(0, 1));
    float d = hash21(i + float2(1, 1));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

float fbm(float2 p)
{
    float v = 0.0;
    float a = 0.5;
    for (int k = 0; k < 4; k++)
    {
        v += a * noise2(p);
        p = p * 2.03 + 11.7;
        a *= 0.5;
    }
    return v;
}

// 0.55 on the underside to 1.0 on the top face; the same for every look.
float FakeShade(float3 worldNormal)
{
    float up = dot(normalize(worldNormal), normalize(float3(0.35, 0.85, 0.4)));
    return 0.55 + 0.45 * saturate(up * 0.5 + 0.5);
}

// 4x4 ordered dither threshold for a pixel, in (0, 1).
float Bayer4(float2 pixel)
{
    const float m[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
    int2 i = int2(fmod(floor(pixel), 4.0));
    return (m[i.y * 4 + i.x] + 0.5) / 16.0;
}

// Object-to-world scale per axis, so a pattern keeps its size on a scaled object.
float3 ObjectScale()
{
    return float3(
        length(float3(unity_ObjectToWorld._m00, unity_ObjectToWorld._m10, unity_ObjectToWorld._m20)),
        length(float3(unity_ObjectToWorld._m01, unity_ObjectToWorld._m11, unity_ObjectToWorld._m21)),
        length(float3(unity_ObjectToWorld._m02, unity_ObjectToWorld._m12, unity_ObjectToWorld._m22)));
}

#endif
