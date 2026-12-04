// Eyes: a tiled field of eyes projected on the object from three sides (triplanar, in object space scaled to
// metres, so it sticks to the object when it moves). The eyes are drawn in the shader. Every pupil shifts
// toward the camera, seen in the plane of its projection, and every eye blinks on its own time.
Shader "Based/Cursed/Eyes"
{
    Properties
    {
        _Tiling ("Eyes per metre", Range(0.5, 12)) = 3.5
        _Sharpness ("Projection blend sharpness", Range(1, 16)) = 6
        _PupilShift ("Pupil shift", Range(0, 1.5)) = 1
        _PupilSize ("Pupil size", Range(0.02, 0.1)) = 0.06
        _BlinkRate ("Blinks per second", Range(0, 1)) = 0.12
        _SkinColor ("Skin", Color) = (0.30, 0.20, 0.17, 1)
        _ScleraColor ("Sclera", Color) = (0.86, 0.80, 0.62, 1)
        _IrisColor ("Iris", Color) = (0.62, 0.66, 0.28, 1)
        _VeinColor ("Veins", Color) = (0.62, 0.14, 0.10, 1)
        _Brightness ("Brightness", Range(0, 2)) = 0.9
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Eyes"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Back
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "CursedCommon.cginc"

            float _Tiling;
            float _Sharpness;
            float _PupilShift;
            float _PupilSize;
            float _BlinkRate;
            float4 _SkinColor;
            float4 _ScleraColor;
            float4 _IrisColor;
            float4 _VeinColor;
            float _Brightness;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 objPos : TEXCOORD0;
                float3 objNormal : TEXCOORD1;
                float3 objCamera : TEXCOORD2;
                float3 worldNormal : TEXCOORD3;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 scale = ObjectScale();
                o.objPos = v.vertex.xyz * scale;
                o.objNormal = v.normal;
                o.objCamera = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1.0)).xyz * scale;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            // One projection plane: uv in metres, look = camera direction in that plane's axes.
            float3 EyeField(float2 uv, float2 look)
            {
                uv *= _Tiling;
                float2 id = floor(uv);
                float2 p = frac(uv) - 0.5;
                float seed = hash21(id);
                p -= (float2(hash21(id + 7.1), hash21(id + 3.3)) - 0.5) * 0.18;

                // Blink: a short close once per period, each eye on its own clock.
                float phase = frac(_Time.y * _BlinkRate * (0.6 + seed * 0.8) + seed * 7.0);
                float blink = smoothstep(0.0, 0.03, phase) * (1.0 - smoothstep(0.03, 0.06, phase));
                float open = (0.55 + 0.4 * hash21(id + 1.7)) * (1.0 - blink);

                // Almond lid outline.
                float x = p.x / 0.46;
                float lid = open * 0.26 * (1.0 - x * x);
                float d = abs(p.y) - lid;
                float inside = (1.0 - smoothstep(0.0, 0.025, d)) * step(abs(x), 1.0);

                // Iris and pupil follow the camera, kept inside the eye.
                float2 c = look * _PupilShift * 0.13;
                float r = length(p - c);
                float iris = 1.0 - smoothstep(0.13, 0.15, r);
                float pupil = 1.0 - smoothstep(_PupilSize - 0.012, _PupilSize, r);

                float3 sclera = lerp(_ScleraColor.rgb, _VeinColor.rgb, saturate(x * x * 0.85 + noise2(p * 18.0 + id) * 0.25));
                float3 irisCol = _IrisColor.rgb * (0.55 + 0.45 * smoothstep(0.15, 0.05, r));
                float3 eye = lerp(sclera, irisCol, iris);
                eye = lerp(eye, float3(0.01, 0.0, 0.0), pupil);

                // Skin shadows toward the lid.
                float3 skin = _SkinColor.rgb * (0.65 + 0.35 * noise2(uv * 3.0)) * saturate(0.55 + d * 5.0);
                return lerp(skin, eye, inside);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 w = pow(abs(normalize(i.objNormal)), _Sharpness);
                w /= (w.x + w.y + w.z + 1e-5);
                float3 toCamera = normalize(i.objCamera - i.objPos);

                float3 col = EyeField(i.objPos.zy, toCamera.zy) * w.x
                           + EyeField(i.objPos.xz, toCamera.xz) * w.y
                           + EyeField(i.objPos.xy, toCamera.xy) * w.z;
                col *= FakeShade(i.worldNormal) * _Brightness;
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
}
