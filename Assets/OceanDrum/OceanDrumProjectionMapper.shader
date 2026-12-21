Shader "Hidden/OceanDrum/ProjectionMapper"
{
    Properties
    {
        _MainTex ("Projection image", 2D) = "black" {}
        [HideInInspector] _ProjectionEncodeSRGB ("Encode projection for SDR output", Float) = 0
    }
    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest Always Blend Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MapRow0, _MapRow1, _MapRow2;
            float _Grid, _TopMask, _MirrorX, _ProjectionEncodeSRGB;

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 rectUV : TEXCOORD0;
            };

            Varyings Vertex(float4 position : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(position);
                output.rectUV = uv;
                return output;
            }

            float4 Fragment(Varyings input) : SV_Target
            {
                float3 screen = float3(input.rectUV.x, 1.0 - input.rectUV.y, 1.0);
                if (screen.y < _TopMask) return float4(0, 0, 0, 1);
                float weight = dot(_MapRow2.xyz, screen);
                if (weight <= 0.0001) return float4(0, 0, 0, 1);
                float2 uv = float2(dot(_MapRow0.xyz, screen), dot(_MapRow1.xyz, screen)) / weight;
                if (any(uv < 0.0) || any(uv > 1.0)) return float4(0, 0, 0, 1);

                if (_Grid > 0.5)
                {
                    float2 gridUV = uv * float2(16, 9);
                    float2 grid = abs(frac(gridUV - 0.5) - 0.5) / max(fwidth(gridUV), 0.001);
                    float lines = 1.0 - smoothstep(0.5, 1.4, min(grid.x, grid.y));
                    float2 edge = min(uv, 1.0 - uv) / max(fwidth(uv), 0.0001);
                    float border = 1.0 - smoothstep(1.2, 2.8, min(edge.x, edge.y));
                    float3 color = lerp(float3(0.025, 0.074, 0.10), float3(0.55, 0.88, 0.94), lines);
                    return float4(lerp(color, float3(1.0, 0.74, 0.25), border), 1);
                }
                float3 color = tex2D(_MainTex, float2(lerp(uv.x, 1.0 - uv.x, _MirrorX), 1.0 - uv.y)).rgb;
                if (_ProjectionEncodeSRGB > 0.5)
                    color = float3(LinearToGammaSpaceExact(color.r),
                        LinearToGammaSpaceExact(color.g), LinearToGammaSpaceExact(color.b));
                return float4(color, 1);
            }
            ENDHLSL
        }
    }
}
