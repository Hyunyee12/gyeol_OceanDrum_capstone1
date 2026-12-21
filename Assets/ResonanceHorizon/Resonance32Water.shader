// WaveMotion 1217. Keep the existing Water material and shader GUID.
Shader "Resonance32/Water"
{
    Properties
    {
        _LeanNormal ("Lean normal correction", Range(0, 1)) = 0.6
        _Level ("Level 0..2", Range(0, 2)) = 0
        _HeightScale ("Height scale", Range(0, 3)) = 1
        _FoamGain ("Foam gain", Range(0, 3)) = 1
        _FoamMapWeight ("Painted dense foam (0 = particles only)", Range(0, 1)) = 0.84
        _Sky ("Sky reflection", Float) = 2.2
        _SkyPow ("Sky power", Float) = 1.25
        _SkyBack ("Sky back", Float) = 0.3
        _CrestGlow ("Crest glow", Float) = 0.35
        _Expo ("Exposure", Float) = 1.25
        _Fresnel ("Grazing reflection", Float) = 0.15
        _Translucent ("Crest translucency", Float) = 0.1
        _ViewDep ("View-dependent reflection 0 = video look, 1 = physical", Range(0, 1)) = 0.3
        _Ripple ("Small ripples (0 = off)", Range(0, 0.15)) = 0.035
        _SeaFog ("Fade into the horizon (bigger = closer)", Range(0, 0.06)) = 0.011
        _WaterTint2 ("Water colour (linear)", Vector) = (0.016, 0.151, 1.0, 0)
        _FoamLo ("Thin foam colour (linear)", Vector) = (0.10, 0.30, 0.78, 0)
        _FoamHi ("Thick foam colour (linear)", Vector) = (0.40, 0.60, 0.95, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        HLSLINCLUDE
        #pragma target 4.5
        #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
        TEXTURE2D_ARRAY(_HeightL0); TEXTURE2D_ARRAY(_HeightL1); TEXTURE2D_ARRAY(_HeightL2);
        #define OD_H0(uv, f) SAMPLE_TEXTURE2D_ARRAY_LOD(_HeightL0, s_linear_clamp_sampler, uv, f, 0).r
        #define OD_H1(uv, f) SAMPLE_TEXTURE2D_ARRAY_LOD(_HeightL1, s_linear_clamp_sampler, uv, f, 0).r
        #define OD_H2(uv, f) SAMPLE_TEXTURE2D_ARRAY_LOD(_HeightL2, s_linear_clamp_sampler, uv, f, 0).r
        TEXTURE2D_ARRAY(_FoamL0); TEXTURE2D_ARRAY(_FoamL1); TEXTURE2D_ARRAY(_FoamL2);
        #define OD_F0(uv, f) SAMPLE_TEXTURE2D_ARRAY_LOD(_FoamL0, s_linear_clamp_sampler, uv, f, 0).rg
        #define OD_F1(uv, f) SAMPLE_TEXTURE2D_ARRAY_LOD(_FoamL1, s_linear_clamp_sampler, uv, f, 0).rg
        #define OD_F2(uv, f) SAMPLE_TEXTURE2D_ARRAY_LOD(_FoamL2, s_linear_clamp_sampler, uv, f, 0).rg
        #define OD_NORMAL_FIX 1
        float _LeanNormal;
        #include "OceanDrumSea.cginc"
            float _FoamMapWeight, _Sky, _SkyPow, _SkyBack, _CrestGlow, _Expo, _Fresnel, _Translucent, _ViewDep, _Ripple, _SeaFog;
            float4 _OdHorizon, _WaterTint2, _FoamLo, _FoamHi;
        struct A2V { float3 p : POSITION; };
        struct V2F { float4 cs : SV_POSITION; float3 rws : TEXCOORD0; float3 sea : TEXCOORD1; };
        V2F Vert(A2V v)
        {
            V2F o; float3 p = v.p; OdRoll r = OdRollAt(p.xz);
            o.sea = float3(p.x, 0, p.z);
            p.y += r.h; p.z += r.d;
            o.sea.y = p.y; o.rws = TransformObjectToWorld(p); o.cs = TransformWorldToHClip(o.rws); return o;
        }
        float4 Frag(V2F i) : SV_Target
        {
                OdLook L; L.sky = _Sky; L.skyPow = _SkyPow; L.skyBack = _SkyBack; L.crest = _CrestGlow; L.expo = _Expo; L.fresnel = _Fresnel; L.trans = _Translucent;
                L.viewDep = _ViewDep; L.foamMap = _FoamMapWeight; L.ripple = _Ripple; L.fog = _SeaFog; L.horizon = _OdHorizon.rgb; L.tint = _WaterTint2.rgb; L.foamLo = _FoamLo.rgb; L.foamHi = _FoamHi.rgb;
            float3 d = _WorldSpaceCameraPos.xyz - GetAbsolutePositionWS(i.rws);
            float dist = length(d); float3 V = TransformWorldToObjectDir(d / max(dist, 1e-4));
            float3 water = OdShade(i.sea.xz, i.sea.y, V, dist, L);
            return float4(water * (_Expo / 1.25), 1);
        }
        float4 FragDepth(V2F i) : SV_Target { return 0; }
        ENDHLSL
        Pass
        {
            Name "DepthForwardOnly" Tags { "LightMode" = "DepthForwardOnly" }
            Cull Off ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDepth
            ENDHLSL
        }
        Pass
        {
            Name "ForwardOnly" Tags { "LightMode" = "ForwardOnly" }
            Cull Off ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }
    }
}
