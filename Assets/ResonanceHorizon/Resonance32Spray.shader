// WaveMotion 1217. Pass zero draws the existing FLIP spray; OdBreakImpact draws once per active row.
Shader "Resonance32/Spray"
{
    Properties
    {
        _FoamColor ("Foam colour (linear)", Vector) = (0.27, 0.47, 0.80, 1)
        _BubbleColor ("Bubble colour (linear)", Vector) = (0.03, 0.16, 0.42, 1)
        _SprayColor ("Spray colour (linear)", Vector) = (0.50, 0.74, 1.0, 1)
        _Sizes ("Radius m: foam, bubble, spray", Vector) = (0.055, 0.05, 0.024, 0)
        _Alphas ("Opacity: foam, bubble, spray", Vector) = (0.14, 0.05, 0.30, 0)
        _PartFog ("Fade into the horizon", Range(0, 0.06)) = 0.011
    }
    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }
        HLSLINCLUDE
        #pragma target 4.5
        #pragma only_renderers d3d11 playstation xboxone xboxseries vulkan metal switch
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
        TEXTURE2D_ARRAY(_HeightL0); TEXTURE2D_ARRAY(_HeightL1); TEXTURE2D_ARRAY(_HeightL2);
        #define OD_H0(uv, f) SAMPLE_TEXTURE2D_ARRAY_LOD(_HeightL0, s_linear_clamp_sampler, uv, f, 0).r
        #define OD_H1(uv, f) SAMPLE_TEXTURE2D_ARRAY_LOD(_HeightL1, s_linear_clamp_sampler, uv, f, 0).r
        #define OD_H2(uv, f) SAMPLE_TEXTURE2D_ARRAY_LOD(_HeightL2, s_linear_clamp_sampler, uv, f, 0).r
        #define OD_F0(uv, f) float2(0, 0)
        #define OD_F1(uv, f) float2(0, 0)
        #define OD_F2(uv, f) float2(0, 0)
        #define OD_MOVING_PARTICLES 1
        float _OdParticleLevel;
        #include "OceanDrumSea.cginc"
        ByteAddressBuffer _PosRaw;                          // float16 x 3 = 6 바이트씩 (파일 그대로)
        int _Base, _NFoam, _NBubble, _Set, _Tile; float _Weight, _PartFog; float4x4 _SeaToWorld;
        float4 _FoamColor, _BubbleColor, _SprayColor, _Sizes, _Alphas;
        struct V2F { float4 cs : SV_POSITION; float2 c : TEXCOORD0; float4 col : TEXCOORD1; };
        float Rnd(uint n) { n = (n << 13) ^ n; n = n * (n * n * 15731u + 789221u) + 1376312589u; return float(n & 0x7fffffffu) / 2147483647.0; }
        float3 LoadPos(uint i)
        {
            uint b = i * 6u, a = b & ~3u; uint2 w = _PosRaw.Load2(a);
            return (b & 2u) == 0u ? float3(f16tof32(w.x), f16tof32(w.x >> 16), f16tof32(w.y)) : float3(f16tof32(w.x >> 16), f16tof32(w.y), f16tof32(w.y >> 16));
        }

        float _SpraySourceFrame, _OdSprayTilt;
        float3 SprayView(float3 p){
            return TransformWorldToView(GetCameraRelativePositionWS(mul(_SeaToWorld,float4(p,1)).xyz));
        }
