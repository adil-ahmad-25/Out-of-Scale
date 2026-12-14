// Full-screen eyelids for the opening (on a UI Image). Draws darkness everywhere except an eye-shaped opening:
// curved lids that meet in the middle, with a wide soft edge, like looking through half-open eyes.
//   _Open    0 = shut, 1 = wide open (no lids left on screen)
//   _Aspect  screen width / height (set by OpeningDirector)
//   _Feather how soft the lid edge is, in half-screen heights
Shader "OutOfScale/UI/Eyelids"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (0,0,0,1)
        _Open ("Open", Range(0, 1)) = 1
        _Aspect ("Aspect", Float) = 1.7778
        _Feather ("Feather", Range(0.01, 1)) = 0.35

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };

            fixed4 _Color;
            float _Open, _Aspect, _Feather;

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color * _Color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // x across the screen in half-heights, y from -1 (bottom) to 1 (top)
                float2 p = (i.uv - 0.5) * 2.0;
                p.x *= _Aspect;

                // The lids are arcs: the opening is tallest in the middle and closes toward the corners
                float across = saturate(abs(p.x) / (_Aspect * 1.25));
                float arc = sqrt(saturate(1.0 - across * across));
                float open = smoothstep(0.0, 1.0, _Open);
                float half = open * 1.9 * arc - 0.12 * (1.0 - open);

                // A wider, darker edge while the eyes are barely open; it thins as they open
                float feather = _Feather * lerp(1.6, 0.8, open);
                float dark = smoothstep(half - feather, half + feather * 0.35, abs(p.y));

                // A little shading toward the screen edges while the eyes are still heavy
                float edge = saturate(length(p / float2(_Aspect, 1.0)) - 0.55) * (1.0 - open) * 0.8;
                dark = saturate(max(dark, edge));

                return fixed4(i.color.rgb, dark * i.color.a);
            }
            ENDCG
        }
    }
}
