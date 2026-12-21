#ifndef OD_LOCAL_INCLUDED
#define OD_LOCAL_INCLUDED
float4 _MicMix, _Mic12, _Mic3, _Radius;
float ODInfluence(float2 uv, float2 centre)
{
    float2 d = (uv - centre) / max(_Radius.xy, 0.03);
    return exp2(-0.72134752 * dot(d,d));
}
float ODLocal(float2 uv, float globalLevel)
{
    float3 influence = float3(ODInfluence(uv, _Mic12.xy), ODInfluence(uv, _Mic12.zw),
                              ODInfluence(uv, _Mic3.xy));
    float floorMix = min(min(_MicMix.x, _MicMix.y), _MicMix.z);
    float3 contribution = (_MicMix.xyz - floorMix) * influence;
    float amount = floorMix + max(max(contribution.x, contribution.y), contribution.z);
    return clamp(globalLevel * amount, 0.0, 2.0);
}
#endif
