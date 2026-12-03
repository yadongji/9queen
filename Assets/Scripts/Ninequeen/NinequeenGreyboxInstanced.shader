Shader "Ninequeen/Greybox"
{
    Properties
    {
        _InstanceTint ("Tint", Color) = (1, 1, 1, 1)
        _InstanceVisual ("Shape, Highlight, Health, Direction", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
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

            UNITY_INSTANCING_BUFFER_START(NinequeenInstances)
                UNITY_DEFINE_INSTANCED_PROP(float4, _InstanceTint)
                UNITY_DEFINE_INSTANCED_PROP(float4, _InstanceVisual)
            UNITY_INSTANCING_BUFFER_END(NinequeenInstances)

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
                float4 visual : TEXCOORD2;
            };

            Interpolators Vertex(Attributes input)
            {
                Interpolators output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.position = UnityObjectToClipPos(input.vertex);
                output.uv = input.uv;
                output.tint = UNITY_ACCESS_INSTANCED_PROP(NinequeenInstances, _InstanceTint);
                output.visual = UNITY_ACCESS_INSTANCED_PROP(NinequeenInstances, _InstanceVisual);
                return output;
            }

            float Box(float2 p, float2 center, float2 radius)
            {
                float2 d = abs(p - center) - radius;
                return max(d.x, d.y);
            }

            float Oval(float2 p, float2 center, float2 radius)
            {
                return (length((p - center) / radius) - 1.0) * min(radius.x, radius.y);
            }

            float Diamond(float2 p, float2 center, float2 radius)
            {
                float2 d = abs(p - center) / radius;
                return (d.x + d.y - 1.0) * min(radius.x, radius.y);
            }

            float Triangle(float2 p, float2 baseCenter, float halfWidth, float height)
            {
                float y = p.y - baseCenter.y;
                return max(max(-y, y - height), abs(p.x - baseCenter.x) - halfWidth * (1.0 - y / height));
            }

            float4 PrincessBody(float2 uv, float3 tint)
            {
                float cape = Triangle(uv, float2(0.44, 0.24), 0.26, 0.47);
                float face = Oval(uv, float2(0.56, 0.655), float2(0.137, 0.138));
                float crown = min(Box(uv, float2(0.55, 0.775), float2(0.13, 0.034)),
                    min(Triangle(uv, float2(0.456, 0.774), 0.046, 0.079),
                    min(Triangle(uv, float2(0.553, 0.779), 0.05, 0.095),
                        Triangle(uv, float2(0.653, 0.771), 0.044, 0.08))));
                float blade = min(Box(uv, float2(0.77, 0.48), float2(0.15, 0.035)),
                    Diamond(uv, float2(0.9, 0.48), float2(0.085, 0.04)));
                float body = min(min(cape, face), min(crown, blade));
                clip(0.012 - body);
                float3 color = float3(0.074, 0.1, 0.15);
                if (body <= 0.0)
                {
                    color = tint * (0.57 + uv.y * 0.38);
                    if (face <= 0.0) color = float3(0.98, 0.86, 0.72);
                    if (crown <= 0.0) color = float3(1.0, 0.77, 0.36);
                    if (blade <= 0.0) color = float3(0.77, 0.89, 0.92);
                }
                return float4(color, 1.0);
            }

            float4 PrincessGround(float2 uv, float3 tint, float4 parameters)
            {
                float ring = abs(Oval(uv, float2(0.5, 0.5), float2(0.32, 0.37))) - 0.038;
                float shadow = Oval(uv, float2(0.5, 0.51), float2(0.24, 0.26));
                float2 arrowPoint = float2(parameters.w < 0 ? 1.0 - uv.x : uv.x, uv.y);
                float arrowHead = max(max(0.89 - arrowPoint.x, arrowPoint.x - 0.995),
                    abs(arrowPoint.y - 0.48) - (0.995 - arrowPoint.x) * 2.3);
                float arrow = min(arrowHead, Box(arrowPoint, float2(0.86, 0.48), float2(0.036, 0.085)));
                arrow = abs(parameters.w) > 0.5 ? arrow : 1.0;
                clip(-min(min(ring, shadow), arrow));

                float3 color = float3(0.074, 0.1, 0.15);
                if (ring <= 0.0) color = lerp(tint, float3(0.93, 0.90, 0.63), parameters.y * 0.45);
                if (arrow <= 0.0) color = lerp(tint, float3(1.0, 0.94, 0.76), 0.65);
                return float4(color, 1.0);
            }

            float4 PrincessHealth(float2 uv, float hp)
            {
                clip(-Box(uv, float2(0.5, 0.5), float2(0.50, 0.49)));
                float3 color = float3(0.075, 0.11, 0.16);
                if (abs(uv.y - 0.5) < 0.29 && uv.x > 0.03 && uv.x < 0.97)
                    color = uv.x < 0.03 + 0.94 * hp ? float3(0.7, 0.92, 0.66) : float3(0.26, 0.34, 0.39);
                return float4(color, 1.0);
            }

            float4 Fragment(Interpolators input) : SV_Target
            {
                float shape = input.visual.x;
                if (shape < 0.5) return input.tint;
                float2 uv = input.uv;
                if (shape > 6.5) return PrincessHealth(uv, input.visual.z);
                if (shape > 5.5) return PrincessGround(uv, input.tint.rgb, input.visual);
                if (shape > 4.5) return PrincessBody(uv, input.tint.rgb);

                float shadow = Oval(uv, float2(0.5, 0.2), float2(0.40, 0.115));
                float body;
                if (shape < 1.5)
                    body = min(Box(uv, float2(0.5, 0.55), float2(0.33, 0.24)),
                        Triangle(uv, float2(0.5, 0.74), 0.33, 0.16));
                else if (shape < 2.5)
                    body = Box(uv, float2(0.5, 0.57), float2(0.29, 0.28));
                else if (shape < 3.5)
                    body = Diamond(uv, float2(0.5, 0.57), float2(0.40, 0.34));
                else
                    body = Triangle(uv, float2(0.5, 0.25), 0.39, 0.65);

                float ring = input.visual.y > 0.5
                    ? abs(Oval(uv, float2(0.5, 0.2), float2(0.46, 0.145))) - 0.012
                    : 1.0;
                clip(-min(min(shadow, ring), body - 0.026));
                float3 color = float3(0.11, 0.16, 0.2);
                if (ring < 0.0) color = float3(1.0, 0.88, 0.55);
                if (body < 0.0)
                {
                    color = input.tint.rgb * (0.76 + uv.y * 0.34);
                    float badge = Box(uv, float2(0.52, 0.59), float2(0.098, 0.053));
                    if (badge < 0.0) color = lerp(color, float3(0.98, 0.94, 0.80), 0.52);
                }
                return float4(color, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
