// OceanDrum - 방식 2 셰이더: 높이 맵(3단계 x 프레임)으로 정점을 올리고, 같은 맵으로 법선·색을 계산한다 (Built-in 렌더 파이프라인, Unlit)
// ※ Unity에서 컴파일해 보지 못했다. 같은 계산을 파이썬으로 옮겨 미리보기 영상을 만든 것까지만 확인했다 (README_3D.md).
// 색 계산은 Blender 쪽 탑뷰 렌더러(tsr9)의 식을 옮긴 것: 위에서 내려다본 하늘 반사 + 마루 빛 + 포말. 프로젝트를 Linear 색 공간으로 둘 것.
Shader "OceanDrum/HeightmapWave"
{
    Properties
    {
        _Level ("Level 0..2", Range(0, 2)) = 0
        _HeightScale ("Height scale", Range(0, 3)) = 1
        _FoamGain ("Foam gain", Range(0, 3)) = 1
        _Sky ("Sky reflection", Float) = 2.2
        _SkyPow ("Sky power", Float) = 1.25
        _SkyBack ("Sky back", Float) = 0.3
        _CrestGlow ("Crest glow", Float) = 0.35
        _Expo ("Exposure", Float) = 1.25
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma require 2darray
            #include "UnityCG.cginc"
            #include "OceanDrumLocal.cginc"
            UNITY_DECLARE_TEX2DARRAY(_HeightArr);
            UNITY_DECLARE_TEX2DARRAY(_FoamArr);
            float _Frames, _FrameA, _FrameT, _Level, _HeightScale, _FoamGain, _Sky, _SkyPow, _SkyBack, _CrestGlow, _Expo;
            float4 _TexelMeters;     // x,y = metres per texel, z,w = 1/width, 1/height

            // 단계 li(0..2)의 프레임 f 슬라이스 번호
            float _MapsPerSlice, _WrapFrames;
            float3 MapUV(float2 uv, float level, float frame)
            {
                float map = level * _Frames + (_WrapFrames > 0.5 ? fmod(frame, _Frames) : min(frame, _Frames - 1));
                float layers = max(1, _MapsPerSlice);
                if (layers == 1) return float3(uv, map);
                float halfTexel = _TexelMeters.z * 0.5;
                float x = clamp(uv.x, halfTexel, 1 - halfTexel);
                return float3((x + fmod(map, layers)) / layers, uv.y, floor(map / layers));
            }
            // 세기 _Level 에 맞게 두 단계, 두 프레임을 섞은 높이(m)
            float H(float2 uv)
            {
                float lv = ODLocal(uv, _Level), lo = min(floor(lv), 1), w = lv - lo, fb = _FrameA + 1;
                float a0 = UNITY_SAMPLE_TEX2DARRAY_LOD(_HeightArr, MapUV(uv, lo, _FrameA), 0).r;
                float a1 = UNITY_SAMPLE_TEX2DARRAY_LOD(_HeightArr, MapUV(uv, lo, fb), 0).r;
                float b0 = UNITY_SAMPLE_TEX2DARRAY_LOD(_HeightArr, MapUV(uv, lo + 1, _FrameA), 0).r;
                float b1 = UNITY_SAMPLE_TEX2DARRAY_LOD(_HeightArr, MapUV(uv, lo + 1, fb), 0).r;
                return lerp(lerp(a0, a1, _FrameT), lerp(b0, b1, _FrameT), w) * _HeightScale;
            }
            float2 Foam(float2 uv)
            {
                float lv = ODLocal(uv, _Level), lo = min(floor(lv), 1), w = lv - lo, fb = _FrameA + 1;
                float2 a = lerp(UNITY_SAMPLE_TEX2DARRAY(_FoamArr, MapUV(uv, lo, _FrameA)).rg, UNITY_SAMPLE_TEX2DARRAY(_FoamArr, MapUV(uv, lo, fb)).rg, _FrameT);
                float2 b = lerp(UNITY_SAMPLE_TEX2DARRAY(_FoamArr, MapUV(uv, lo + 1, _FrameA)).rg, UNITY_SAMPLE_TEX2DARRAY(_FoamArr, MapUV(uv, lo + 1, fb)).rg, _FrameT);
                return saturate(lerp(a, b, w) * _FoamGain);
            }
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float h : TEXCOORD1; };
            v2f vert (appdata_base v)
            {
                v2f o; float h = H(v.texcoord.xy);
                float4 p = v.vertex; p.y += h;                    // 실제 메시를 위로 민다
                o.pos = UnityObjectToClipPos(p); o.uv = v.texcoord.xy; o.h = h; return o;
            }
            float sstep(float a, float b, float x) { float t = saturate((x - a) / (b - a)); return t * t * (3 - 2 * t); }
            fixed4 frag (v2f i) : SV_Target
            {
                float2 e = _TexelMeters.zw;
                float gx = (H(i.uv + float2(e.x, 0)) - H(i.uv - float2(e.x, 0))) / (2 * _TexelMeters.x);
                float gy = (H(i.uv + float2(0, e.y)) - H(i.uv - float2(0, e.y))) / (2 * _TexelMeters.y);
                float nz = rsqrt(1 + gx * gx + gy * gy), npar = -gy * nz, rz = 2 * nz * nz - 1, rx = 2 * nz * npar;
                float low = pow(saturate(1 - max(rz, 0)), _SkyPow), side = _SkyBack + (1 - _SkyBack) * saturate(0.5 * rx + 0.5);
                float I = low * side * _Sky;
                float3 col = I * float3(0.016, 0.151, 1.0) + float3(0.0, 0.002, 0.01);
                col += sstep(0.45, 2.0, i.h) * _CrestGlow * float3(0.01, 0.16, 0.8);
                float2 f = Foam(i.uv);                            // r = 진한 포말, g = 포말 막 / 거품 섞인 물
                col = lerp(col, float3(0.10, 0.40, 0.95) * (0.75 + 0.25 * saturate(I * 2)), f.g * 0.42);
                float3 foamCol = lerp(float3(0.192, 0.48, 1.0), float3(0.54, 0.784, 1.0), f.r) * 0.79;
                col = lerp(col, foamCol, f.r * 0.97);
                col = 1 - exp(-max(col, 0) * _Expo);
                return fixed4(col, 1);
            }
            ENDCG
        }
    }
    FallBack Off
}
