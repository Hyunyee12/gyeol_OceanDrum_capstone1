// OceanDrum 120초 바다 - 공통 계산 (물 표면 셰이더와 입자 셰이더가 같이 쓴다)
// 30초 데이터(L1~L3)를 그대로 두고, 파도 2~4개 묶음(세트)마다 좌우 반전·옆 이동·부서지는 위치·휘어짐·크기를 바꿔 이어 붙인다.
//  - 세트가 바뀌는 경계는 파도와 같은 속도로 해변 쪽으로 움직이고, 항상 파도 사이 골에 놓인다 -> 섞이는 게 눈에 안 띈다.
//  - 데이터 범위(32 x 18 m) 바깥:
//      옆   : 거울처럼 접되 11.25초(파도 3개) 다른 시각을 써서 좌우가 똑같아 보이지 않게, 경계 5 m 는 섞어서 이어 붙임
//      먼바다: 파도는 앞으로 나아가므로 "몇 초 뒤 가장자리 높이" = "지금 먼바다 높이" 로 늘림
//      해변 : "몇 초 전 가장자리 높이" 로 늘리며 서서히 잦아듦
#ifndef OCEANDRUM_SEA_INCLUDED
#define OCEANDRUM_SEA_INCLUDED
#define OD_MAX 16
float4 _OdA[OD_MAX];   // 시작 시각 s, 데이터 시각 차이 s, 좌우(+1/-1), 옆 이동 m
float4 _OdB[OD_MAX];   // 부서지는 위치 이동 m, 휘어짐 m, 휘어짐 파수, 휘어짐 위상
float4 _OdC[OD_MAX];   // 파고 배율, 포말 배율, -, -
float4 _OdSpace;       // 바다 전체 배율, 옆 이동 m, 앞뒤 이동 m(- = 먼바다 쪽에서 부서짐), 파고 추가 배율
float4 _OdDyn;         // 물마루가 앞으로 기우는 정도, 물보라 튀는 높이 배율, 먼바다 너울 키움, 파도마다 높이 차이(0 = 거의 같음)
float _OdCount, _OdLoop, _OdBlend, _OdTime, _OdExtend;
float _Frames, _Fps, _Level, _HeightScale, _FoamGain;

// 파도가 z = -9 (데이터의 먼바다 끝) 에서 z 까지 오는 데 걸리는 시간(초). 데이터에서 잰 값
float4 _OdWaves[32],_OdStrike;
float4 LaneClock[45],LaneShape[45],LaneLook[45],RowX[9];
float4 _OdMotion; // toward this wall (+) / away (-), local hit, row, opposite hit
float4 TravelAge,TravelGain,MicZones,_DrumEye,_DrumRight,_DrumForward,_DrumMicX;
float _OdFloorZones;
float OdTau(float z)
{
    float s = clamp(z + 9.0, 0.0, 18.0);
    return min(z + 9.0, 0.0) / 4.6 + 0.22 * s + 0.002 * s * s + max(z - 9.0, 0.0) * 0.30;
}
float2 OdToSea(float2 P) { return (P - _OdSpace.yz) / _OdSpace.x; }        // 화면 속 위치 -> 데이터 기준 위치
float OdWrap(float a, float b) { return a - b * floor(a / b); }

// 위치 P(x, z) 의 파도가 속한 세트 번호와, 바로 앞 세트와 섞는 비율
void OdSet(float zw, out int k, out int kPrev, out float w)
{
    float z = (zw - _OdSpace.z) / _OdSpace.x, th = OdWrap(_OdTime - OdTau(z), _OdLoop); int n = int(_OdCount); k = 0;
    for (int i = 1; i < OD_MAX; i++) { if (i < n && th >= _OdA[i].x) k = i; }
    kPrev = k == 0 ? n - 1 : k - 1;
    w = smoothstep(0.0, _OdBlend, th - _OdA[k].x);
}

