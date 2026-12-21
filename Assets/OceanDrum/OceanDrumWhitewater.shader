// OceanDrum - FLIP 포말·거품·물보라 입자를 3D 공간에 그리는 셰이더 (최종: 기본값 = 비교 영상 설정) (Built-in, DX11 / shader model 4.5)
// 입자 위치는 Blender FLIP 캐시에서 프레임마다 뽑은 실제 위치(바다 기준 좌표, y = 잔잔한 수면 위 높이 m).
// 정점 셰이더가 입자 하나를 카메라를 향한 작은 사각형으로 펼치고, 그 자리의 수면 높이(높이 맵)를 읽어
//  - 수면 위: 그대로(포말 덩어리·물보라는 실제로 솟아 있음)
//  - 수면 아래: 깊을수록 투명하고 푸르게 (물속 거품이 비쳐 보이는 느낌)
// 로 그린다. 순서 정렬 없이 겹쳐 그리는 반투명 입자라 촘촘한 곳일수록 하얗게 쌓인다.
Shader "OceanDrum/Whitewater"
{
    Properties
    {
        _FoamColor ("Foam colour", Color) = (0.575, 0.75, 0.975, 1)
        _BubbleColor ("Bubble colour", Color) = (0.34, 0.5, 0.72, 1)
        _SprayColor ("Spray colour", Color) = (0.85, 0.975, 1.15, 1)
        _WaterTint ("Under-water tint", Color) = (0.03, 0.2, 0.6, 1)
        _SizeFoam ("Foam radius m", Float) = 0.075
        _SizeBubble ("Bubble radius m", Float) = 0.06
        _SizeSpray ("Spray radius m", Float) = 0.0525
        _AlphaFoam ("Foam opacity", Float) = 0.22
        _AlphaBubble ("Bubble opacity", Float) = 0.09
        _AlphaSpray ("Spray opacity", Float) = 0.55
        _FadeDepth ("Under-water fade depth m", Float) = 0.22
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            ZWrite Off ZTest Always Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "UnityCG.cginc"
            #include "OceanDrumLocal.cginc"
            StructuredBuffer<float3> _Pos;
            uint _Base, _NFoam, _NBubble, _NSpray;
            float _Weight, _HeightScale, _Slice, _Level, _SourceLevel;
            float _MapsPerSlice, _MapTexelX;
            float4x4 _SeaToWorld;
            float _ExplicitCamera;
            float4x4 _ParticleView, _ParticleProjection;
            UNITY_DECLARE_TEX2DARRAY(_HeightArr);
            float4 _FoamColor, _BubbleColor, _SprayColor, _WaterTint;
            float _SizeFoam, _SizeBubble, _SizeSpray, _AlphaFoam, _AlphaBubble, _AlphaSpray, _FadeDepth;
            struct v2f { float4 pos : SV_POSITION; float2 c : TEXCOORD0; float4 col : TEXCOORD1; };
            float hash(uint n) { n = (n << 13U) ^ n; n = n * (n * n * 15731U + 789221U) + 1376312589U; return float(n & 0x7fffffffU) / float(0x7fffffff); }
            v2f vert (uint vid : SV_VertexID)
            {
                v2f o; uint pid = vid / 6, k = vid % 6;
                float2 corners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };
                float2 c = corners[k];
                uint type = pid < _NFoam ? 0 : (pid < _NFoam + _NBubble ? 1 : 2);
                float3 p = _Pos[_Base + pid]; p.y *= _HeightScale;
                float2 uv = float2((p.x + 16) / 32, (p.z + 9) / 18);
                float weight = _Weight * saturate(1 - abs(ODLocal(uv, _Level) - _SourceLevel));
                float3 mapUV = float3(uv, _Slice);
                if (_MapsPerSlice > 1)
                {
                    float x = clamp(uv.x, _MapTexelX * 0.5, 1 - _MapTexelX * 0.5);
                    mapUV = float3((x + fmod(_Slice, _MapsPerSlice)) / _MapsPerSlice, uv.y, floor(_Slice / _MapsPerSlice));
                }
                float hs = UNITY_SAMPLE_TEX2DARRAY_LOD(_HeightArr, mapUV, 0).r * _HeightScale;
                float depth = hs - p.y;                                                  // > 0 : under the water surface
                float rnd = hash(pid * 7919U + _Base);
                float size = (type == 0 ? _SizeFoam : (type == 1 ? _SizeBubble : _SizeSpray)) * (0.6 + 0.8 * rnd);
                float alpha = (type == 0 ? _AlphaFoam : (type == 1 ? _AlphaBubble : _AlphaSpray)) * (0.7 + 0.6 * hash(pid * 104729U + 7U));
                float3 col = type == 0 ? _FoamColor.rgb : (type == 1 ? _BubbleColor.rgb : _SprayColor.rgb);
                float under = depth > 0 ? exp(-depth / _FadeDepth) : 1;
                col = lerp(lerp(col, _WaterTint.rgb, 0.5), col, under); alpha *= lerp(0.04, 1, under);   // under water: faint, half tinted
                col *= 0.85 + 0.3 * saturate(p.y - hs + 0.3);                              // a little brighter where it stands above the water
                float4 wp = mul(_SeaToWorld, float4(p, 1));
                float4 vp = _ExplicitCamera > 0.5 ? mul(_ParticleView, wp) : mul(UNITY_MATRIX_V, wp);
                vp.xy += c * size;
                o.pos = _ExplicitCamera > 0.5 ? mul(_ParticleProjection, vp) : mul(UNITY_MATRIX_P, vp);
                o.c = c; o.col = float4(col, alpha * weight);
                if (weight <= 0.001 || uv.x < 0 || uv.x > 1 || uv.y < 0 || uv.y > 1) o.pos = float4(0, 0, -10, 1);   // culled
                return o;
            }
            fixed4 frag (v2f i) : SV_Target
            {
                float r2 = dot(i.c, i.c); if (r2 > 1) discard;
                float a = i.col.a * pow(1 - r2, 1.5);
                return fixed4(i.col.rgb, a);
            }
            ENDCG
        }
    }
    FallBack Off
}
