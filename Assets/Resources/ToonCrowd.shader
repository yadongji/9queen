// 3渲2（卡通量化）兵团材质。
// 不用 surface shader 的自定义光照函数（与 SurfaceOutputStandard 混用会得到黑面），
// 改成显式的顶点/片元管线，光照方向固定，结果完全可预测。
// 顶点色在烘焙网格时写入，因此同材质可实例化绘制上千个士兵。
Shader "Emberwatch/ToonCrowd"
{
    Properties
    {
        _RimColor ("Rim colour", Color) = (0.78, 0.88, 0.86, 1)
        _RimPower ("Rim power", Range(0.5, 6)) = 2.4
        _Ambient ("Ambient", Range(0, 1)) = 0.34
        _LightDir ("Light direction", Vector) = (0.35, 0.82, -0.45, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        LOD 200

        Pass
        {
            Tags { "LightMode" = "ForwardBase" }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
                float3 worldNormal : TEXCOORD0;
                float3 viewDir : TEXCOORD1;
            };

            fixed4 _RimColor;
            half _RimPower;
            half _Ambient;
            float4 _LightDir;

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.viewDir = normalize(WorldSpaceViewDir(v.vertex));
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float3 n = normalize(i.worldNormal);
                float3 l = normalize(_LightDir.xyz);
                float ndl = dot(n, l);

                // 三级量化：受光面 / 侧面 / 背光面
                float band = ndl > 0.55 ? 1.0 : (ndl > 0.02 ? 0.74 : 0.44);
                float3 col = i.color.rgb * band + i.color.rgb * _Ambient;

                // 边缘光：密集队形里也能分辨单个士兵的轮廓
                float rim = pow(1.0 - saturate(dot(normalize(i.viewDir), n)), _RimPower);
                col += rim * _RimColor.rgb * 0.45;

                return fixed4(col, 1.0);
            }
            ENDCG
        }
    }

    FallBack "Diffuse"
}