#define OD_TILE_SEC 11.25
// 파도마다 다른 높이. 파도와 함께 움직이는 값이라 한 파도는 끝까지 자기 높이를 유지하고, 물마루를 따라서도 높낮이가 생긴다 (120초에 딱 맞게 반복)
// One value per advancing FLIP crest. The phase moves through +Z with OdTau.
// Crossfade neighbouring values only in the troughs, including 31 -> 0.
float OdLocalLevel(float z)
{
    if (_OdWaves[0].w < 0.5) return clamp(_Level, 0.0, 2.0);
    float offset = (_OdTime - 3.56 - z*(3.33333333/12.25)) / 3.75;
    float band = OdWrap(offset, 32.0);
    int a = min(31, (int)band);
    int b = (a + 1) & 31;
    return lerp(_OdWaves[a].x, _OdWaves[b].x, smoothstep(0.25, 0.75, band-a));
}
float OdAccent(float2 q)
{
    // 3.75초마다 되풀이하지 않고 120초 전체에서 단 하나의 띠만 고른다.
    float phase = _OdTime - 1.56 - q.y*(3.33333333/12.25) - _OdStrike.x;
    float dt = abs(OdWrap(phase + 60.0, 120.0) - 60.0);
    float ridge = 1.0 - smoothstep(0.28, 1.05, dt);
    float span = 1.0 - smoothstep(2.0, 14.0, abs(q.x - _OdStrike.z));
    return _OdStrike.y * ridge * span * (1.0 - smoothstep(12.0, 18.0, abs(q.y)));
}
float OdAmp(int k, float2 q)
{
    float th = (_OdTime - OdTau(q.y)) * 6.283185 / 120.0;
    float e = 0.34 * sin(th * 7.0 + 0.6) + 0.30 * sin(th * 11.0 + 2.1) + 0.22 * sin(th * 17.0 + 4.0) + 0.24 * sin(q.x * 0.21 + th * 5.0) + 0.16 * sin(q.x * 0.47 - th * 9.0 + 1.3);
    float a = _OdC[k].x * max(1.0 + _OdDyn.w * e, 0.25); a = a > 1.05 ? 1.05 + 0.5 * (a - 1.05) : a;
    // 기존에 매우 높은 파도는 추가 증폭을 줄인다. 기존 값 자체는 깎지 않는다.
    return a + min(a * OdAccent(q), max(0.0, 1.50 - a));      // 너무 커서 카메라를 덮는 파도는 눌러 줌
}
float OdFoamAmt(float a) { return lerp(1.0, smoothstep(0.30, 1.0, a), saturate(_OdDyn.w)); }                    // 낮은 파도는 덜 부서짐
// 세트 k 에서 P 가 데이터의 어디(uv)·몇 번째 프레임인지. fr2 = 옆 조각의 프레임, att = (높이 감쇠, 포말 감쇠, 옆 조각과 섞는 비율)
void OdMap(int k, float2 P, out float2 uv, out float3 fr, out float3 fr2, out float3 att)
{
    float4 A = _OdA[k], B = _OdB[k]; float far = smoothstep(45.0, 150.0, length(P - float2(15.0, -6.0))); P = OdToSea(P);   // 아주 먼 파도는 낮춰서 산처럼 안 보이게
    float zp = P.y - B.x - B.y * sin(B.z * P.x + B.w), xp = A.z * (P.x - A.w);
    float U = xp / 32.0 + 0.5, n = floor(U), q = U - n, u = OdWrap(n, 2.0) < 0.5 ? q : 1.0 - q;
    float amp = OdAmp(k, P), up = max(-8.9 - zp, 0.0), dn = max(zp - 8.9, 0.0);
    uv = float2(clamp(u, 0.0016, 0.9984), clamp((zp + 9.0) / 18.0, 0.0056, 0.9944));
    float t = _OdTime + A.y + up / 4.6 - dn / 3.4, n2 = q < 0.5 ? n - 1.0 : n + 1.0;
    float f = OdWrap((t + n * OD_TILE_SEC) * _Fps, _Frames), f0 = min(floor(f), _Frames - 1.0); fr = float3(f0, OdWrap(f0 + 1.0, _Frames), f - f0);
    f = OdWrap((t + n2 * OD_TILE_SEC) * _Fps, _Frames); f0 = min(floor(f), _Frames - 1.0);      fr2 = float3(f0, OdWrap(f0 + 1.0, _Frames), f - f0);
    att = float3((1.0 - 0.85 * far) * amp * (1.0 + _OdDyn.z * smoothstep(0.0, 12.0, up)) * exp(-up * 0.004 - dn * 0.10), _OdC[k].y * OdFoamAmt(amp) * exp(-dn * 0.26) * smoothstep(-9.0, -7.2, zp), 0.5 - 0.5 * smoothstep(0.0, 2.5, min(q, 1.0 - q) * 32.0));
}
float OdLevH(float2 uv, float3 fr, float lv)
{
    float mid = lerp(OD_H1(uv, fr.x), OD_H1(uv, fr.y), fr.z);
    float other = mid;
    if (lv < 1.0) other = lerp(OD_H0(uv, fr.x), OD_H0(uv, fr.y), fr.z);
    else other = lerp(OD_H2(uv, fr.x), OD_H2(uv, fr.y), fr.z);
    return lerp(mid, other, abs(lv - 1.0));
}
float2 OdLevF(float2 uv, float3 fr, float lv)
{
    float2 mid = lerp(OD_F1(uv, fr.x), OD_F1(uv, fr.y), fr.z);
    float2 other = mid;
    if (lv < 1.0) other = lerp(OD_F0(uv, fr.x), OD_F0(uv, fr.y), fr.z);
    else other = lerp(OD_F2(uv, fr.x), OD_F2(uv, fr.y), fr.z);
    return lerp(mid, other, abs(lv - 1.0));
}
// X and depth are relative to the reference view, not a fixed wall length.
// The moving gain changes which baked FLIP layer is dominant. It never creates a new crest.
// X and depth are relative to the reference view, not a fixed wall length.
// The moving gain changes which baked FLIP layer is dominant. It never creates a new crest.
float micAt(float2 P){
 if(MicZones.w<.5)return 1.;
 float3 d=float3(P.x,0,P.y)-_DrumEye.xyz;
 float depth=max(.25,dot(d,_DrumForward.xyz));
 float x=.5+.5*dot(d,_DrumRight.xyz)*_DrumEye.w/depth;
 float front=saturate((max(_DrumEye.y,4.)/depth-.12)*1.48);
 float3 source=_DrumMicX.xyz;
 float3 strength=MicZones.xyz;
 float3 dx=saturate(x)-source;
 float3 bias=source+(front-.2)*(.5-source)*.68*(1.-_OdFloorZones);
 float3 proximity=1-smoothstep(.06,lerp(.48,.23,_OdFloorZones),abs(bias-saturate(x)));
 float peak=max(strength.x,max(strength.y,strength.z));
 float floorW=min(strength.x,min(strength.y,strength.z));
 float3 weights=proximity*strength;
 float focus=max(floorW,max(weights.x,max(weights.y,weights.z)));
 float3 arrival=abs(dx)*1.28+.63*front;
 float3 elapsed=TravelAge.xyz-arrival;
 float3 pulse=(1-smoothstep(.025,.39,abs(elapsed-.10)))*TravelGain.xyz;
 float moving=max(pulse.x,max(pulse.y,pulse.z));
 moving*=lerp(1.,focus,_OdFloorZones);
 float outside=lerp(.43,.16,_OdFloorZones);
 float response=lerp(lerp(outside,1.,focus),1.13,moving);
 return lerp(1.,response,saturate(peak*2));
}
// Smoothly varying exposure carried with the crest. Keeps long, unbroken runs between bursts.
float crestWindow(float2 P){
 float2 q=OdToSea(P);
 float a=(_OdTime-OdTau(q.y))*.05235987756;
 float open=.44+.28*sin(a*9+.14*q.x)+.23*sin(a*5-.22*q.x+.82)+.15*sin(a*13-.095*q.x+1.9);
 return smoothstep(.03,.78,open);
}

