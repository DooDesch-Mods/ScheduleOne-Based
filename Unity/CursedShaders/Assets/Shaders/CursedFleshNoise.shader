// FleshNoise: a flesh-coloured vertical gradient under animated TV noise. The noise lives in screen pixels,
// is smeared sideways like an analog signal, and is sampled at a per-channel offset so it fringes red and
// blue. A bright band rolls down the picture.
Shader "Based/Cursed/FleshNoise"
{
    Properties
    {
        _FleshLow ("Flesh, low", Color) = (0.55, 0.22, 0.20, 1)
        _FleshHigh ("Flesh, high", Color) = (0.88, 0.60, 0.50, 1)
        _GradientScale ("Gradient per metre", Range(0.1, 4)) = 1
        _NoiseAmount ("Noise amount", Range(0, 1)) = 0.45
        _Fps ("Noise frames per second", Range(1, 60)) = 18
        _Grain ("Grain size (px)", Range(1, 6)) = 2
        _Smear ("Sideways smear (cells)", Range(1, 12)) = 5
        _Offset ("RGB offset (cells)", Range(0, 8)) = 3
        _Brightness ("Brightness", Range(0, 2)) = 0.9
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "FleshNoise"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Back
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "CursedCommon.cginc"

            float4 _FleshLow;
            float4 _FleshHigh;
            float _GradientScale;
            float _NoiseAmount;
            float _Fps;
            float _Grain;
            float _Smear;
            float _Offset;
            float _Brightness;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float height : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.height = v.vertex.y * ObjectScale().y * _GradientScale + 0.5;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            float TvNoise(float2 cell, float frame)
            {
                return hash21(float2(floor(cell.x / _Smear), cell.y) + frame * 17.13);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float frame = floor(_Time.y * _Fps);
                float2 cell = floor(i.pos.xy / _Grain);

                float3 noise = float3(
                    TvNoise(cell - float2(_Offset, 0), frame),
                    TvNoise(cell, frame),
                    TvNoise(cell + float2(_Offset, 0), frame));

                // The rolling band lifts the picture where it passes.
                float band = frac(i.pos.y / _ScreenParams.y * 0.8 - _Time.y * 0.15);
                float roll = smoothstep(0.0, 0.08, band) * (1.0 - smoothstep(0.08, 0.3, band));

                float3 flesh = lerp(_FleshLow.rgb, _FleshHigh.rgb, saturate(i.height));
                flesh *= FakeShade(i.worldNormal);
                float amount = saturate(_NoiseAmount + roll * 0.25);
                float3 col = lerp(flesh, noise * float3(1.0, 0.85, 0.8), amount);
                col += roll * 0.08;
                return fixed4(col * _Brightness, 1);
            }
            ENDCG
        }
    }
}
