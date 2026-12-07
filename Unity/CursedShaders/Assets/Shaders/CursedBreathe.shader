// Breathe: every vertex moves along its normal with a slow sine, so the surface swells and sinks.
// Amplitude is in metres of world space, Speed in radians per second. Ripple offsets the phase by position
// so the swelling rolls across the object instead of pulsing as one.
Shader "Based/Cursed/Breathe"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Colour", Color) = (0.62, 0.50, 0.44, 1)
        _Amplitude ("Amplitude (m)", Range(0, 0.2)) = 0.03
        _Speed ("Speed", Range(0, 6)) = 0.9
        _Ripple ("Ripple", Range(0, 8)) = 1.5
        _Brightness ("Brightness", Range(0, 2)) = 0.85
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Breathe"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Back
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "CursedCommon.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float4 _Color;
            float _Amplitude;
            float _Speed;
            float _Ripple;
            float _Brightness;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float swell : TEXCOORD2;
            };

            v2f vert(appdata v)
            {
                v2f o;
                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 worldNormal = UnityObjectToWorldNormal(v.normal);
                float phase = _Time.y * _Speed + dot(worldPos, float3(0.9, 1.3, 0.7)) * _Ripple;
                // A slow second wave keeps the rhythm from reading as a clean sine.
                float swell = sin(phase) + 0.35 * sin(phase * 0.37 + 1.3);
                worldPos += worldNormal * (swell * _Amplitude);
                o.pos = mul(UNITY_MATRIX_VP, float4(worldPos, 1.0));
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.worldNormal = worldNormal;
                o.swell = swell;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 col = tex2D(_MainTex, i.uv).rgb * _Color.rgb;
                // Skin flushes a little where it is stretched.
                col = lerp(col, col * float3(1.18, 0.9, 0.9), saturate(i.swell * 0.5));
                col *= FakeShade(i.worldNormal) * _Brightness;
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
}