float OdTakeH(int k, float2 P)
{
    float2 uv; float3 fr, fr2, att; OdMap(k, P, uv, fr, fr2, att);
    float lv=min(2.,OdLocalLevel(OdToSea(P).y)*micAt(P)*(.90+.1*crestWindow(P)));
    float h = OdLevH(uv, fr, lv); if (att.z > 0.001) h = lerp(h, OdLevH(uv, fr2, lv), att.z);
    return h * att.x * _HeightScale * _OdSpace.x * _OdSpace.w;
}
float2 OdTakeF(int k, float2 P)
{
    float2 uv; float3 fr, fr2, att; OdMap(k, P, uv, fr, fr2, att);
    float lv=min(2.,OdLocalLevel(OdToSea(P).y)*micAt(P)*(.90+.1*crestWindow(P)));
    float2 f = OdLevF(uv, fr, lv); if (att.z > 0.001) f = lerp(f, OdLevF(uv, fr2, lv), att.z);
    f.x *= 1.0 + 0.55 * OdAccent(OdToSea(P)); // 기존에 있는 짙은 포말만
    if(_OdWaves[0].z>.5){ float4 B=_OdB[k]; float2 pt=OdToSea(P); float localZ=pt.y-B.x-B.y*sin(B.z*pt.x+B.w); f*=1-smoothstep(7.0,9.1,localZ); } return saturate(f * att.y * _FoamGain * (.62+.38*crestWindow(P)));
}
// 솟은 물마루를 진행 방향으로 기울인다 -> 앞면이 가팔라지고 말려 넘어가기 직전 모양이 된다
// Bound displacement near the lip. The source height itself is unchanged.
float OdLean(float h){
 float a=max(0.,h/(_OdSpace.x*_OdSpace.w));
 return min(_OdDyn.x,.10)*_OdSpace.x*a*smoothstep(.20,1.30,a)/(1+.39*a*a);
}
// Let the source footprint move with the incoming water. 9 rows/120 s,
// 90 s of FLIP playback plus 30 s of forward transport per cycle.
static const float Span=12.25;
static const float Tail=8.82;
static const float CenterBias=1.23;
static const float BlendHalf=1.45;
static const float2 SeaUnits=float2(1.38,1.56);
float transport(){return (_OdLoop>119.)?(_OdTime*(9./120.)*Span):0.;}
float driftAngle(){return _OdTime*.05235987756;}
float along(float z){return .085*z+.76*sin(.147*z+driftAngle())+.32*sin(.278*z-.62);}
float curve(float x){return .55*(1.72*sin(.089*x+driftAngle())+.83*sin(.176*x-.6)+.25*sin(.34*x-driftAngle()*2));}
float shear(float z){return .072*z+.47*sin(.233*z-.4);}
float vary(float2 p){return .36*(1.60*sin(.131*p.x+.091*p.y+.35-driftAngle())+.61*sin(.246*p.x-.137*p.y+driftAngle())+.28*sin(.35*p.x+.064*p.y-2.*driftAngle()));}
float2 seaUV(float2 P) {
 float2 p=(P+float2(0,3.6))/SeaUnits;
 p.x+=along(p.y);p.y-=curve(p.x);p.x-=shear(p.y);p.y+=vary(p);
 return p;
}
float2 seaWorld(float2 uv) {
 float2 p=uv;
 [unroll]for(int n=0;n<5;n++)p.y=uv.y-vary(p);
 p.x+=shear(p.y);p.y+=curve(p.x);p.x-=along(p.y);
 return p*SeaUnits-float2(0,3.6);
}
float laneZ(int row){return Span*row+transport();}
int laneAt(float z){return int(floor((z-transport()+CenterBias)/Span+.5));}
struct PatchData {float2 uv;float3 fr;float lv;float cover;float strength;float foamWeight; float burst; float hit; float snap;};
float rowMix(float v){return 1-smoothstep(Span*.5-BlendHalf,Span*.5+BlendHalf,abs(v+CenterBias));}
PatchData segmentAt(float2 P,float2 p,int row) {
 PatchData b=(PatchData)0;
 int j=(int)OdWrap(float(row+4),9.);
 float4 clock=LaneClock[j*5+2],shape=LaneShape[j*5+2];
 float v=p.y-laneZ(row);
 float x=(p.x-shape.x)/32+.5;
 b.uv=clamp(float2(1-abs(frac(.5*x)*2-1),v/18+.5),float2(.0016,.0056),float2(.9984,.9944));
 b.fr=clock.xyz;
 b.cover=rowMix(v);
 float q=driftAngle()-p.y*.0144;
 // Smooth long runs with isolated breaks. The gate rides forward, never against the flow.
 float ribbon=(p.y-transport())*(6.283185307/(9.*Span));
 float bend=.49+.28*sin(.119*p.x+3.*ribbon+q*2)+.17*sin(.213*p.x+2.*ribbon-q*3)+.14*sin(.064*p.x+6.*ribbon+.6);
 float area=smoothstep(.06,.90,bend);
 float t=clock.w;
 if(_OdWaves[0].w>.5) t=lerp(t,OdLocalLevel(p.y),.51*(1-smoothstep(3.,9.,abs(p.y))));
 if(_OdWaves[0].z<.5)t*=1-smoothstep(4.,10.,abs(p.y));
 b.lv=clamp(t*micAt(P)*(.85+.18*area),0,2);
 float push=1.0+OdAccent(p)*(1-smoothstep(5.,11.,abs(p.y)));
 b.strength=(.80+.29*area)*shape.y*push;
 // Keep the breaking face. Fade old froth as it lingers behind the front.
 float tail=1-(.47-.21*area)*smoothstep(1.6,5.5,v);
 b.foamWeight=(.365+.71*area)*shape.z*tail*smoothstep(-6.5,-1.8,v);
 // The strong FLIP run has eight incoming crests per 720 frames.
 // Follow its existing frame pair. This gate adds no periodic displacement.
 // Entire output belongs to one wall. No screen-space side mask.
 float toward=smoothstep(.045,.70,_OdMotion.x);
 float away=max(smoothstep(.045,.70,-_OdMotion.x),_OdMotion.w);
 float phase=OdWrap(clock.x+clock.z-74.+45.,90.)-45.;
 float focus=lerp(smoothstep(.23,.63,bend),.92+.08*area,toward);
 float age=phase-6.*(bend-.48)+3.*toward;
 // Lateral timing follows each transported strip. Small gaps open first,
 // then adjacent teeth fall at different times within the same FLIP front.
 float side=p.x-shape.x;
 float notch=sin(side*1.16+.47*v+2.*ribbon)+.58*sin(2.83*side-.64*v+shape.x);
 float localAge=age+3.1*notch;
 float pulse=smoothstep(-20.,-7.,localAge)*(1.-smoothstep(6.,21.,localAge));
 float strong=smoothstep(1.13,1.78,b.lv);
 float face=smoothstep(-6.2,-3.8,v)*(1.-smoothstep(2.75,5.,v));
 b.hit=(j==(int)_OdMotion.z)?_OdMotion.y*face*smoothstep(.67,1.48,b.lv):0.;
 float torn=smoothstep(-1.45,.0,notch);
 float gate=strong*face*pulse*focus*(1.-.97*away);
 // Extend the chosen crest across the wall without flattening its gaps.
 b.hit=saturate(b.hit*(1.+.14*toward));

 b.burst=max(gate,b.hit*(.91+.09*focus))*(.52+.48*torn);
 // Compress the highest part, then let its front collapse before spray decays.
 float fall=smoothstep(-3.,5.,localAge);
 b.snap=gate*lerp(.22+.38*torn,-.17+.20*torn,fall)+.16*b.hit*torn+.14*toward*gate*torn;
 b.foamWeight*=1.-.34*strong*smoothstep(1.15,4.5,v)*(1.-b.burst);
 return b;
}
float segHeight(PatchData b){
 float h=OdLevH(b.uv,b.fr,b.lv);
 // Remove only the mean water-level offset of the exported strong flow toward shore.
 float bias=.19+.165*smoothstep(.42,.86,b.uv.y)*saturate(b.lv-1);
 float lip=smoothstep(.32,.82,h);
 return (h-bias)*(1.+lip*clamp(.045*b.burst+.065*b.hit+.10*b.snap,-.02,.12))*b.strength*_HeightScale*_OdSpace.x*_OdSpace.w;
}
float sampleTrain(float2 P,float2 p){
 int row=laneAt(p.y);
 PatchData b=segmentAt(P,p,row);
 float h=segHeight(b);
 [branch] if(b.cover<.99999){
   int nearRow=row+(p.y>=laneZ(row)?1:-1);
   PatchData n=segmentAt(P,p,nearRow);
   h=lerp(segHeight(n),h,b.cover);
 }
 return .32+h*(1-smoothstep(91,187,length(P)));
}
float OdHeight(float2 P){return sampleTrain(P,seaUV(P));}
float2 segFoam(PatchData b){return OdLevF(b.uv,b.fr,b.lv)*b.foamWeight;}
float2 OdFoam(float2 P, out float burst){
 float2 p=seaUV(P);int row=laneAt(p.y);
 PatchData b=segmentAt(P,p,row);float2 f=segFoam(b);burst=b.burst;
 [branch]if(b.cover<.99999){
   PatchData n=segmentAt(P,p,row+(p.y>=laneZ(row)?1:-1));
   f=lerp(segFoam(n),f,b.cover);burst=lerp(n.burst,burst,b.cover);
 }
 return f*_FoamGain*(1-smoothstep(83,151,length(P)));
}

