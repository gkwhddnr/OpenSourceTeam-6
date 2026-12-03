Shader "ConvenienceStore/URP_StoreFloodWater"
{
    Properties
    {
        [Header(Water Colors)]
        _ShallowColor ("Shallow Water Tint", Color) = (0.34, 0.62, 0.76, 0.34)
        _DeepColor ("Deep Rainwater Tint", Color) = (0.12, 0.34, 0.50, 0.68)
        _FoamColor ("Caustic / Highlight Tint", Color) = (0.90, 0.96, 1.0, 1.0)

        [Header(Waves and Ripples)]
        _WaveScale ("World Wave Scale", Float) = 1.45
        _WaveSpeed ("Wave Drift Speed", Float) = 0.55
        _WaveNormalStrength ("Wave Normal Strength", Range(0.0, 0.45)) = 0.16
        _Shininess ("Water Glossiness", Range(24.0, 256.0)) = 148.0
        _SpecularStrength ("Specular Reflection Strength", Range(0.0, 3.0)) = 1.45
        _FresnelStrength ("Fresnel Sky Sheen", Range(0.0, 1.5)) = 0.68

        [Header(Runtime Flood State)]
        _FloodDepth ("Flood Depth (0..1)", Range(0.0, 1.0)) = 0.25
        _RainActive ("Rain Ripple Activity (0..1)", Range(0.0, 1.0)) = 1.0
        _DrainOpen ("Drain Open Vortex (0..1)", Range(0.0, 1.0)) = 0.0
        _DrainPosWS ("Drain World Position", Vector) = (4.5, 0.0, 3.5, 0.0)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent+1"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "StoreFloodWaterForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Offset -1, -1
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half4 _FoamColor;
                float _WaveScale;
                float _WaveSpeed;
                float _WaveNormalStrength;
                float _Shininess;
                float _SpecularStrength;
                float _FresnelStrength;
                float _FloodDepth;
                float _RainActive;
                float _DrainOpen;
                float4 _DrainPosWS;
            CBUFFER_END

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float valueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = hash21(i);
                float b = hash21(i + float2(1.0, 0.0));
                float c = hash21(i + float2(0.0, 1.0));
                float d = hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            // Smooth dual-layer drifting wave height in world XZ
            float SampleWaveHeight(float2 wp, float t)
            {
                float2 p1 = wp * _WaveScale + float2(t * 0.42, t * 0.28);
                float2 p2 = wp * (_WaveScale * 1.65) + float2(-t * 0.36, t * 0.48);
                float h1 = valueNoise(p1) * 0.62 + sin(wp.x * 3.1 + wp.y * 1.9 + t * 2.1) * 0.14;
                float h2 = valueNoise(p2) * 0.38 + cos(wp.x * 2.4 - wp.y * 3.3 - t * 1.7) * 0.10;
                return h1 + h2;
            }

            // Procedural expanding raindrop rings in world XZ
            float SampleRainRipples(float2 wp, float t, float rainAmt)
            {
                if (rainAmt <= 0.01) return 0.0;
                float2 cell = wp * 1.45;
                float2 id = floor(cell);
                float2 local = frac(cell) - 0.5;
                float rnd = hash21(id);
                float phase = frac(t * (0.65 + rnd * 0.35) + rnd * 6.13);
                float2 dropCenter = (float2(hash21(id + 3.1), hash21(id + 7.4)) - 0.5) * 0.55;
                float dist = length(local - dropCenter);
                float ringRadius = phase * 0.42;
                float ring = exp(-pow((dist - ringRadius) * 26.0, 2.0)) * sin((dist - ringRadius) * 42.0);
                float fade = (1.0 - phase) * (1.0 - phase);
                return ring * fade * rainAmt;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 wp = IN.positionWS.xz;
                float t = _Time.y * _WaveSpeed;
                float depth = saturate(_FloodDepth);
                float rainAmt = saturate(_RainActive);
                float drainOpen = saturate(_DrainOpen);

                // Analytical finite-difference normal from smooth water waves
                float eps = 0.06;
                float h0 = SampleWaveHeight(wp, t);
                float hx = SampleWaveHeight(wp + float2(eps, 0.0), t);
                float hz = SampleWaveHeight(wp + float2(0.0, eps), t);
                float2 waveGrad = float2(hx - h0, hz - h0) / eps;

                // Add raindrop splash ring ripple gradient when actively raining
                float r0 = SampleRainRipples(wp, _Time.y, rainAmt);
                float rx = SampleRainRipples(wp + float2(0.03, 0.0), _Time.y, rainAmt);
                float rz = SampleRainRipples(wp + float2(0.0, 0.03), _Time.y, rainAmt);
                float2 rainGrad = float2(rx - r0, rz - r0) * 1.45;

                // Circular suction vortex ripples pulling toward the open floor drain
                float2 toDrain = wp - _DrainPosWS.xz;
                float drainDist = length(toDrain);
                float drainInfluence = exp(-drainDist * 0.85) * drainOpen;
                float swirlFoam = 0.0;
                float2 vortexGrad = float2(0.0, 0.0);
                if (drainInfluence > 0.01)
                {
                    float ang = atan2(toDrain.y, toDrain.x);
                    float spiral = sin(drainDist * 18.0 - _Time.y * 9.5 + ang * 3.0);
                    float2 radial = toDrain / max(drainDist, 0.001);
                    float2 tangent = float2(-radial.y, radial.x);
                    vortexGrad = (radial * spiral + tangent * 0.45) * drainInfluence * 1.35;
                    swirlFoam = saturate(spiral * 0.5 + 0.5) * drainInfluence * 0.35;
                }

                float2 totalTilt = (waveGrad + rainGrad + vortexGrad) * _WaveNormalStrength;
                half3 N = normalize(half3(-totalTilt.x, 1.0, -totalTilt.y));
                half3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                // Subtle underwater caustic shimmer
                float c1 = valueNoise(wp * 2.8 + float2(t * 0.7, -t * 0.5));
                float c2 = valueNoise(wp * 4.2 + float2(-t * 0.6, t * 0.8));
                float caustic = pow(saturate(c1 * c2 * 2.1), 3.0) * 0.14;

                // Translucent rainwater color deepening smoothly with flood level
                half3 waterRgb = lerp(_ShallowColor.rgb, _DeepColor.rgb, smoothstep(0.05, 0.85, depth));
                waterRgb += _FoamColor.rgb * (caustic + swirlFoam + abs(r0) * 0.16);

                // Crisp glossy specular reflections (sun + store ceiling fluorescent lights)
                Light mainLight = GetMainLight();
                half lightDim = saturate(max(max(mainLight.color.r, mainLight.color.g), mainLight.color.b) * 0.45 + 0.55);
                half3 H_main = normalize(mainLight.direction + V);
                half specMain = pow(saturate(dot(N, H_main)), _Shininess) * 0.95 * lightDim;

                half3 ceilDir1 = normalize(half3(0.22, 0.96, 0.18));
                half3 ceilDir2 = normalize(half3(-0.26, 0.94, -0.22));
                half3 H1 = normalize(ceilDir1 + V);
                half3 H2 = normalize(ceilDir2 + V);
                half specIndoor = pow(saturate(dot(N, H1)), _Shininess * 0.72) * 0.78
                                + pow(saturate(dot(N, H2)), _Shininess * 0.50) * 0.54;

                half3 specular = _FoamColor.rgb * (specMain + specIndoor) * _SpecularStrength;

                // Wet grazing-angle Fresnel sheen
                half fresnel = pow(1.0 - saturate(dot(N, V)), 3.4) * _FresnelStrength;
                half3 envReflect = half3(0.76, 0.88, 0.96) * fresnel;

                // Soft fade along very outer store wall edge so water meets baseboards smoothly
                float edgeX = min(IN.uv.x, 1.0 - IN.uv.x);
                float edgeY = min(IN.uv.y, 1.0 - IN.uv.y);
                float edgeMask = smoothstep(0.0, 0.015, min(edgeX, edgeY));

                half baseAlpha = lerp(_ShallowColor.a, _DeepColor.a, smoothstep(0.02, 0.85, depth));
                half specBoost = saturate((specMain + specIndoor) * 0.55 + fresnel * 0.50 + swirlFoam * 0.50);
                half finalAlpha = saturate(edgeMask * saturate(baseAlpha + specBoost) * smoothstep(0.0, 0.04, depth));

                return half4(waterRgb + specular + envReflect, finalAlpha);
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Unlit"
}
