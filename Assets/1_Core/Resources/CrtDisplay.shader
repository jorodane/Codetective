Shader "UI/Codetective/CrtDisplay"
{
    Properties
    {
        [PerRendererData] _MainTex("Sprite Texture", 2D) = "white" {}
        _Color("Tint", Color) = (1,1,1,1)
        _PhotoGrid("Monochrome sample grid", Vector) = (0,0,0,0)
        _StencilComp("Stencil Comparison", Float) = 8
        _Stencil("Stencil ID", Float) = 0
        _StencilOp("Stencil Operation", Float) = 0
        _StencilWriteMask("Stencil Write Mask", Float) = 255
        _StencilReadMask("Stencil Read Mask", Float) = 255
        _ColorMask("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip("Use Alpha Clip", Float) = 0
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
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                float2 panel : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                float4 localPosition : TEXCOORD1;
                float2 panel : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            sampler2D _MainTex;
            fixed4 _Color, _TextureSampleAdd;
            float4 _MainTex_ST, _ClipRect, _CrtSignal, _CrtRight, _CrtStory, _PhotoGrid;
            float _CrtTime, _CrtScanSeconds;
            float bandDistance(float y) { return abs(frac(y + _CrtTime / max(1, _CrtScanSeconds) + 0.5) - 0.5); }
            float signalNoise(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float band = 1 - smoothstep(0.006, 0.045, bandDistance(v.panel.y));
                float slip = band * sin(_CrtTime * 5.7) * _CrtSignal.w * _CrtSignal.x;
                float row = floor(v.panel.y * 90.0);
                float frame = floor(_CrtTime * 65.0);
                slip += _CrtStory.x * _CrtStory.y * (signalNoise(float2(frame, 0.0)) - 0.5 +
                    0.7 * (signalNoise(float2(row, frame)) - 0.5));
                float4 world = mul(unity_ObjectToWorld, v.vertex);
                world.xyz += _CrtRight.xyz * slip;
                o.vertex = mul(UNITY_MATRIX_VP, world);
                o.localPosition = mul(unity_WorldToObject, world);
                o.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
                o.panel = v.panel; o.color = v.color * _Color;
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                float2 uv = i.texcoord;
                if (_PhotoGrid.x > 0) uv = (floor(uv * _PhotoGrid.xy) + 0.5) / _PhotoGrid.xy;
                fixed4 color = (tex2Dgrad(_MainTex, uv, ddx(i.texcoord), ddy(i.texcoord)) + _TextureSampleAdd) * i.color;
                if (_PhotoGrid.x > 0)
                {
                    // Quantise perceived brightness, not the three colour channels.
                    float3 rgb = color.rgb;
                    #ifndef UNITY_COLORSPACE_GAMMA
                    rgb = LinearToGammaSpace(rgb);
                    #endif
                    float light = saturate((dot(rgb, float3(0.299, 0.587, 0.114)) - 0.04) * 1.10);
                    float2 pixel = floor(uv * _PhotoGrid.xy);
                    float dither = frac(dot(fmod(pixel, 4.0), float2(0.5, 0.75))) - 0.375;
                    light = saturate(floor(light * 15.0 + 0.5 + dither) / 15.0);
                    rgb = lerp(float3(0.025, 0.064, 0.039), float3(0.61, 0.94, 0.68), light);
                    #ifndef UNITY_COLORSPACE_GAMMA
                    rgb = GammaToLinearSpace(rgb);
                    #endif
                    color.rgb = rgb;
                }
                // Fade subpixel scanlines at distant angles to avoid moire and keep text readable.
                float filtered = saturate(1 - fwidth(i.panel.y) * _CrtSignal.z);
                float lines = 0.5 + 0.5 * cos(i.panel.y * _CrtSignal.z * 6.2831853);
                float distance = bandDistance(i.panel.y);
                float band = 1 - smoothstep(0.008, 0.065, distance);
                float edge = 1 - smoothstep(0.0008, 0.003, distance);
                color.rgb *= 1 - _CrtSignal.x * (_CrtSignal.y * lines * filtered + 0.045 * band - 0.025 * edge);
                // A single short red pulse with rapid sync jitter; normal luminance is never amplified.
                float story = saturate(_CrtStory.x);
                float luminance = max(color.r, max(color.g, color.b));
                float3 warning = float3(max(luminance, 0.055), luminance * 0.12, luminance * 0.08);
                color.rgb = lerp(color.rgb, warning, story * 0.95);
                float grain = signalNoise(float2(floor(i.panel.x * 700.0), floor(i.panel.y * 450.0) + floor(_CrtTime * 55.0)));
                float tear = 1.0 - smoothstep(0.005, 0.035, abs(frac(i.panel.y + _CrtTime * 2.7) - 0.5));
                color.rgb *= 1.0 - story * _CrtStory.z * saturate(grain * 0.55 + tear * 0.75);
                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(i.localPosition.xy, _ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - 0.001);
                #endif
                return color;
            }
            ENDCG
        }
    }
}