// ---- 잔물결·포말 결: 10 cm 데이터에 없는 작은 무늬를 식으로 더한다 ----
float OdHash(float2 p) { float3 q = frac(float3(p.x, p.y, p.x) * 0.1031); q += dot(q, float3(q.y, q.z, q.x) + 33.33); return frac((q.x + q.y) * q.z); }
float OdNoise(float2 p)
{
    float2 i = floor(p), f = p - i; f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(OdHash(i), OdHash(i + float2(1, 0)), f.x), lerp(OdHash(i + float2(0, 1)), OdHash(i + float2(1, 1)), f.x), f.y);
}
float OdRippleH(float2 P, float t)
{
    float2 q = P + 0.35 * float2(OdNoise(P * 0.7 + 3.1), OdNoise(P * 0.7 + 9.7));
    return 0.50 * OdNoise(float2(q.x * 1.3, q.y * 2.6 - t * 1.7)) + 0.30 * OdNoise(float2(q.x * 2.9 + q.y * 1.1 + 7.0, q.y * 4.7 - t * 2.3))
         + 0.20 * OdNoise(float2(q.x * 6.1 - q.y * 2.0, q.y * 8.3 - t * 3.1 + 4.0));
}

float2 OdRippleG(float2 P, float t)
{
    float r0 = OdRippleH(P, t), e = 0.05; return float2(OdRippleH(P + float2(e, 0), t) - r0, OdRippleH(P + float2(0, e), t) - r0) / e;
}

