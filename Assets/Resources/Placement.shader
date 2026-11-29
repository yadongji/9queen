// 建造区域贴地高亮（参考红警系列的放置预览）。
// 直接铺在地面上的四边形，用世界坐标做斜纹与网格，避免依赖贴图。
// 可放置：绿色 + 亮边 + 细网格；不可放置：红色 + 流动斜纹。
Shader "Emberwatch/Placement"
{
    Properties
    {
        _Color ("Tint", Color) = (0.35, 1.0, 0.55, 1)
        _Fill ("Fill alpha", Range(0, 1)) = 0.30
        _Edge ("Edge glow", Range(0, 4)) = 1.5
        _Stripe ("Stripe strength", Range(0, 1)) = 0
        _Grid ("Grid strength", Range(0, 1)) = 0.35
        _Pulse ("Pulse", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest LEqual
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 world : TEXCOORD1;
            };

            fixed4 _Color;
            half _Fill;
            half _Edge;
            half _Stripe;
            half _Grid;
            half _Pulse;

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // 到四条边的距离，用来画发光边框
                float2 edgeDist = min(i.uv, 1.0 - i.uv);
                float edge = 1.0 - smoothstep(0.0, 0.075, min(edgeDist.x, edgeDist.y));

                // 内部细网格
                float2 cell = abs(frac(i.uv * 4.0) - 0.5) * 2.0;
                float grid = smoothstep(0.90, 1.0, max(cell.x, cell.y)) * _Grid;

                // 斜向流动条纹，用于"不可放置"的红色警示
                float stripePhase = frac((i.world.x + i.world.z) * 1.6 - _Time.y * 0.9);
                float stripe = step(0.55, stripePhase) * _Stripe;

                float alpha = _Fill * (1.0 + _Pulse);
                alpha += edge * _Edge * 0.55;
                alpha += grid + stripe * 0.22;
                alpha = saturate(alpha);

                float3 tint = _Color.rgb * (1.0 + edge * 0.5 + _Pulse * 0.15);
                return fixed4(tint, alpha);
            }
            ENDCG
        }
    }
}