// Extra strips read only class 2 (spray) from the source byte range. No duplicated sheets of foam.
V2F SprayV(uint vid:SV_VertexID)
{
 V2F o=(V2F)0; o.cs=float4(0,0,-10,1);
 uint pid=vid/6, k=vid%6;
 float2 corner=float2((k==1||k==2||k==4)?1:-1,(k==2||k==4||k==5)?1:-1);
 int j=_Set;
 float3 p=LoadPos(_Base+pid);
 int idx=j*5+_Tile+2;
 float sx=32.*_Tile+((abs(_Tile)&1)!=0?-p.x:p.x)+LaneShape[idx].x;
 float2 uv=float2(sx,LaneShape[idx].w+p.z);
 float2 P=seaWorld(uv);
 PatchData b=segmentAt(P,uv,laneAt(LaneShape[idx].w));
 float l=p.z/Tail;
 float strength=saturate(1-abs(b.lv-_OdParticleLevel));
 float weight=strength*b.cover*lerp(b.foamWeight,1.38,b.burst)*_Weight*(1-smoothstep(14.55,15.98,abs(p.x)))*(1.+.45*_OdSprayTilt);
 float3 projCenter=SprayView(float3(P.x,0,P.y));
 float depthView=-projCenter.z;
 [branch] if(abs(l)<1 && weight>.008 && depthView>-5){
   // Carry the baked clearance over the blended height of this very same frame pair.
   float nativeH=_OdParticleLevel>1.5?OD_H2(b.uv,_SpraySourceFrame):OD_H1(b.uv,_SpraySourceFrame);
   OdRoll r=OdRollAt(P); float surface=r.h; weight*=1.-.9*r.weight;
   float lift=(p.y-nativeH)*_HeightScale*_OdSpace.x*_OdSpace.w*b.strength;
   // Use baked airborne particles only. Let nearby points burst in fans.
   float air=saturate(1.35*b.burst)*smoothstep(.012,.22,lift)*smoothstep(-.05,.54,surface);
   float gust=sin(p.x*2.34+.65*p.z+LaneShape[idx].x);
   float detail=sin(4.1*p.x+5.4*p.z+1.7*p.y);
   float reach=air*min(lift,1.18);
   float up=reach*(1.86+.54*gust+.38*detail+.26*b.hit);
   float forward=reach*(1.49-.38*gust);
   float3 vp=SprayView(float3(P.x+reach*(.63*gust+.32*detail),surface+(lift+up*(1.-r.weight))*(1.+.30*_OdSprayTilt),P.y+r.d+forward));
   float dist=length(vp);
   float alpha=weight*(.38+.22*smoothstep(.11,.46,lift))*smoothstep(.015,.105,lift);
   alpha*=smoothstep(2.8,8,dist)*(1-smoothstep(39,82,dist));
   float size=.0265*(.88+.23*saturate(lift*2));
   float keep=max(1.0,dist*.00138/size);
   size*=keep;
   // Break up the fixed oval outline as a spray patch thins out.
   float mist=air*(1.-.29*smoothstep(.64,1.5,lift))*lerp(.76,1.,smoothstep(7.,21.,dist));
   alpha*=(1.-.36*air*smoothstep(.56,1.2,lift))/lerp(keep,sqrt(keep),mist);
   float2 plume=corner*float2(.64+mist*(4.6+1.44*detail),.94+mist*(8.7-1.86*detail));
   plume.x+=plume.y*mist*(.61*gust+.28*detail-.55);
   vp.xy+=plume*size;
   o.cs=TransformWViewToHClip(vp);o.c=corner;
   o.col=float4(detail,gust,mist,min(.45+.12*air,alpha));
 }
 return o;
}

