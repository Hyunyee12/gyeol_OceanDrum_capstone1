// OceanDrum - 입자 버전용 물 표면 셰이더 (최종: 색은 경사 기준 + 시선 반사 30%, 해 반사 기본 꺼짐. 기본값 = 비교 영상 설정) (Built-in, Unlit 계산)
// OceanDrum/HeightmapWave 와 같은 데이터·같은 식을 쓰되, 반사 방향을 실제 시선으로 계산한다.
//  - 위에서 수직으로 보면 기존 식과 같은 값이 나온다 (반사 벡터의 위쪽 성분 = 기존 rz, 진행 방향 성분 = 기존 rx).
//  - 비스듬히 보면 프레넬(비스듬할수록 하늘 반사 증가) + 해 하이라이트 + 마루 투과광으로 높낮이가 읽힌다.
//  - 포말 입자를 같이 쓸 때는 _FoamMapWeight 로 표면에 칠하는 진한 포말을 줄인다 (입자가 그 자리를 채움).
Shader "OceanDrum/HeightmapWaveLit"
{
    Properties
    {
        _Level ("Level 0..2", Range(0, 2)) = 0
        _HeightScale ("Height scale", Range(0, 3)) = 1
        _FoamGain ("Foam gain", Range(0, 3)) = 1
        _FoamMapWeight ("Surface foam (0 = particles only)", Range(0, 1)) = 1
        _Sky ("Sky reflection", Float) = 2.2
        _SkyPow ("Sky power", Float) = 1.25
        _SkyBack ("Sky back", Float) = 0.3
        _CrestGlow ("Crest glow", Float) = 0.35
        _Expo ("Exposure", Float) = 1.25
        _SunDir ("Sun direction (to sun)", Vector) = (0.25, 0.55, 0.8, 0)
        _Sun ("Sun highlight (0 = off)", Float) = 0
        _SunPow ("Sun sharpness", Float) = 350
        _Fresnel ("Grazing reflection", Float) = 0.15
        _Translucent ("Crest translucency", Float) = 0.1
        _ViewDep ("View-dependent reflection 0 = video look, 1 = physical", Range(0, 1)) = 0.3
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
            float _Frames, _FrameA, _FrameT, _Level, _HeightScale, _FoamGain, _FoamMapWeight, _Sky, _SkyPow, _SkyBack, _CrestGlow, _Expo, _Sun, _SunPow, _Fresnel, _Translucent, _ViewDep;
            float4 _TexelMeters, _SunDir, _LoopBlend;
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
            float SampleHeight(float2 uv, float frame, float fraction)
            {
                float lv = ODLocal(uv, _Level), lo = min(floor(lv), 1), w = lv - lo, fb = frame + 1;
                float a0 = UNITY_SAMPLE_TEX2DARRAY_LOD(_HeightArr, MapUV(uv, lo, frame), 0).r;
                float a1 = UNITY_SAMPLE_TEX2DARRAY_LOD(_HeightArr, MapUV(uv, lo, fb), 0).r;
                float b0 = UNITY_SAMPLE_TEX2DARRAY_LOD(_HeightArr, MapUV(uv, lo + 1, frame), 0).r;
                float b1 = UNITY_SAMPLE_TEX2DARRAY_LOD(_HeightArr, MapUV(uv, lo + 1, fb), 0).r;
                return lerp(lerp(a0, a1, fraction), lerp(b0, b1, fraction), w);
            }
            float H(float2 uv)
            {
                float h = SampleHeight(uv, _FrameA, _FrameT);
                if (_LoopBlend.z > 0) h = lerp(h, SampleHeight(uv, _LoopBlend.x, _LoopBlend.y), _LoopBlend.z);
                return h * _HeightScale;
            }
            float2 SampleFoam(float2 uv, float frame, float fraction)
            {
                float lv = ODLocal(uv, _Level), lo = min(floor(lv), 1), w = lv - lo, fb = frame + 1;
                float2 a = lerp(UNITY_SAMPLE_TEX2DARRAY(_FoamArr, MapUV(uv, lo, frame)).rg, UNITY_SAMPLE_TEX2DARRAY(_FoamArr, MapUV(uv, lo, fb)).rg, fraction);
                float2 b = lerp(UNITY_SAMPLE_TEX2DARRAY(_FoamArr, MapUV(uv, lo + 1, frame)).rg, UNITY_SAMPLE_TEX2DARRAY(_FoamArr, MapUV(uv, lo + 1, fb)).rg, fraction);
                return lerp(a, b, w);
            }
            float2 Foam(float2 uv)
            {
                float2 foam = SampleFoam(uv, _FrameA, _FrameT);
                if (_LoopBlend.z > 0) foam = lerp(foam, SampleFoam(uv, _LoopBlend.x, _LoopBlend.y), _LoopBlend.z);
                return saturate(foam * _FoamGain);
            }
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float h : TEXCOORD1; float3 wpos : TEXCOORD2; };
            v2f vert (appdata_base v)
            {
                v2f o; float h = H(v.texcoord.xy); float4 p = v.vertex; p.y += h;
                o.pos = UnityObjectToClipPos(p); o.uv = v.texcoord.xy; o.h = h; o.wpos = mul(unity_ObjectToWorld, p).xyz; return o;
            }
            float sstep(float a, float b, float x) { float t = saturate((x - a) / (b - a)); return t * t * (3 - 2 * t); }
            fixed4 frag (v2f i) : SV_Target
            {
                float2 e = _TexelMeters.zw;
                float gx = (H(i.uv + float2(e.x, 0)) - H(i.uv - float2(e.x, 0))) / (2 * _TexelMeters.x);
                float gz = (H(i.uv + float2(0, e.y)) - H(i.uv - float2(0, e.y))) / (2 * _TexelMeters.y);
                float3 n = normalize(UnityObjectToWorldNormal(normalize(float3(-gx, 1, -gz))));
                float3 V = normalize(_WorldSpaceCameraPos - i.wpos);
                if (unity_OrthoParams.w > 0.5) V = normalize(UNITY_MATRIX_V[2].xyz);       // orthographic: parallel rays (view-matrix row 2 = direction back toward the camera)
                // colour from the slope like the video renderer (= the reflection seen from straight above), only partly from the real view direction:
                // seen from the side, real reflection would turn all flat water into bright horizon sky and lose the look
                float3 R = normalize(lerp(reflect(float3(0, -1, 0), n), reflect(-V, n), _ViewDep));
                // sky reflection: same formula as the video renderer, driven by the real reflected ray
                float low = pow(saturate(1 - max(R.y, 0)), _SkyPow), side = _SkyBack + (1 - _SkyBack) * saturate(0.5 * R.z + 0.5);
                float I = low * side * _Sky;
                float nv = saturate(dot(n, V)), fres = pow(1 - nv, 5);
                float3 col = I * float3(0.016, 0.151, 1.0) + float3(0.0, 0.002, 0.01);
                col += fres * _Fresnel * float3(0.05, 0.25, 0.9);                           // grazing angles pick up more sky (0 in top view)
                col += sstep(0.45, 2.0, i.h) * _CrestGlow * float3(0.01, 0.16, 0.8);
                col += saturate(i.h) * saturate(1 - nv) * _Translucent * float3(0.0, 0.25, 0.55); // light through thin, high water seen from the side
                float2 f = Foam(i.uv) * _FoamMapWeight;
                float3 L = normalize(_SunDir.xyz); float3 Rv = reflect(-V, n);
                col += pow(saturate(dot(Rv, L)), _SunPow) * _Sun * saturate(1 - 2 * (f.r + f.g)) * float3(0.8, 0.9, 1.0);   // sun glint on open water only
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