// 물 색 (감마 적용 전, linear). P = 바다 위 위치, h = 높이, V = 카메라 쪽 방향, dist = 카메라까지 거리
struct OdLook { float sky, skyPow, skyBack, crest, expo, fresnel, trans, viewDep, foamMap, ripple, fog; float3 horizon, tint, foamLo, foamHi; };
// Shading only. Inputs are displaced FLIP height, finite differences and the original two-channel foam.
// Strand contrast decays at the projected texel size. No added geometry.
// No contour masks. Advect a soft fibre field along +Z and lose detail with distance.
float3 OdFilmDetail(float2 P,float h,float tm,float px)
{
    float2 p=float2(P.x+.065*P.y,P.y-.48*h)-float2(.16,3.35)*tm;
    float sway=OdNoise(p*float2(.76,.72)+4.3)-.5;
    float dx=OdNoise(p*float2(1.9,1.28))-.5;
    float2 q=p+float2(.21*sway+.097*dx,.15*dx);
    float broad=OdNoise(q*float2(3.4,1.9)+.46*dx)-.5;
    float strand=OdNoise(q*float2(14.,6.7)+.92*broad)-.5;
    float hair=OdNoise(q*float2(32.,17.5)+1.15*strand)-.5;
    float salt=OdNoise(q*float2(52.,38.)+1.36*hair)-.5;
    float fine=1.-smoothstep(.017,.087,px);
    float med=1.-smoothstep(.030,.162,px);
    return float3(broad*(1.-smoothstep(.08,.32,px)),strand*med+.58*hair*fine,salt*fine);
}
// Wind ripples alter reflected light only. Travel is in integer noise tiles over the loop.
float2 OdWindSlope(float2 x,float speed,float tm){
    float2 b,u;
    float cycle=tm*(1./120.);
    float2 d=float2(0,speed);
    // Blend two moving fields at the loop seam. Displacement in world space stays untouched.
    float2 m=x-cycle*d;
    b=floor(m);u=frac(m);
    float4 p=float4(OdHash(b),OdHash(b+float2(1,0)),OdHash(b+float2(0,1)),OdHash(b+1));
    [branch] if(tm>114.){
        b+=d;
        float4 p1=float4(OdHash(b),OdHash(b+float2(1,0)),OdHash(b+float2(0,1)),OdHash(b+1));
        p=lerp(p,p1,smoothstep(114.,120.,tm));
    }
    float2 f=u*u*(3.-2.*u);
    return 6.*u*(1.-u)*float2(lerp(p.y-p.x,p.w-p.z,f.y),lerp(p.z-p.x,p.w-p.y,f.x));
}
float3 OdSurfaceLight(float2 P, float h, float3 V, float dist, float2 g, float4 heights, float stepH, float2 foam, float burst, float tm)
{
    float footprint=max(length(ddx(P)),length(ddy(P)));
    float fine=1.-smoothstep(.018,.095,footprint);
    float mid=1.-smoothstep(.08,.36,footprint);
    float angle=tm*.05235987756;
    float2 orbit=float2(cos(angle*5.),sin(angle*5.));
    float2 q=P+float2(.055*orbit.x,.1*orbit.y)-float2(0,.24*h);
    float2 warp=float2(OdNoise(q*.61),OdNoise(q*.72+5.21))-.5;
    q+=.59*warp;
    float2 w1=OdWindSlope(float2(.83*q.x+.43*q.y,1.72*q.y-.55*q.x),212.,tm);
    float2 w2=OdWindSlope(float2(1.92*q.x-.83*q.y,3.72*q.y+1.34*q.x),347.,tm);
    float2 w3=OdWindSlope(float2(5.8*q.x+2.1*q.y,9.3*q.y-3.1*q.x),582.,tm);
    float2 chop=(float2(.81*w1.x-.52*w1.y,.38*w1.x+1.35*w1.y)*.083*(1.-smoothstep(.15,.62,footprint))
              +float2(.77*w2.x+.55*w2.y,-.38*w2.x+1.28*w2.y)*.078*mid+.096*w3*(.23*mid+.77*fine));
    float dense=saturate(foam.x), air=saturate(foam.y);
    float energy=saturate(burst);
    float raised=smoothstep(.25,1.32,h);
    float edge=saturate((4*h-dot(heights,float4(1,1,1,1)))/(stepH*1.75)+.48);
    float fold=smoothstep(.13,.77,length(g));
    float wind=saturate(.46+.34*raised+.38*fold+.26*air+.50*warp.x);
    float3 N=normalize(float3(-g.x,1.,-g.y)+float3(chop.x,0,chop.y)*(.68+.70*wind));
    float nv=saturate(dot(N,V));
    float3 refl=reflect(-V,N);
    float3 key=float3(-.431,.675,-.598);
    float lit=saturate(dot(N,key)*.77+.21);
    float face=smoothstep(-.22,.49,N.z);
    float top=saturate(.61*edge+.39*lit);
    // Keep body transmission near aerated ridges, avoid a glowing solid blue flank.
    float3 water=lerp(float3(.0038,.015,.050),float3(.006,.066,.159),(.18+.82*lit)*(.58+.42*edge));
    float backlight=saturate(.24+.62*face+.19*edge+.12*chop.y);
    float through=raised*(.22+.78*fold)*(.25+.75*top)*backlight;
    water+=float3(.004,.137,.188)*(through+.27*air);
    water*=.86+.14*lit+.09*chop.y;
    float sky=smoothstep(-.18,.12,refl.y);
    float3 env=lerp(float3(.215,.373,.54),float3(.028,.066,.171),smoothstep(.02,.64,refl.y));
    float fres=.03+.85*pow(1.-nv,4.6);
    water=lerp(water,env,fres*(.09+.91*sky)*(.95-.66*dense));
    // Narrow silver-blue reflections on steep, wind-ruffled faces.
    float fleck=smoothstep(.055,.28,chop.y-.54*chop.x);
    water+=float3(.021,.092,.122)*fold*fleck*(.12+.88*raised)*(.92-.76*dense);
    // Keep small flashes where the wind catches light; break the long specular path.
    float r=saturate(dot(refl,key));
    float flash=pow(r,388.)*.45+pow(r,37.)*.026;
    water+=float3(.77,.91,1.)*flash*(.27+.73*mid)*(1.-.78*dense)*(.76+.21*w2.x);
    water+=float3(.016,.042,.057)*saturate(.36+.64*lit+.22*w1.y)*(.38+.62*wind);
    float px=max(footprint,.65*max(abs(ddx(h)),abs(ddy(h))));
    float source=saturate(dense+.18*air);
    [branch] if(source>.001) {
        float3 detail=OdFilmDetail(P,h,tm,px);
        [branch] if(tm>_OdLoop-2.5)
            detail=lerp(detail,OdFilmDetail(P,h,tm-_OdLoop,px),smoothstep(_OdLoop-2.5,_OdLoop,tm));
        float threads=detail.x*.16+detail.y*.47+detail.z*.26;
        float grit=OdNoise(q*54.+w3*.32)-.5;
        float foamSheet=smoothstep(.028,.69,dense);
        float ridge=raised*saturate(.17+.45*fold+.41*edge+.22*face);
        float cap=smoothstep(.31,.92,dense+.08*air)*ridge;
        float breaker=foamSheet*(.34+.66*raised)*(.4+.6*top)*energy;
        // The exported foam remains visible before and after the short spray impulse.
        float lace=source*(.043+.069*fold+.083*raised);
        float fringe=saturate(.42+.36*edge+.29*lit+.45*detail.x+.17*w1.x);
        float filaments=saturate(.50+detail.y*.77+detail.z*.33+.24*w2.y);
        float white=lace+.41*cap*fringe+.48*breaker+.075*source*filaments*fold;
        float textureScale=saturate(.85*foamSheet+.49*source);
        float open=saturate(white+textureScale*(.18+.35*raised+.28*energy)*(threads+.23*grit*fine));
        float cover=saturate(open*(.64+.36*top));
        float3 tint=lerp(float3(.095,.308,.493),float3(.84,.95,1.),saturate(.10+.63*cover+.20*top+.13*energy+.08*threads));
        water=lerp(water,tint,cover);
    }
    float3 farSea=float3(.013,.043,.112);
    return lerp(water,farSea,1-exp(-pow(max(.0,dist*.00545),1.64)));
}