V2F ImpactV(uint vid:SV_VertexID){
 V2F o=(V2F)0;o.cs=float4(0,0,-10,1);
 // The draw contains one row, with the same seeds as the nine-row preview.
 int j=_Set;
 uint pid=vid/6u+uint(j)*73728u,k=vid%6u;
 float zs=LaneShape[j*5+2].w;
 int row=laneAt(zs);
 float ph=OdWrap(LaneClock[j*5+2].x+LaneClock[j*5+2].z-26.,90.)-45.;
 if(_OD32ProfilesReady<.5||ph< -9.||ph>36.||abs(zs)>38.)return o;
 uint id=pid*17+54;
 bool crown=(pid%73728u)>=24576u;
 float x=(Rnd(id)-.5)*(crown?46.:64.);
 float2 pos=seaWorld(float2(x,zs));
 PatchData b=segmentAt(pos,float2(x,zs),row);
 OdCrestFront a=OdIncomingFront(b,x,row);
 float speed=Rnd(id+1);
 if(crown){
   if(a.age<-.79||a.age>.49||a.power<.27||abs(zs)>24.)return o;
   float v=zs+a.z;
   float2 Q=seaWorld(float2(x,v));
   OdRoll r=OdRollAt(Q);
   float3 p=float3(Q.x,r.h,Q.y+r.d);
   float t=a.age;
   float time=frac(t*1.8+Rnd(id+2));
   float shedding=smoothstep(-.79,-.16,t)*(1.-smoothstep(.14,.48,t));
   float spread=(.13+.87*time)*(.55+.42*shedding);
   float fall=pow(time,2.)*.84;
   p.x+=.22*spread*(2.*Rnd(id+3)-1.);
   p.y+=spread*(.82*Rnd(id+4)-.34)-fall*(.18+.61*Rnd(id+9));
   p.z+=spread*(1.34*Rnd(id+5)-.38)-.47*Rnd(id+11);
   float3 vp=SprayView(p);
   float dist=length(vp);
   float2 corner=float2((k==1||k==2||k==4)?1:-1,(k==2||k==4||k==5)?1:-1);
   float mist=step(.50,Rnd(id+8));
   float size=lerp(.009+.025*Rnd(id+9),.054+.135*Rnd(id+9),mist)*(.83+.43*spread);
   float alpha=(.29+.51*Rnd(id+10))*shedding*smoothstep(.0,.19,time)*(1.-smoothstep(.6,1.,time))*a.power*smoothstep(.3,.81,a.power)*smoothstep(1.,5.,dist)*(1.-smoothstep(26.,52.,dist));
   float2 offset=corner*float2(.89,1.27);
   offset.x+=offset.y*.15;
   vp.xy+=offset*size;
   o.cs=TransformWViewToHClip(vp);o.c=corner;
   o.col=float4(2.*Rnd(id+11)-1.,2.*Rnd(id+12)-1.,mist,alpha*_Weight);
   return o;
 }

 float t=a.age+.01-.32*Rnd(id+2);
 float jet=.61+.27*sin(x*3.2+row)+.12*sin(x*7.2);
 float launch=(2.56+3.91*speed*speed)*(.59+.55*jet)*(.46+.54*a.power);
 if(t<0||t>.20*launch||a.power<.27)return o;
 float vx=(Rnd(id+3)-.5)*3.22+.44*sin(x*3.2);
 float vz=1.25+5.80*Rnd(id+4);
 float2 pp=seaWorld(float2(x,zs+a.z));
 float3 p=float3(pp.x+.42*(Rnd(id+5)-.5)+vx*t,.31+.24*Rnd(id+6)+launch*t-4.905*t*t,pp.y+2.4*a.power+.75*(Rnd(id+7)-.5)+(vz-5.12)*t);
 float3 vp=SprayView(p);
 float dist=length(vp);
 float2 corner=float2((k==1||k==2||k==4)?1:-1,(k==2||k==4||k==5)?1:-1);
 float mist=step(.42,Rnd(id+8));
 float size=lerp(.011+.025*Rnd(id+9),.062+.121*Rnd(id+9),mist)*(.86+.6*t);
 float alpha=(.22+.53*Rnd(id+10))*smoothstep(0.,.075,t)*(1.-smoothstep(.091*launch,.20*launch,t))*a.power*smoothstep(.3,.85,a.power)*smoothstep(1.,6.,dist)*(1.-smoothstep(26.,65.,dist));
 float2 offset=corner*float2(.87,1.32);
 offset.x+=offset.y*vx*.19;
 vp.xy+=offset*size;
 o.cs=TransformWViewToHClip(vp);o.c=corner;
 o.col=float4(2.*Rnd(id+11)-1.,2.*Rnd(id+12)-1.,mist,alpha*_Weight);
 return o;
}

        float4 Frag(V2F i) : SV_Target
        {
            float r=dot(i.c,i.c); clip(1.-r);
            float mist=i.col.b;
            float haze=pow(saturate(1.-r),2.85);
            float2 q=i.c*float2(9.2,5.4)+i.col.xy*3.2;
            float strand=OdNoise(q);
            float fine=OdNoise(q*2.82+strand);
            // Keep a translucent veil with narrow, uneven, short highlights.
            float dust=OdNoise(q*float2(5.3,4.4)+3.2*strand+i.col.xy);
            float broken=smoothstep(.38,.76,.27*strand+.28*fine+.45*dust);
            float spray=(.082+.49*broken)*pow(saturate(1.-r),1.86);
            spray*=saturate(.91-.42*i.c.y);
            return float4(lerp(float3(.72,.864,.94),float3(.76,.902,.985),mist),saturate(i.col.a*lerp(.98*haze,spray,smoothstep(.02,.49,mist))));
        }
        ENDHLSL
        Pass
        {
            Name "PatchSpray" Tags { "LightMode" = "ForwardOnly" }
            Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha, Zero One
            HLSLPROGRAM
            #pragma vertex SprayV
            #pragma fragment Frag
            ENDHLSL
        }
        Pass
        {
            Name "OdBreakImpact" Tags { "LightMode" = "OdBreakImpact" }
            Cull Off ZWrite Off ZTest LEqual Blend SrcAlpha OneMinusSrcAlpha, Zero One
            HLSLPROGRAM
            #pragma vertex ImpactV
            #pragma fragment Frag
            ENDHLSL
        }
    }
}
