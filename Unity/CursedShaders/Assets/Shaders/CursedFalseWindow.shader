// FalseWindow: the picture is looked up by screen position, not by the object's UVs. Walk around the object
// and the picture stays where it is on the screen, as if the object were a hole in front of a fixed backdrop.
// Without a texture the backdrop is a night street in rain; with UseTexture set it is _MainTex.
Shader "Based/Cursed/FalseWindow"
{
    Properties
    {
        _MainTex ("Picture", 2D) = "white" {}
        _UseTexture ("Use texture (0 = night street)", Range(0, 1)) = 0
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Scale ("Picture scale", Range(0.2, 4)) = 1
        _Drift ("Drift speed", Range(0, 0.2)) = 0.02
        _Scanlines ("Scanlines", Range(0, 1)) = 0.15
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "FalseWindow"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Back
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "CursedCommon.cginc"

            sampler2D _MainTex;
            float _UseTexture;
            float4 _Color;
            float _Scale;
            float _Drift;
            float _Scanlines;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 screen : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.screen = ComputeScreenPos(o.pos);
                return o;
            }

            float3 NightStreet(float2 uv)
            {
                float t = _Time.y * _Drift;
                float3 sky = lerp(float3(0.10, 0.12, 0.17), float3(0.02, 0.03, 0.06), saturate(uv.y * 1.3));
                sky += fbm(uv * 3.0 + float2(t, 0)) * 0.10;

                // Skyline with lit windows.
                float skyline = 0.22 + 0.14 * noise2(float2(uv.x * 5.0, 3.1)) + 0.06 * hash11(floor(uv.x * 9.0));
                float building = 1.0 - smoothstep(skyline - 0.004, skyline, uv.y);
                float2 cell = floor(uv * float2(46.0, 80.0));
                float lit = step(0.84, hash21(cell)) * step(0.35, frac(uv.x * 46.0)) * step(0.3, frac(uv.y * 80.0));
                float flicker = 0.75 + 0.25 * sin(_Time.y * (1.0 + hash21(cell + 4.0) * 5.0) + hash21(cell) * 20.0);
                float3 wall = float3(0.025, 0.028, 0.035) + lit * float3(0.95, 0.70, 0.35) * flicker;
                float3 col = lerp(sky, wall, building);

                // Rain streaks.
                float2 rainUv = float2(uv.x * 90.0, uv.y * 6.0 + _Time.y * 2.5 * (0.6 + hash11(floor(uv.x * 90.0))));
                float streak = step(0.93, hash21(floor(rainUv))) * (1.0 - frac(rainUv.y));
                return col + streak * 0.12;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 screenUv = i.screen.xy / i.screen.w;
                float2 uv = screenUv;
                uv.x *= _ScreenParams.x / _ScreenParams.y;
                uv = (uv - float2(0.5 * _ScreenParams.x / _ScreenParams.y, 0.5)) / _Scale + 0.5;

                float3 col = lerp(NightStreet(uv), tex2D(_MainTex, uv).rgb, _UseTexture) * _Color.rgb;
                float scan = 1.0 - _Scanlines * (0.5 + 0.5 * sin(i.pos.y * 3.14159));
                float vignette = 1.0 - 0.35 * dot(screenUv - 0.5, screenUv - 0.5) * 2.0;
                return fixed4(col * scan * vignette, 1);
            }
            ENDCG
        }
    }
}
