// OceanDrum - 영상 두 개를 섞는 단순 셰이더 (B안: 전환 영상 방식에서 사용). _Blend 0 = A, 1 = B
// ※ Unity에서 실행해 검증하지 못한 코드다.
Shader "OceanDrum/ClipBlend"
{
    Properties
    {
        _TexA ("Video A", 2D) = "black" {}
        _TexB ("Video B", 2D) = "black" {}
        _Blend ("Blend", Range(0, 1)) = 0
        _Gain ("Brightness", Range(0, 2)) = 1
        _Mirror ("Mirror left-right (0/1)", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _TexA, _TexB; float _Blend, _Gain, _Mirror;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert (appdata_base v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord.xy; return o; }
            fixed4 frag (v2f i) : SV_Target
            {
                float2 uv = i.uv; uv.x = lerp(uv.x, 1.0 - uv.x, step(0.5, _Mirror));
                fixed3 c = lerp(tex2D(_TexA, uv).rgb, tex2D(_TexB, uv).rgb, _Blend);
                return fixed4(c * _Gain, 1.0);
            }
            ENDCG
        }
    }
    FallBack Off
}