// WaveMotion 1217. Source L3, 8 tracked fronts x 320 samples.
// RGBA is peak height, z offset, slope and frame offset (linear, clamp).
Texture2D<float4> _OD32CrestProfiles;
float _OD32ProfilesReady;
struct OdCrestFront {float z,age,power,amp,phase;};
OdCrestFront OdIncomingFront(PatchData b, float x,int row){
 OdCrestFront a;
 float fr=b.fr.x+b.fr.z;
 float t=OdWrap(fr-26.,90.)-45.;
 float cycle=OdWrap(floor((fr-26.)/90.),8.);
 float4 info=_OD32CrestProfiles.SampleLevel(s_linear_clamp_sampler,float2(b.uv.x,(cycle+.5)/8.),0);
 float s=x+37.3*cycle;
 float lateral=sin(.41*s+row)+.48*sin(.97*s-row)+.19*sin(2.45*s);
 a.phase=t;
 float peel=sin(.26*s+.88*row+.7);
 a.age=(t-3.0-.86*info.w+2.64*lateral+5.4*peel+.55*sin(s*3.87))/18.;
 a.z=-1.8+.153*t-.00125*t*t+.00082*max(0.,t-6.)*max(0.,t-6.)+clamp(info.y*.72,-.77,1.05)+.105*lateral;
 a.power=smoothstep(1.03,1.80,b.lv)*(.48+.52*smoothstep(.18,.74,info.z))*(.948+.052*sin(s*.81))*(1.-.34*smoothstep(7.,32.,abs(laneZ(row))));
 a.amp=clamp((.68+1.78*info.x)*(.67+.33*b.strength),1.25,2.85);
 return a;
}
struct OdRoll{float h,d,white,hit,weight,froth;};
OdRoll OdRollAt(float2 P){
 float2 p=seaUV(P);
 int row=laneAt(p.y);
 float v=p.y-laneZ(row);
 PatchData b=segmentAt(P,p,row);
 // Keep the original surface outside the strong band or without a profile.
 float base=sampleTrain(P,p);
 OdRoll r=(OdRoll)0;r.h=base;r.d=OdLean(base);
 [branch] if (_OD32ProfilesReady>.5 && b.lv>1.03 && dot(P,P)<8464.) {
 OdCrestFront a=OdIncomingFront(b,p.x,row);
 float u=v-a.z;
 float w=a.power*smoothstep(.49,.99,b.cover)*smoothstep(-34.,-14.,a.phase)*(1.-smoothstep(25.,41.,a.phase))*(1.-smoothstep(3.2,5.,abs(u)))*(1.-smoothstep(54.,92.,length(P)));
 r.weight=w;
 [branch] if(w>.0001){
  float age=a.age;
  float climb=smoothstep(-1.26,-.47,age);
  float falltime=sqrt(2.*a.amp/9.81);
  float flying=saturate(1.+(age+.33*min(u,0.))/falltime);
  float launch=smoothstep(-falltime-.34,.05,age);
  float tail=1.-smoothstep(-.02,.57,age);
  float u2=u*u;
  float rib=exp(-u2/(u>0?.107:.61));
  float slope=exp(-u2/(u>0?lerp(1.5,.86,climb):6.1));
  float toe=exp(-1.2*(u-1.66)*(u-1.66));
  float swell=a.amp*slope-.38*climb*toe;
  float water=.30+swell-a.amp*flying*flying*exp(-u2/(u>0?.123:.93));
  float d=.88*climb*exp(-u2/.65)+1.87*launch*rib-.17*toe;
  float torn=(OdNoise(float2(p.x*4.4,.13*row-1.4*age))-.5)+.52*(OdNoise(float2(p.x*10.2,.22*row-2.5*age))-.5);
  water+=launch*.31*rib*torn;
  d+=.43*launch*torn*rib;
  float foamTime=max(0.,age);
  float run=u-1.38+.28*foamTime;
  float wake=(.83-.25*saturate(foamTime))*exp(-run*run/(run<0.?1.86:.33))+.24*exp(-u2/4.);
  water=lerp(.18+wake,water,tail);
  d=lerp(.6*exp(-run*run/2.9),d,tail);
  float2 lpos=float2(1.21*p.x,u*2.14+age*.24);
  float odNoiseSample=OdNoise(lpos);
  float serration=odNoiseSample*.52+.32*OdNoise(2.26*lpos+odNoiseSample)+.16*OdNoise(4.98*lpos+13.)-.5;
  float boil=smoothstep(-.20,.17,age)*(1.-smoothstep(.46,1.90,age));
  float lip=smoothstep(-.84,-.18,age)*(1.-smoothstep(.06,.52,age))*exp(-u2/.095);
  float foamFront=run+.93*serration;
  float white=exp(-foamFront*foamFront/(foamFront<0.?1.24+2.24*foamTime:.22))*boil;
  r.h=lerp(base,water,.81*w)+w*(.44*lip+.73*white)*serration;
  r.d+=w*(d+.25*serration*(lip+white));
  r.white=w*saturate((lip+white)*(.95+1.09*serration));
  r.hit=w*saturate(lip+white*1.38);
  r.froth=w*saturate(.54*lip+1.02*white)*(.87+.65*serration);
 }
 }
 return r;
}

