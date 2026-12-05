Shader "ConvenienceStore/URP_DirtyWaterSpill"
{
    Properties
    {
        [Header(Splatter SDF Atlas)]
        _SplatterAtlas ("Splatter SDF Atlas (2x2)", 2D) = "black" {}
        _VariantIndex ("Splatter Variant (0..3)", Float) = 0.0
        _MirrorFlip ("Horizontal Mirror (-1 or 1)", Float) = 1.0

        [Header(Liquid Colors)]
        _MainColor ("Liquid Tint Color", Color) = (0.28, 0.24, 0.18, 0.72)
        _DeepColor ("Inner Liquid Depth Color", Color) = (0.14, 0.11, 0.08, 0.88)
        _EdgeColor ("Meniscus Rim Tint", Color) = (0.10, 0.09, 0.07, 0.92)
        _ScumColor ("Highlight / Shimmer Color", Color) = (0.94, 0.97, 1.0, 1.0)

        [Header(Splatter Shape)]
        _EdgeIrregularity ("Micro Contour Warp", Range(0.0, 0.05)) = 0.012
        _EdgeSoftness ("Meniscus Crispness", Range(0.002, 0.025)) = 0.006
        _Seed ("Random Seed", Float) = 1.0

        [Header(Smooth Glossy Surface)]
        _RippleTiling ("Surface Wave Tiling", Float) = 1.8
        _RippleSpeed ("Wave Drift Speed", Float) = 0.022
        _RippleNormalStrength ("Surface Ripple Subtlety", Range(0.0, 0.20)) = 0.028
        _MeniscusStrength ("Meniscus 3D Rim Gloss", Range(0.0, 2.0)) = 0.92
        _Shininess ("Wet Glossiness", Range(24.0, 256.0)) = 136.0
        _SpecularStrength ("Specular Reflection Strength", Range(0.0, 3.0)) = 1.25
        _FresnelStrength ("Wet Fresnel Sheen", Range(0.0, 1.5)) = 0.52

        [Header(Event Animation State)]
        _SpreadProgress ("Spread Progress (0..1)", Range(0.0, 1.0)) = 1.0
        _CleanProgress ("Clean Progress (0..1)", Range(0.0, 1.0)) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "SplatterLiquidPuddleForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Offset -2, -2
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

            TEXTURE2D(_SplatterAtlas);
            SAMPLER(sampler_SplatterAtlas);

            CBUFFER_START(UnityPerMaterial)
                float4 _SplatterAtlas_ST;
                float _VariantIndex;
                float _MirrorFlip;
                half4 _MainColor;
                half4 _DeepColor;
                half4 _EdgeColor;
                half4 _ScumColor;
                float _EdgeIrregularity;
                float _EdgeSoftness;
                float _Seed;
                float _RippleTiling;
                float _RippleSpeed;
                float _RippleNormalStrength;
                float _MeniscusStrength;
                float _Shininess;
                float _SpecularStrength;
                float _FresnelStrength;
                float _SpreadProgress;
                float _CleanProgress;
            CBUFFER_END

            float2 ToAtlasUV(float2 localUV, float2 cellOrigin, float2 cellMin, float2 cellMax)
            {
                float2 uv = localUV;
                if (_MirrorFlip < 0.0)
                {
                    uv.x = 1.0 - uv.x;
                }
                return clamp(cellOrigin + uv * 0.5, cellMin, cellMax);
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
                // 2x2 atlas tile selection (0..3)
                float idx = floor(fmod(abs(_VariantIndex), 4.0));
                float col = fmod(idx, 2.0);
                float row = floor(idx * 0.5);
                // PNG row 0 is at the top of the image -> Unity UV v in [0.5, 1.0]
                float2 cellOrigin = float2(col * 0.5, (1.0 - row) * 0.5);
                float2 pad = float2(0.002, 0.002);
                float2 cellMin = cellOrigin + pad;
                float2 cellMax = cellOrigin + float2(0.5, 0.5) - pad;

                float2 atlasUV = ToAtlasUV(IN.uv, cellOrigin, cellMin, cellMax);
                half4 atlas = SAMPLE_TEXTURE2D(_SplatterAtlas, sampler_SplatterAtlas, atlasUV);

                float sdf01 = atlas.r;
                float spreadOrder = atlas.g;
                float surfaceNoise = atlas.b;

                // Subtle per-seed micro contour variation using built-in B-channel noise
                float2 seedShift = float2(frac(_Seed * 0.317), frac(_Seed * 0.673)) * 0.35;
                float2 noiseUV = cellOrigin + frac(IN.uv * 1.15 + seedShift) * 0.46 + float2(0.02, 0.02);
                float warpN = SAMPLE_TEXTURE2D(_SplatterAtlas, sampler_SplatterAtlas, noiseUV).b;

                // Wipe-clean erosion (0..1) raises threshold so thin drops vanish first, then main pool
                float cleanShift = saturate(_CleanProgress) * (0.42 + warpN * 0.14);
                float threshold = 0.50 + cleanShift;
                float signedField = sdf01 + (warpN - 0.5) * _EdgeIrregularity - threshold;

                // Outward impact splash spread (0..1)
                float spread = saturate(_SpreadProgress);
                float spreadGate = spread >= 0.995
                    ? 1.0
                    : smoothstep(spreadOrder * 0.80 - 0.09, spreadOrder * 0.80 + 0.11, spread);

                // Razor-crisp anti-aliased splatter edge (preserves fine splash spikes & micro-droplets)
                float aa = max(fwidth(signedField) * 1.15, _EdgeSoftness);
                float liquidMask = smoothstep(-aa, aa * 0.45, signedField) * spreadGate;
                clip(liquidMask - 0.01);

                // Smooth 4-tap SDF gradient for 3D glossy meniscus rim along every spike & droplet
                float stepUV = 2.0 / 1024.0;
                float sdfR = SAMPLE_TEXTURE2D(_SplatterAtlas, sampler_SplatterAtlas, clamp(atlasUV + float2(stepUV, 0.0), cellMin, cellMax)).r;
                float sdfL = SAMPLE_TEXTURE2D(_SplatterAtlas, sampler_SplatterAtlas, clamp(atlasUV - float2(stepUV, 0.0), cellMin, cellMax)).r;
                float sdfU = SAMPLE_TEXTURE2D(_SplatterAtlas, sampler_SplatterAtlas, clamp(atlasUV + float2(0.0, stepUV), cellMin, cellMax)).r;
                float sdfD = SAMPLE_TEXTURE2D(_SplatterAtlas, sampler_SplatterAtlas, clamp(atlasUV - float2(0.0, stepUV), cellMin, cellMax)).r;
                float2 grad = float2(sdfL - sdfR, sdfD - sdfU); // points outward (high -> low)
                if (_MirrorFlip < 0.0)
                {
                    grad.x = -grad.x;
                }
                float gradLen = max(length(grad), 0.0001);
                float2 outDir = grad / gradLen;

                // Depth inside puddle (0 at edge -> 1 deep core; thin spikes/drops stay shallower)
                float insideDepth = saturate(signedField / 0.22);

                // Curved surface-tension meniscus along outer border of every puddle, spike & droplet
                float rimCurve = (1.0 - smoothstep(0.0, 0.095, signedField)) * liquidMask;

                // Gentle silky liquid wave normal from built-in smooth B-channel noise
                float t = _Time.y * _RippleSpeed;
                float2 wUV = cellOrigin + frac(IN.uv * _RippleTiling + float2(t, t * 0.65) + seedShift) * 0.44 + float2(0.03, 0.03);
                float w0 = SAMPLE_TEXTURE2D(_SplatterAtlas, sampler_SplatterAtlas, wUV).b;
                float wx = SAMPLE_TEXTURE2D(_SplatterAtlas, sampler_SplatterAtlas, clamp(wUV + float2(0.014, 0.0), cellMin, cellMax)).b;
                float wy = SAMPLE_TEXTURE2D(_SplatterAtlas, sampler_SplatterAtlas, clamp(wUV + float2(0.0, 0.014), cellMin, cellMax)).b;
                float2 waveGrad = float2(wx - w0, wy - w0) * 3.2;

                // Subtle expanding ripple ring during initial splash drop
                float ringMask = 0.0;
                if (spread < 0.99)
                {
                    float ringDist = abs(spreadOrder - spread);
                    ringMask = smoothstep(0.08, 0.0, ringDist) * (1.0 - spread) * insideDepth;
                }

                // Quad lies on local XY plane rotated +90 X -> local -Z points straight UP in world space
                float2 tiltXY = outDir * rimCurve * 0.56 * _MeniscusStrength + waveGrad * _RippleNormalStrength;
                half3 normalOS = normalize(half3(tiltXY.x, tiltXY.y, -1.0));
                half3 N = normalize(TransformObjectToWorldNormal(normalOS));
                half3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                // Translucent liquid tint (deeper inside main puddle, slightly clearer along thin edges/droplets)
                half3 baseCol = lerp(_MainColor.rgb, _DeepColor.rgb, smoothstep(0.10, 1.0, insideDepth) * 0.65);

                // Crisp contact-refraction rim along outer liquid boundary
                float contactRim = smoothstep(0.0, 0.025, signedField) * (1.0 - smoothstep(0.020, 0.068, signedField));
                baseCol = lerp(baseCol, _EdgeColor.rgb, contactRim * 0.42);
                baseCol += _ScumColor.rgb * (ringMask * 0.28);

                // Glossy wet specular highlights from directional light + convenience store ceiling lights
                Light mainLight = GetMainLight();
                half lightDim = saturate(max(max(mainLight.color.r, mainLight.color.g), mainLight.color.b) * 0.45 + 0.55);
                half3 H_main = normalize(mainLight.direction + V);
                half specSharp = pow(saturate(dot(N, H_main)), _Shininess);
                half specSoft = pow(saturate(dot(N, H_main)), _Shininess * 0.20);

                half3 lightDir1 = normalize(half3(0.24, 0.95, 0.20));
                half3 lightDir2 = normalize(half3(-0.28, 0.93, -0.22));
                half3 H1 = normalize(lightDir1 + V);
                half3 H2 = normalize(lightDir2 + V);
                half specIndoor = pow(saturate(dot(N, H1)), _Shininess * 0.78) * 0.68
                                + pow(saturate(dot(N, H2)), _Shininess * 0.52) * 0.44;

                half meniscusGlint = pow(saturate(dot(N, H1)), 30.0) * rimCurve * 0.95 * _MeniscusStrength;
                half3 specular = _ScumColor.rgb * (specSharp * 0.95 * lightDim + specSoft * 0.10 + specIndoor + meniscusGlint) * _SpecularStrength;

                // Grazing-angle wet Fresnel reflection
                half fresnel = pow(1.0 - saturate(dot(N, V)), 3.2) * _FresnelStrength;
                half3 envReflect = half3(0.84, 0.90, 0.95) * fresnel;

                half3 finalRGB = baseCol + specular + envReflect;

                half bodyAlpha = lerp(_MainColor.a, _DeepColor.a, smoothstep(0.08, 1.0, insideDepth) * 0.55);
                half specAlphaBoost = saturate((specSharp + specIndoor + meniscusGlint + ringMask) * 0.55 + fresnel * 0.45);
                half finalAlpha = saturate(liquidMask * saturate(bodyAlpha + specAlphaBoost) * (1.0 - saturate(_CleanProgress) * 0.25));

                return half4(finalRGB, finalAlpha);
            }
            ENDHLSL
        }
    }

    FallBack "Universal Render Pipeline/Unlit"
}
