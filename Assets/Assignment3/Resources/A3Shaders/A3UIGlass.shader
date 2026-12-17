// uGUI frosted glass: the blurred frame behind the panel (_A3UIBlur, made by A3GlassBlur) tinted by the Image colour
// (rgb = tint, a = how much tint), cut to the sprite's shape (rounded rectangle). Falls back to a plain translucent
// tint when no blur texture exists. Supports RectMask2D clipping and masks like UI/Default.
Shader "A3/UIGlass"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Brighten ("Brighten", Range(0, 0.5)) = 0.06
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
        Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
        Cull Off Lighting Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            struct appdata_t { float4 vertex : POSITION; float4 color : COLOR; float2 texcoord : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 vertex : SV_POSITION; fixed4 color : COLOR; float2 texcoord : TEXCOORD0; float4 worldPosition : TEXCOORD1; float4 screen : TEXCOORD2; float4 mask : TEXCOORD3; UNITY_VERTEX_OUTPUT_STEREO };
            sampler2D _MainTex; fixed4 _Color; float4 _ClipRect; float4 _MainTex_ST; float _UIMaskSoftnessX; float _UIMaskSoftnessY; half _Brighten;
            sampler2D _A3UIBlur; float _A3UIBlurOn; float _A3UIBlurFlip;
            v2f vert(appdata_t v)
            {
                v2f o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.worldPosition = v.vertex;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
                o.color = v.color * _Color;
                o.screen = ComputeScreenPos(o.vertex);
                float2 pixelSize = o.vertex.w / abs(mul((float2x2)UNITY_MATRIX_P, _ScreenParams.xy));
                float4 clampedRect = clamp(_ClipRect, -2e10, 2e10);
                o.mask = float4(v.vertex.xy * 2 - clampedRect.xy - clampedRect.zw, 0.25 / (0.25 * half2(_UIMaskSoftnessX, _UIMaskSoftnessY) + abs(pixelSize.xy)));
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                half shape = tex2D(_MainTex, i.texcoord).a;
                fixed4 c;
                if (_A3UIBlurOn > 0.5)
                {
                    float2 suv = i.screen.xy / i.screen.w;
                    if (_A3UIBlurFlip > 0.5) suv.y = 1 - suv.y;
                    half3 blur = tex2D(_A3UIBlur, suv).rgb + _Brighten;
                    c = fixed4(lerp(blur, i.color.rgb, i.color.a), shape);
                }
                else c = fixed4(i.color.rgb, i.color.a * shape);
                #ifdef UNITY_UI_CLIP_RECT
                half2 m = saturate((_ClipRect.zw - _ClipRect.xy - abs(i.mask.xy)) * i.mask.zw);
                c.a *= m.x * m.y;
                #endif
                return c;
            }
            ENDCG
        }
    }
}