float3 OdShade(float2 P, float h, float3 V, float dist, OdLook L)
{
    float e=clamp(dist*.006,.1,1.2);
    OdRoll a1=OdRollAt(P+float2(e,0)),a2=OdRollAt(P-float2(e,0)),a3=OdRollAt(P+float2(0,e)),a4=OdRollAt(P-float2(0,e));
    float4 hh=float4(a1.h,a2.h,a3.h,a4.h);
    float2 g=float2(hh.x-hh.y,hh.z-hh.w)/(2.*e);
    float sz=1.+(a3.d-a4.d)/(2.*e);
    float sx=(a1.d-a2.d)/(2.*e);
    g.y*=sz/max(.03,sz*sz);
    g.x-=sx*g.y;
    float rf = .057*exp(-dist*.022);
    if (rf > 0.002)
    {
        float2 rg = OdRippleG(P, _OdTime); float back = smoothstep(_OdLoop - 4.0, _OdLoop, _OdTime);
        if (back > 0.0) rg = lerp(rg, OdRippleG(P, _OdTime - _OdLoop), back);                // 루프 끝 4초 동안 첫 순간의 잔물결로 넘어감 -> 끝과 처음이 같음
        g += rf * rg;
    }
    float3 n = normalize(float3(-g.x, 1.0, -g.y));
    float burst; float2 f = OdFoam(P,burst); OdRoll impact=OdRollAt(P);
    float2 sourceFoam=saturate(f*(1.-.38*impact.weight)+float2(1.03,.60)*impact.white);
    burst=max(burst*(1.-.73*impact.weight),impact.hit);
    float3 shaded=OdSurfaceLight(P,h,V,dist,g,hh,e,sourceFoam,burst,_OdTime);
    if(impact.froth>.003){
        float2 q=(P+float2(0,impact.d+.43*h))*float2(1.,1.14)-float2(.19,4.56)*_OdTime;
        float m=OdNoise(q*2.11);
        float q1=OdNoise(q*5.+m*2.3);
        float q2=OdNoise(q*13.+1.63*q1);
        float q3=OdNoise(q*39.+3.68*q2);
        float tex=m*.26+q1*.29+q2*.29+q3*.16;
        float skin=saturate(1.33*impact.froth-.17+.73*(tex-.5));
        float light=.27+.32*saturate(.8*n.y-.6*n.x+.4*n.z)+.27*tex;
        float3 white=lerp(float3(.048,.208,.326),float3(.81,.92,.98),saturate(1.14*skin+.65*(tex-.46)));
        shaded=lerp(shaded,white*light,skin*.92*exp(-dist*.008));
    }
    return shaded; // 하늘 시각이 바뀌어도 먼 바다의 남색을 유지
}

