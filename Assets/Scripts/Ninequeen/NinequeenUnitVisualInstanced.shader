Shader "Ninequeen/UnitVisualInstanced"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("Unit Artwork", 2D) = "white" {}
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.35
        _InstanceTint ("Tint and Coverage", Color) = (1, 1, 1, 1)
        _InstanceVisual ("Highlight and Hurt Flash", Vector) = (0, 0, 0, 0)
        _FactionVariant ("Faction Variant", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }
        Cull Off
        ZWrite On
        ZTest LEqual

        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling forcemaxcount:256
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _Cutoff;

            UNITY_INSTANCING_BUFFER_START(NinequeenUnitInstances)
                UNITY_DEFINE_INSTANCED_PROP(float4, _InstanceTint)
                UNITY_DEFINE_INSTANCED_PROP(float4, _InstanceVisual)
                UNITY_DEFINE_INSTANCED_PROP(float, _FactionVariant)
            UNITY_INSTANCING_BUFFER_END(NinequeenUnitInstances)

            struct Attributes
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Interpolators
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 tint : TEXCOORD1;
                float2 effects : TEXCOORD2;
                nointerpolation float factionVariant : TEXCOORD3;
            };

            Interpolators Vertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Interpolators output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.uv = input.uv;
                output.tint = UNITY_ACCESS_INSTANCED_PROP(NinequeenUnitInstances, _InstanceTint);
                output.effects = UNITY_ACCESS_INSTANCED_PROP(NinequeenUnitInstances, _InstanceVisual).xy;
                output.factionVariant = UNITY_ACCESS_INSTANCED_PROP(NinequeenUnitInstances, _FactionVariant);
                return output;
            }

            float OrderedThreshold(float2 screenPosition)
            {
                // A 4x4 Bayer pattern lets fading corpses keep normal depth writes.
                int2 pixel = (int2)screenPosition & 3;
                int2 low = pixel & 1;
                int2 high = pixel >> 1;
                int lowRank = 2 * (low.x ^ low.y) + low.y;
                int highRank = 2 * (high.x ^ high.y) + high.y;
                return (4 * lowRank + highRank + 0.5) / 16.0;
            }

            float3 RebelPalette(float3 source)
            {
                // Work in the authored sprite color space so the saturation mask follows the same paint in either project color space.
                float3 artwork = source;
                #ifndef UNITY_COLORSPACE_GAMMA
                    artwork = LinearToGammaSpace(artwork);
                #endif

                float brightest = max(artwork.r, max(artwork.g, artwork.b));
                float darkest = min(artwork.r, min(artwork.g, artwork.b));
                float saturation = (brightest - darkest) / max(brightest, 0.001);
                float luminance = dot(artwork, float3(0.2126, 0.7152, 0.0722));
                float ash = luminance * 0.85 + 0.045;
                float3 armor = ash.xxx + float3(0.010, 0.003, -0.006);
                float3 rust = lerp(float3(0.25, 0.071, 0.035), float3(0.93, 0.47, 0.17),
                    saturate((luminance - 0.10) / 0.58));
                float3 remapped = lerp(armor, rust, smoothstep(0.19, 0.36, saturation));

                #ifndef UNITY_COLORSPACE_GAMMA
                    remapped = GammaToLinearSpace(remapped);
                #endif

                // Leave the ink as drawn and ease the remap in through dark antialiased edges.
                return lerp(source, remapped, smoothstep(0.07, 0.18, brightest));
            }

            float3 GoldenPalette(float3 source)
            {
                float3 artwork = source;
                #ifndef UNITY_COLORSPACE_GAMMA
                    artwork = LinearToGammaSpace(artwork);
                #endif
                float value = max(artwork.r, max(artwork.g, artwork.b));
                float light = dot(artwork, float3(0.2126, 0.7152, 0.0722));
                // Remap the complete painted body to metal, while retaining the ink and original shading.
                float3 gold = lerp(float3(0.22, 0.085, 0.012), float3(1.0, 0.85, 0.29), saturate(light));
                gold += smoothstep(0.68, 0.96, light) * float3(0.0, 0.09, 0.27);
                #ifndef UNITY_COLORSPACE_GAMMA
                    gold = GammaToLinearSpace(gold);
                #endif
                return lerp(source, gold, smoothstep(0.04, 0.16, value));
            }

            float4 Fragment(Interpolators input) : SV_Target
            {
                float4 sampleColor = tex2D(_MainTex, input.uv);
                clip(sampleColor.a - _Cutoff);
                clip(input.tint.a - OrderedThreshold(input.position.xy));

                float3 color = sampleColor.rgb;
                if (input.factionVariant > 1.5)
                    color = GoldenPalette(color);
                else if (input.factionVariant > 0.5)
                    color = RebelPalette(color);
                color *= input.tint.rgb;
                color = lerp(color, float3(1.0, 0.78, 0.30), saturate(input.effects.x) * 0.42);
                color = lerp(color, float3(1.0, 1.0, 1.0), saturate(input.effects.y));
                return float4(color, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
