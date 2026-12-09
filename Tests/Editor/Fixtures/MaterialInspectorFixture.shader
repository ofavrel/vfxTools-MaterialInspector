// EditMode test fixture for the Material Inspector: one property of every kind the inspector classifies.
// Not a Shader Graph on purpose — the tests feed MaterialPropertyModel.BuildParams hand-made categories, so
// they exercise the shader-side classification without depending on a .shadergraph's import.
Shader "Hidden/MaterialInspectorTests/Fixture"
{
    Properties
    {
        _Amount ("Amount", Float) = 0.5
        _Blend01 ("Blend", Range(0, 2)) = 1
        [IntRange] _Steps ("Steps", Range(1, 8)) = 4
        _Count ("Count", Integer) = 3
        [HDR] _Glow ("Glow", Color) = (2, 1, 0.5, 1)
        _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Offset3 ("Offset", Vector) = (1, 2, 3, 0)
        _MainTex ("Main Tex", 2D) = "white" {}
        [NoScaleOffset] _Mask ("Mask", 2D) = "black" {}
        [Toggle(_FX_ON)] _FX ("FX", Float) = 0
        [ToggleUI] _UseNoise ("Use Noise", Float) = 1
        [KeywordEnum(Low, Mid, High)] _Quality ("Quality", Float) = 1
        [Enum(Off, 0, Front, 1, Back, 2)] _CullMode ("Cull", Float) = 2
        [HideInInspector] _Hidden ("Hidden", Float) = 0
    }
    SubShader
    {
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _FX_ON
            #pragma shader_feature_local _QUALITY_LOW _QUALITY_MID _QUALITY_HIGH
            float4 _Glow;
            float4 vert(float4 v : POSITION) : SV_POSITION { return v; }
            float4 frag() : SV_Target { return _Glow; }
            ENDHLSL
        }
    }
}
