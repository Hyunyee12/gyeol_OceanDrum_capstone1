// v3.2 HDRP 시험용. 물, 물보라, 하늘에 각각 새 머티리얼을 연결한다.
Shader "Resonance32/Sky"
{
    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Opaque" "Queue" = "Geometry+10" }
        HLSLINCLUDE
        #pragma target 4.5
        #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
        #define OD_H0(uv, f) 0.0
        #define OD_H1(uv, f) 0.0
        #define OD_H2(uv, f) 0.0
        #define OD_F0(uv, f) float2(0, 0)
        #define OD_F1(uv, f) float2(0, 0)
        #define OD_F2(uv, f) float2(0, 0)
        #include "OceanDrumSea.cginc"
        float4 _OdHorizon, _OdMid, _OdTop;
        struct V2F { float4 cs : SV_POSITION; };
        V2F Vert(uint id : SV_VertexID)
        {
            V2F o; float2 q = float2((id << 1) & 2, id & 2) * 2.0 - 1.0;
            #if UNITY_REVERSED_Z
            o.cs = float4(q, 0.0000005, 1);
            #else
            o.cs = float4(q, 0.9999995, 1);
            #endif
            return o;
        }
        float4 Frag(V2F i) : SV_Target
        {
            float3 p = ComputeWorldSpacePosition(i.cs.xy * _ScreenSize.zw, 0.5, UNITY_MATRIX_I_VP);
            float3 d = normalize(p - GetCameraRelativePositionWS(_WorldSpaceCameraPos.xyz));
            float3 c = OdSky(d, _OdHorizon.rgb, _OdMid.rgb, _OdTop.rgb, _OdHorizon.w);
            c = lerp(float3(.013,.043,.112),c,smoothstep(-.003,.007,d.y));
            c += (frac(sin(dot(i.cs.xy, float2(12.9898, 78.233))) * 43758.5453) - 0.5) * 0.0008;             // 띠 무늬 방지
            return float4(max(c, 0.0), 1);
        }
        ENDHLSL
        Pass
        {
            Name "ForwardOnly" Tags { "LightMode" = "ForwardOnly" }
            Cull Off ZWrite Off ZTest LEqual
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }
    }
}
