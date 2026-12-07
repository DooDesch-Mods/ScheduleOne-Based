// Corner: the surface dissolves in an ordered dither by the angle between the camera's forward axis and the
// direction to the pixel. Inside InnerAngle (looked at directly) nothing is drawn; past OuterAngle it is solid.
// So the object is there at the edge of the view and gone where you look. The dither pattern shimmers at 8 Hz.
Shader "Based/Cursed/Corner"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Colour", Color) = (0.22, 0.17, 0.12, 1)
        _InnerAngle ("Gone inside (deg)", Range(0, 60)) = 14
        _OuterAngle ("Solid beyond (deg)", Range(1, 90)) = 38
        _DitherScale ("Dither cell (px)", Range(1, 4)) = 2
        _Brightness ("Brightness", Range(0, 2)) = 0.8
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Corner"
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
            float _InnerAngle;
            float _OuterAngle;
            float _DitherScale;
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
                float3 worldPos : TEXCOORD1;
                float3 worldNormal : TEXCOORD2;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 toPixel = normalize(i.worldPos - _WorldSpaceCameraPos);
                float3 forward = -UNITY_MATRIX_V[2].xyz;
                float angle = degrees(acos(saturate(dot(toPixel, normalize(forward)))));
                float visible = smoothstep(_InnerAngle, max(_OuterAngle, _InnerAngle + 0.01), angle);

                float2 pixel = i.pos.xy / _DitherScale + floor(_Time.y * 8.0) * float2(3.0, 5.0);
                clip(visible - Bayer4(pixel));

                float3 col = tex2D(_MainTex, i.uv).rgb * _Color.rgb;
                col *= FakeShade(i.worldNormal) * _Brightness;
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
}