// ---- 입자 ----
// 데이터 속 입자 p 를 세트 k 의 바다 위치로 옮긴다. tile = 0,1,2 (가운데, 양옆 거울). 반환 w = 이 자리에서 세트 k 의 비중(0 이면 안 그림)
// ---- 하늘 ----
float OdCloud(float2 q) { q.x += 0.8 * OdNoise(q * 0.7); return 0.5 * OdNoise(q) + 0.3 * OdNoise(q * 2.3 + 4.0) + 0.2 * OdNoise(q * 5.1 + 9.0); }
float3 OdSky(float3 d, float3 hor, float3 mid, float3 top, float cloud)
{
    float e = max(d.y, 0.0), a = exp(-e * 15.0), b = exp(-e * 4.5);
    float3 c = lerp(lerp(top, mid, b), hor, a);
    if (cloud > 0.0)                                                                          // 수평으로 길게 깔린 옅은 구름
    {
        float az = atan2(d.x, d.z), n = OdCloud(float2(az * 5.0, e * 46.0)), back = smoothstep(2.5, 3.14159, az);
        if (back > 0.0) n = lerp(n, OdCloud(float2((az - 6.28319) * 5.0, e * 46.0)), back);      // 뒤쪽에서 구름이 끊기지 않게 이어 붙임
        float m = smoothstep(0.48, 0.80, n) * smoothstep(0.008, 0.05, e) * cloud; c = lerp(c, lerp(hor * 1.15, mid, saturate(e * 5.0)) + 0.02, m);
    }
    return c;
}
#endif

