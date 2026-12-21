// OceanDrum - 포말·거품·물보라 입자 (120초 루프 · 넓은 바다 버전). 클래스 이름과 인스펙터 칸은 예전과 같다.
// 바뀐 점: 앞뒤 두 프레임을 겹쳐 그려서 초당 24번 뚝뚝 바뀌던 것을 없앰, 파도 세트를 따라 위치를 옮김, 파일을 풀지 않고 그대로 올려 GPU 메모리 절반.
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace ResonanceHorizon
{


public class OceanDrumWhitewater : MonoBehaviour
{
    public OceanDrumHeightmapWave wave;
    public Material material;                          // 셰이더 OceanDrum/Whitewater 로 만든 Material 에셋
    public Camera[] cameras;                           // 비워 두면 Camera.main
    public string dataFolder = "OceanDrumLoop30";
    public string[] levelNames = { "", "L2", "L3" };
    [Range(0f, 3f)] public float opacity = 1f;
    public bool smoothFrames = true;                   // 화면이 무거우면 끈다 (입자 그리는 양 절반)
    public bool sideCopies = true;                     // 화면이 무거우면 끈다 (32 m 바깥 양옆 입자)

    class Level { public ComputeBuffer buf; public int[] start, nf, nb, n; public int frames; public float comp = 1f; }
    [System.Serializable] class WwMeta { public float density_comp; }
    readonly Level[] levels = new Level[3];
    public Material skyMaterial; // 선택. Custom Pass에서 물보다 뒤에 그린다.
    MaterialPropertyBlock mpb;

    void Start()
    {
        mpb = new MaterialPropertyBlock();
        for (int i = 0; i < levelNames.Length && i < 3; i++) if (!string.IsNullOrEmpty(levelNames[i])) levels[i] = Load(levelNames[i]);
    }

    Level Load(string name)
    {
        string dir = Path.Combine(Application.streamingAssetsPath, dataFolder), pc = Path.Combine(dir, name + "_ww_counts.bytes"), pp = Path.Combine(dir, name + "_ww_f16.bytes");
        if (!File.Exists(pc) || !File.Exists(pp)) { Debug.LogWarning("OceanDrumWhitewater: 데이터 없음 " + name); return null; }
        var cnt = File.ReadAllBytes(pc); int frames = cnt.Length / 12, total = 0;
        if (cnt.Length != 720 * 12) { Debug.LogError("OceanDrum: 입자 720프레임 필요 " + pc); return null; }
        var L = new Level { frames = frames, start = new int[frames], nf = new int[frames], nb = new int[frames], n = new int[frames] };
        for (int f = 0; f < frames; f++)
        {
            L.start[f] = total; L.nf[f] = System.BitConverter.ToInt32(cnt, f * 12); L.nb[f] = System.BitConverter.ToInt32(cnt, f * 12 + 4);
            L.n[f] = L.nf[f] + L.nb[f] + System.BitConverter.ToInt32(cnt, f * 12 + 8); total += L.n[f];
        }
        // 각 입자는 half 3개. Raw 버퍼의 stride에 맞춰 uint 단위로 나눠 전송한다.
        long bytes = new FileInfo(pp).Length;
        if (bytes != 6L * total || total < 0) { Debug.LogError("OceanDrum: 입자 개수 불일치 " + pp); return null; }
        using (var stream = File.OpenRead(pp))
        {
            var chunk = new byte[1024 * 1024]; var words = new uint[chunk.Length / 4];
            L.buf = new ComputeBuffer((int)((bytes + 3) / 4) + 2, 4, ComputeBufferType.Raw);
            int dst = 0;
            try
            {
                while (stream.Position < bytes)
                {
                    int take = (int)System.Math.Min(chunk.Length, bytes - stream.Position);
                    for (int j = 0; j < take;)
                    {
                        int got = stream.Read(chunk, j, take - j);
                        if (got == 0) throw new EndOfStreamException(pp);
                        j += got;
                    }
                    System.Buffer.BlockCopy(chunk, 0, words, 0, take);
                    int count = (take + 3) / 4; L.buf.SetData(words, 0, dst, count); dst += count;
                }
            }
            catch { L.buf.Release(); throw; }
        }
        string pm = Path.Combine(dir, name + "_ww_meta.json");
        if (File.Exists(pm)) { var m = JsonUtility.FromJson<WwMeta>(File.ReadAllText(pm)); if (m.density_comp > 0f) L.comp = m.density_comp; }
        return L;
    }

    static float LevelWeight(int i, float level)
    {
        if (i == 1) return level <= 1f ? level : Mathf.Max(0f, 2f - level);
        if (i == 2) return Mathf.Clamp01(level - 1f);
        return Mathf.Clamp01(1f - level);
    }
    static float Tau(float z) { float s = Mathf.Clamp(z + 9f, 0f, 18f); return Mathf.Min(z + 9f, 0f) / 4.6f + 0.22f * s + 0.002f * s * s + Mathf.Max(z - 9f, 0f) * 0.3f; }   // OceanDrumSea.cginc 의 OdTau 와 같은 식

    // 기존 OceanDrumWhitewaterPass.Execute가 이 함수를 호출한다. ctx.cmd를 Clear하지 않는다.
    public void DrawCamera(CommandBuffer cb, Camera cam)
    {
        if (!isActiveAndEnabled || !cam || !wave || !wave.isActiveAndEnabled || mpb == null || wave.Frames != 720) return;
        if (cameras != null && cameras.Length > 0)
        {
            if (System.Array.IndexOf(cameras, cam) < 0) return;
        }
        else if (cam != Camera.main) return;
        if (wave.nightSky && skyMaterial)
            cb.DrawProcedural(Matrix4x4.identity, skyMaterial, 0, MeshTopology.Triangles, 3, 1);
        if (!material || opacity <= 0f) return;
        // WaveMotion. Reuse the camera filter, transforms and gain of this render pass.
        // Never issue per-tile or per-baked-frame duplicates of the impact.
        int breakerPass = material.FindPass("OdBreakImpact");
        if (breakerPass >= 0 && Od32CrestProfiles.Ready)
        {
            for (int j = 0; j < 9; ++j)
            {
                Vector4 clock = wave.GetPatch(j * 5 + 2);
                float z = wave.GetPose(j * 5 + 2).w;
                float phase = Mathf.Repeat(clock.x + clock.z - 26f, 90f) - 45f;
                if (Mathf.Abs(z) > 38f || phase < -9f || phase > 36f) continue;
                float outside = wave.UsePatches && wave.extraSpray ? wave.extraSprayOpacity : 0f;
                float gain = opacity * Mathf.SmoothStep(1f, outside, Mathf.InverseLerp(3f, 11f, Mathf.Abs(z)));
                if (gain <= 0f) continue;
                mpb.Clear();
                mpb.SetInteger("_Set", j);
                mpb.SetFloat("_Weight", gain);
                mpb.SetFloat("_Level", wave.level);
                mpb.SetFloat("_HeightScale", wave.CurrentHeightScale);
                mpb.SetFloat("_FoamGain", 1f);
                for (int h = 0; h < 3; h++) mpb.SetTexture(HName[h], wave.HeightOf(h));
                mpb.SetMatrix("_SeaToWorld", wave.transform.localToWorldMatrix);
                cb.DrawProcedural(Matrix4x4.identity, material, breakerPass, MeshTopology.Triangles, 73728 * 6, 1, mpb);
            }
        }
        if(material.passCount>0)
        {
            for(int j=0;j<=8;j++){
                float edge = Mathf.InverseLerp(3f,11f,Mathf.Abs(wave.GetPose(j*5+2).w));
                float outside = wave.UsePatches && wave.extraSpray ? wave.extraSprayOpacity : 0f;
                float visibility = Mathf.SmoothStep(1f,outside,edge);
                if(visibility <= 0f)continue;
                for(int tile=-2;tile<=2;tile++){
                    if(!sideCopies && tile!=0)continue;
                    int idx=j*5+tile+2;
                    Vector4 c=wave.GetPatch(idx), pos=wave.GetPose(idx);
                    Vector3 world=wave.transform.TransformPoint(new Vector3((pos.x+tile*32f)*1.38f,0,pos.w*1.56f-3.6f));
                    if((world-cam.transform.position).sqrMagnitude>138*138)continue;
                    for(int i=1;i<=2;i++){
                        var L=levels[i];if(L==null||c.w<.01f||(i==2&&c.w<=.8849f))continue;
                        for(int r=0;r<(smoothFrames?2:1);r++){
                            int f=(int)(r==0?c.x:c.y);
                            float w=(smoothFrames?(r==0?1-c.z:c.z):1f)*opacity*visibility;
                            int count=L.n[f]-L.nf[f]-L.nb[f];
                            if(count<=0||w<.0001f)continue;
                            mpb.Clear();
                            mpb.SetBuffer("_PosRaw",L.buf);
                            mpb.SetInteger("_Base",L.start[f]+L.nf[f]+L.nb[f]);
                            mpb.SetInteger("_Set",j);
                            mpb.SetInteger("_Tile",tile);
                            mpb.SetFloat("_Weight",w);
                            mpb.SetFloat("_OdParticleLevel",i);
                            mpb.SetFloat("_SpraySourceFrame",f);
                            mpb.SetFloat("_Level",wave.level);
                            mpb.SetFloat("_HeightScale",wave.CurrentHeightScale);
                            mpb.SetFloat("_FoamGain",1f);
                            for(int h=0;h<3;h++)mpb.SetTexture(HName[h],wave.HeightOf(h));
                            mpb.SetMatrix("_SeaToWorld",wave.transform.localToWorldMatrix);
                            cb.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,count*6,1,mpb);
                        }
                    }
                }
            }
        }


    }
    static readonly string[] HName = { "_HeightL0", "_HeightL1", "_HeightL2" };

    void OnDestroy()
    {
        foreach (var L in levels) if (L != null && L.buf != null) L.buf.Release();
    }
}

// Built-in profile for the 720-frame L3 export. This is a 40 KiB lookup table,
// not a second animation or a microphone source. No Resources or .meta setup.
// The table is shared by the water and spray of both cameras, even with the
// particle component disabled. Recreate after a standalone player restart.
internal static class Od32CrestProfiles
{
    static Texture2D table;
    internal static bool Ready => table != null;
    const string TextureKey = "_OD32CrestProfiles";
    const string ReadyKey = "_OD32ProfilesReady";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Load()
    {
        Application.quitting -= Release;
        Release();
        if (!SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat))
        {
            Debug.LogWarning("[WaveMotion] Missing RGBAFloat support. Keeping the original wave motion.");
            return;
        }
        byte[] pixels = System.Convert.FromBase64String(Profiles);
        var t = new Texture2D(320, 8, TextureFormat.RGBAFloat, false, true);
        t.name = "OceanDrum L3 crest profiles";
        t.hideFlags = HideFlags.HideAndDontSave;
        t.wrapMode = TextureWrapMode.Clamp;
        t.filterMode = FilterMode.Bilinear;
        t.LoadRawTextureData(pixels);
        t.Apply(false, true);
        table = t;
        Shader.SetGlobalTexture(TextureKey, table);
        Shader.SetGlobalFloat(ReadyKey, 1f);
        Application.quitting += Release;
    }

    static void Release()
    {
        Shader.SetGlobalFloat(ReadyKey, 0f);
        if (table != null)
        {
            Shader.SetGlobalTexture(TextureKey, (Texture)null);
            Object.Destroy(table);
            table = null;
        }
    }

    // Little-endian RGBA float32. SHA256: 721c46e77b578b2eceba3a5d665df1df2ed310b0fae0bdef76be8cfba2f4c7f6
    const string Profiles = @"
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
ojVsP61YsMChZIQ/rmbqvjH5ZT+hR7XACfuDPxG/6L6sAmA/0MO5wK+ogz+PGue+IWJaPxnJvcCPb4M/dnrlvi0nVT+8U8HAYFGDP4Pg474eYFA/
a2DEwIxPgz/TTuK+4hlMP3/sxsAza4M/7MfgvsNfSD/d9cjAIaWDP7ZO377fO0U/F3vKwMD9gz955t2+h7ZCP1l7y8AMdYQ/1JLcvoLWQD9X9svA
owqFP7pX275UoT8/Y+zLwMu9hT9fOdq+5ho/P1ley8BvjYY/JjzZvpVFPz+VTcrAFXiHP5Zk2L7+IUA/A7zIwPt7iD9Zt9e+DK9BP/qrxsAfl4k/
MDnXvuzqQz9uIMTAR8eKP8Hu1r6e0kY/7xzBwAUKjD+B3Na+q2FKP6KlvcDYXI0/ogbXvsiRTj8jv7nAP72OP/pw176wW1M/im61wLUokD/sHti+
SLdYP1q5sMC3nJE/XRPZvjubXj+cpavA3haTP7NQ2r6z/WQ/xDmmwOuUlD+m2Nu+2tNrP5B8oMC6FJY/ZKzdvn4Scz8idZrAQpSXP1LM3761rXo/
2SqUwKERmT8ROOK+j0yBPzqljcAki5o/ju7kvhdkhT8i7IbALP+bPwPu574Dl4k/igeAwCpsnT/lM+u+2t6NPx7/ccC10J4/+Lzuvv40kj+ruGPA
hyugP1uF8r4Hk5Y/4ktVwGJ7oT+RiPa+cPKaPyzJRsARv6I/i8H6vupMnz8OQTjAivWjP7kq/754nKM/gMMpwMcdpT8U3wG/gNunP8tfG8D6NqY/
yDoEv9oErD9XJA3AUkCnPyGlBr+qE7A/dj7+vyo5qD+kGgm/hAO0P5274r8VIak/wJcLv4jQtz+F2ce/0fepP9cYDr9qd7s/DLCtvzG9qj9DmhC/
PvW+P3JVlL81cas/XRgTv6tHwj+Ou3e/HhSsP4OPFb/kbMU/5LdIv1qmrD8g/Be/pWPIPxjAG79xKK0/pVoav+oqyz8j3eG+GJutP5unHL/ewc0/
J7iQvjf/rT+r3x6/byjQP919CL7QVa4/pP8gv/te0j+eO9k78Z+uP3IEI780ZtQ/oCUMPrDerj8t6yS/uj7WPwKvgz47E68/IrEmv1Pp1z+cIrw+
uD6vP9FTKL8JZ9k/W1nvPjdirz/p0Cm/6rjaP9qgDj+8fq8/UCYrvxvg2z8j5yI/QpWvPy9SLL+M3dw/Dns0P7amrz/mUi2/ELLdP9BZQz/Zs68/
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
hk9SPye8s75K1mc/M1jfwCShVT9slrK+CE9yP56M2cBZ9Vg/CoSxvmvxfD87qdPAuEZcP+qEsL6u1IM/qrXNwA+QXz/imK+++jCJPzK5x8BwzGI/
q7+uvseCjj//usHAJvdlP+X4rb7yvpM/BMK7wLoLaT8gRK2+nNqYPxTVtcAzBmw/76CsvkPLnT/H+q/A2+JuP8IOrL72hqI/SzmqwJeecT/YjKu+
XASnP1uWpMCdNnQ/YBqrvjc7qz8SF5/AnKh2P4O2qr70I68/FcCZwNvyeD95YKq+WLiyP7eVlMATFHs/hheqvhP0tT+cm4/AWgt9P+Xaqb6107g/
K9WKwETYfj+8qam+6lS7P49FhsB7PYA/PIOpviF3vT9P74HABfqAP55mqb60O78/e6h7wD+igT/4Uqm+faXAPwnrc8DcNoI/Lkepvsm4wT+XqGzA
x7iCPxZCqb5ge8I/EONlwBApgz+OQqm+UPTCPwWbX8DjiIM/b0epvrErwz+e0FnAjNmDP4pPqb6hKsM/poJUwHYchD/QWam+FvvCP4GwT8AZU4Q/
XWWpvmKnwj+NWUvA7H6EP09xqb7ZOcI/s3xHwGWhhD/mfKm+g7zBP+sYRMDwu4Q/oIepvv84wT/eLEHA5M+EPzKRqb5/uMA/U7c+wG7ehD9Umam+
Q0PAPwG3PMCW6IQ/yJ+pvkvgvz+bKjvANu+EP32kqb5olb8/1xA6wPLyhD9mp6m+zWa/P2toOcAn9IQ/ZqipvvtWvz9mMDnAdX3/PvBSUT+IMlQ+
AiedQF+N/z5jQVE/CU9UPpIHnUDovP8+xwxRP1alVD5jqZxAyQUAP1u1UD+GN1U+4QycQF08AD+5O1A/sQhWPu0ym0C6gQA/o6BPP4gcVz7WHJpA
RNUAP+bkTj8/d1g+PsyYQEQ2AT91CU4/aR1aPuhCl0AJpAE/mA9NP/cTXD6ygpVA0R0CP734Sz8sYF4+v42TQNKiAj9Nxko/hAdhPqlmkUBPMgM/
0XlJP7YPZD5mEI9AqMsDPw0VSD9Wfmc+Eo6MQFJuBD/TmUY/3lhrPvniiUDMGQU/1wlFP4Okbz5nEodAuc0FP9NmQz/tZXQ+pR+EQPCJBj+nskE/
QaF5Pr4NgUBjTgc/LO8/P1Bafz5fv3tAFxsIPxIePj9hyoI+IzF1QC/wCD8WQTw/FyqGPvZ2bkD3zQk/GVo6P9DNiT7JlmdAzLQKP+NqOD/Tto0+
/5VgQAmlCz/9dDY/feaRPsJ5WUAYnww/63k0P1lelj6oRlJAdaMNP017Mj8nIJs+sQBLQIyyDj+bejA/gi2gPpGrQ0CmzA8/+3guP4qHpT7VSjxA
+fEQP4N3LD8tL6s+a+E0QLAiEj9fdyo/ECWxPiByLUCcXhM/inkoP4Bptz6C/yVAkqUUP6V+Jj+e/L0+94seQCH3FT8/hyQ/GN7EPgoaF0CcUhc/
AZQiPzINzD7Hqw9AMbcYP1SlID9aiNM+3kIIQNkjGj89ux4/8kzbPhLhAEBJlxs/ttUcP0tX4z5eEPM/BxAdP+D0Gj/Gous+7HPkP4GMHj+FGBk/
9Cn0PiLw1T8CCyA/9T8XP6nm/D50iMc/tokhP39qFT8H6QI/YkC5P8cGIz+tlxM/XXIHPy8bqz90gCQ/0sYRPxsLDD+tHJ0/CfUlPxf3Dz/OrhA/
tEiPP+NiJz8zJw4/91gVP0CjgT+HyCg/s1UMP+YEGj+LYGg/syQqP2WBCj/frR4/eudNP1p2Kz8VqQg/NE8jP1HjMz+kvCw/RcsGP2zkJz/mXBo/
/vYtP2rmBD9YaSw/8lwBPxwlLz87+QI/LtowP8rX0T7wRjA/fQIBP5QzNT/ZH6I+nVwxP50B/j59cjk/zzNnPn1mMj/A5fk+TJQ9PxaaDD4cZTM/
UK/1PsCWQT9H91E9I1k0P3Jc8T71d0U/DlcEvUtDNT8w6+w+ZzZJP0pE6L1eJDY/6VnoPgXRTD9usES+M/02P6Kn4z4IR1A/YWeJvpXONz+p094+
5pdTPyBIr74+mTg/Wt3ZPmXDVj+tC9S+3l05P3/E1D6ZyVk/hMf3vgwdOj+Wic8+napcPwxMDb9B1zo/fC3KPmBmXz9rTh6/0Iw7PzWxxD7T/GE/
CvUuv+o9PD8oFr8+/G1kP7JNP7+o6jw/Vl65PvS5Zj8wbU+/ApM9Px2Msz744Gg/BGlfv802Pj8Zoq0+VONqP35bb7/Q1T4/CKOnPjjBbD8rX3+/
wW8/P9yRoT7Qem4/f8mHv0QEQD+0cZs+TBBwP5oJkL/xkkA/wUWVPpqBcT9hfpi/XBtBP3URjz5hznI/QTahvxqdQT+H2Ig+5fVzP6U+qr++F0I/
sJ6CPtP2dD9dorO/0YpCPzvPeD4Y0HU/QGu9v+L1Qj9Qbmw+ToB2P9Kkx7+FWEM/oSJgPpgFdz+FWNK/UrJDP+/zUz7MXXc/cY7dv9sCRD976Uc+
dYZ3P4FO6b+2SUQ/Zwo8Pr98dz+unvW/fIZEP7FdMD6hPXc/EEEBwMq4RD/I6SQ+M8Z2P+v8B8A94EQ/pLQZPoQTdj9+Ag/AdPxEPyfEDj6WInU/
DlEWwBkNRT8QHgQ+qfBzP5HnHcDdEUU/OY/zPXZ7cj/7wyXAeQpFPxyL3z1TwXA/muMtwLP2RD8FOcw9CsFuP4RCNsBq1kQ/2qG5PS16bD/g2z7A
malEP5TNpz0K7Wk/M6pHwFhwRD8nw5Y9lxpnPw+oUMDkKkQ/1YiGPZUEZD+Dz1nAn9lDP1lIbj2CrWA/WxpjwAx9Qz+BM1E9nxhdP3+BbMDKFUM/
gto1PfhJWT+s/XXAl6RCP1RDHD05RlU/gYd/wF0qQj+icQQ9iRJRP+WLhMAjqEE/WMvcPGy0TD+tU4nADh9BPzs5tDyeMUg/cxeOwF+QQD9GI488
ApBDP2fTksBy/T8/sPdaPITVPj+sg5fArWc/P7tgHjxiCDo/vyScwITQPj9CptA7ui41Pz6zoMB5OT4/MmdiO6tOMD/cK6XAHKQ9Pwh7bzp6bis/
JIupwAkSPT9N4Ka6nJQmP5PNrcDohDw/K9lMu4HHIT9v77HAef47Pz/smLuDDR0/Ae21wJaAOz+ECMK7GW0YP2jCucA2DTs/Gajiu73sEz/Ya73A
baY6PyfF+7skkw8/k+XAwHNOOj9LNAe8TGcLP4YrxMChBzo/AdUNvIpwBz+tOcfAY9Q5P4ZYEryGtgM/wQvKwDe3OT9jVxW8yUAAP0+dzMCvsjk/
2WoXvJkt+j756c7AZck5PzktGbxkgPQ+Nu3QwO/9OT/nOxu8SYnvPl+i0sDRUjo/kzYevKZX6z7VBNTAdco6P3C8Irzu+ec+LBDVwBJnOz8jaym8
Mn7lPk7A1cCfKjw/8d0yvJfx4z5fEdbAuxY9P9yrP7yoYOM+w//VwKUsPj8jZVC87dbjPgmI1cAobT8/bJNlvEFe5T4/p9TAkNhAP3C5f7zV/uc+
+FrTwKRuQj+Tp4+8IL/rPlqh0cCdLkQ/R1+ivPii8D4dec/AKRdGP2syuLwBrPY+j+HMwF8mSD+6SdG8kNn9PqHaycDCWUo/aMbtvBAUAz/3ZMbA
Q65MP1XgBr3ayAc/6oHCwE4gTz9+pBi9rwYNP6YzvsDYq1E/+TQsvfbHEj/9fLnAckxUP8CTQb3TBRk/TWG0wGD9Vj/Dvli9nLcfP5fkrsCuuVk/
+q9xvRrTJj+dC6nATnxcP/Yuhr05TS4/6tuiwDBAXz/PXZS91Rk2P95bnMBZAGI/FVyjvQosPj8jkpXA9bdkP4kfs72GdkY/rIWOwHBiZz+DnMO9
wetOP+w9h8CN+2k/KcbUvdx9Vz8uhX/Adn9sP3+O5r0ZH2A/CTdwwMLqbj/i5vi9McJoP/+gYMCFOnE/GuAFvpRacT+Z0lDAUGxzP9OED76V3Hk/
XttAwDB+dT+MWBm+1R6BP3XMMMCrbnc/ZlIjvkI6hT9ztSDAtjx5P+tpLb5xPIk/DqQQwKznej/Ylje++yGNPyymAMA8b3w/AtFBvkHokD/ekeG/
WdN9P3YQTL5VjZQ/MjLCvy4Ufz/ITVa+yA+YP9pEo78GGYA/BYJgvtRumz+i4YS/sZaAP5Omar4Vqp4/Yz1Ov1oDgT9OtXS+gcGhP3ohFL9OX4E/
tqh+vkC1pD8mLbe+26qBP/s9hL6whac/VQ8TvlXmgT9WFYm+NzOqP96YgT0REoI/fdiNvnS+rD8LZYY+aS6CP+uFkr76J68/Q0HoPr47gj99HJe+
GHCxP+/kIj93OoI/YZubvumWsz9ka08/CCuCPxYCoL5znLU/zaJ5P+8Ngj98UKS+lIC3Px++kD+y44E/vIaovhpDuT8kdqM/5qyBPzmlrL6/47o/
2PS0PzBqgT+PrLC+QmK8P8E3xT9AHIE/lp20vla+vT/lPdQ/zcOAP0N5uL61974/fgfiP5VhgD+WQLy+IQ7AP7uW7j+t7H8/qfS/vnwBwT/L7vk/
ogV/P7aWw77R0cE/7QkCQI4Pfj8DKMe+VX/CP4eFBkD0C30/zKnKvqEKwz8LbgpAV/x7P0gdzr6TdMM/rccNQDHiej+9g9G+Gr7DP1WXEED2vnk/
Xt7Uvlnowz9Q4hJAGZR4Pzsu2L639MM/b64UQAljdz9FdNu++eTDP1cCFkAzLXY/VrHevgq7wz+F5RZACPR0PyLm4b70eMM/A2AXQPi4cz8rE+W+
0iDDP2V6F0CFfXI/yjjovs60wj92PRdAOUNxPzNX674xN8I/b7IWQKoLcD9zbu6+KarBP2XjFUB32G4/bH7xvtkPwT9T2hRAS6ttP9yG9L6lasA/
OaETQM+FbD9Wh/e+yby/P/FBEkCmaWs/Nn/6vmgIvz8KxhBAbFhqP7Nt/b5nT74/bTYPQKxTaT/3KAC/nZO9P+WbDUDiXGg/f5UBv8zWvD+D/gtA
dnVnP/H7Ar9jGrw/CWYKQMCeZj/EWwS/fV+7P1HZCED92WU/brQFv/qmuj+tXgdASChlP2AFB7+08bk/9vsFQJCKZD8FTgi/OEC5P8y1BECZAWQ/
yI0Jv7aSuD+SjwNAAo5jPxrECr8S6bc/iYsCQD8wYz988Au/3EK3P6CqAUCX6GI/eBINv3Sftj9U7ABAIrdiP58pDr8N/rU/g04AQL+bYj+VNQ+/
2F21Pxqc/z8ZlmI/EDYQv+m9tD+Rzf4/pqViP9AqEb8jHbQ/4yj+P6bJYj+bExK/OXqzPwqh/T8iAWM/S/ASv+DTsj9UJf0/60pjP8vAE7/rKLI/
faL8P5ilYz8PhRS/OHixP3cD/D+HD2Q/DT0Vv6DAsD9XMvs/6IZkP7noFb/9ALA/pBj6P7oJZT8MiBa/YDivP6We+D/OlWU/9RoXvyVmrj/bqvY/
0ihmP1+hF7+eia0/UCL0P1vAZj83Gxi/c6KsP6/r8D/tWWc/bYgYv4Owqz+h7Ow/A/NnP9/oGL8gtKo/JwzoPx2JaD9nPBm/jq2pPxQx4j/MGWk/
34IZvxydqD8HRds/t6JpPw+8Gb8gg6c/UzHTP6Ehaj+k5xm/EWCmP+vgyT9rlGo/PwUav5g0pT/VQb8/HPlqP4UUGr90AaQ/5USzP/RNaz8dFRq/
I8eiP2repT9UkWs/oAYavwCGoT9dB5c/tcFrP6PoGb8tPqA/xbqGP67daz/Kuhm/te+eP4rtaT/u42s/tXwZv12anT+6eEM/O9NrPwYuGb+zPZw/
wx8aP2uqaz92zhi/1diaPyjo2z5taGs/6l0Yv6ZqmT8ZUHw+QwxrP1zcF7+58Zc/m+laPQeVaj/JSRe/P2yWP1xCGL7zAWo/QqYWvyLYlD+l+be+
cVJpP/7xFb8TM5M/U+ETvyWGaD9lLRW/nHqRPz6DTb/1nGc/D1kUv1Ssjz+hT4S/GJdmP8t1E7/kxY0/6Haivyt1ZT+ghBK/DsWLP3oQwb87OGQ/
tYYRvwCoiT/h89+/z+FiP1J9EL9SbYc/+ff+v/dzYT/vaQ+/QxSFP6r5DsBO8V8/PE4Ov9Ocgj8+Xh7A+1xePxYsDb/5B4A/fZUtwKG6XD+BBQy/
+q56P26LPMBSDls/qtwKvzEcdT8iLEvAfVxZP/KzCb+6Xm8/ZGRZwN6pVz/bjQi/fH9pP+0hZ8Bo+1U/BG0Hv1GJYz+ZU3TAL1ZUPyhUBr/eiF0/
rHSAwFK/Uj8dRgW/JoxXPx5qhsDZO1E/x0UEv+mhUT9nA4zAo9BPPwtWA78E2ks/ejqRwFWCTj/QeQK/C0VGPzMKlsA6VU0//7MBv6LzQD8/bprA
LU1MP3EHAb+k9Ts/AWOewI5tSz/kdgC/Q1o3P6HlocBAuUo/+QQAv0IvMz8A9KTAjjJKP21o/75ogS8/4YynwCDbST/zDf++wlssP8evqcD+s0k/
2P7+vpPHKT/tXKvAkr1JPxk//77qyyc/U5WswLT3ST9J0v++8W0mP5JarcCpYUo/tV0Av8uwJT/1rq3AKvpKP2v+AL/alSU/YZWtwG+/Sz8szAG/
5BwmPykRrcA+r0w/nMcCv9BDJz8rJqzA9cZNPwbxA7/WBik/w9iqwIwDTz9WSAW/emArP6gtqcCwYVA/JM0Gv/pJLj/mKafAy91RP8Z+CL+MuzE/
u9KkwAJ0Uz9CXAq/V6w1P44tosA9IFU/UWQMv2sSOj/TP5/AOt5WP2uVDr8G4z4/SA+cwJypWD/Q7RC/HhNEP9GhmMDhfVo/gmsTv/mWST+U/pTA
eFZcP0cMFr9lYk8/zyuRwM4uXj/IzRi/jmhVP7QvjcBbAmA/c6wbv8ucWz8oEInAqsxhP3elHr/h8mE/YdOEwG+JYz/etSG/Kl5oP5t/gMCkNGU/
n9okvxHSbj/jNXjAlMpmP7oQKL9BQnU/e1ZvwNxHaD8tVSu/oqJ7PxdsZsB9qWk/8aQuv8/zgD83gV3ADe1qP/38Mb8IA4Q/s59UwLoQbD9bWjW/
k/mGP93QS8BEE20/ILo4v03TiT/HHUPABfRtP2sZPL/Xi4w/GI86wBOzbj91dT+/YB+PP/EtMsDTUG8/qMtCv9KKkT+CASrAls5vP4cZRr+Oy5M/
3w8iwDEucD+qXEm/mN+VPzZeGsD+cXA/vpJMv3/Flz9a8RLA3ZxwP5a5T793fJk/3s0LwPaxcD8Vz1K/aASbP+z3BMCWtHA/IdFVv6xdnD8S5vy/
H6hwP6i9WL8riZ0/RYPwv/2PcD+wklu/VIiePw/K5L98b3A/U05evyNdnz/Pvdm/oklwP6TuYL/sCaA/TV/PvywhcD/AcWO/apGgP6avxb9++G8/
19Vlv8D2oD9Xrry/idFvPykZaL9QPaE/A1u0v72tbz/tOWq/kmihP72yrL8Xjm8/ZzZsv018oT8VsqW/M3NvP/wMbr+CfKE/MVefv0Fdbz8tvG+/
UG2hPzmhmb8JTG8/d0Jxv6lSoT8Oj5S/IT9vP2Wecr+QMKE/1x+Qv/s1bz+vznO/qwqhP8VQjL/wL28/P9J0v4HkoD+FHYm/NyxvPxmodb8vwaA/
L4GGvxsqbz9mT3a/GqOgP7J3hL8NKW8/ecd2vxuMoD+E/oK/nShvP8sPd7+ofaA/aheCv4Eobz/1J3e/xHigP4fJgb8NPi4/0aMPOxv2wz4d7bBA
uEQuP1PYEjv7McQ+Q9WwQLhYLj9+dBw7EeXEPpSNsEAJei4/e4QsO5ANxj6sFbBAraguP7M1QzsmqMc+GG2vQK3kLj/kymA7QrDJPm2TrkAaLi8/
McWCO0IgzD5HiK1A+4QvPyTimDus8c4+cUusQEjpLz/N7rI7tR3SPovcqkDdWjA/ACPROw+d1T5GO6lAhtkwP8m28zthaNk+AWenQPxkMT9ndg08
WnjdPilfpUDp/DE/fYwjPKHF4T4BI6NA4qAyP7dJPDwzSeY+27GgQGVQMz+J11c8qPzqPh0LnkDeCjQ/YGJ2PNDa7z4oLptApM80Px0PjDyR3/Q+
VhqYQPOdNT/VoJ48Wgf6PvzOlED0dDY/UgGzPJlP/z6US5FAvVM3P/ROyTxCWwI/vY+NQFU5OD/VrOE8dR0FP1CbiUC8JDk//Tz8PFvuBz8WboVA
7BQ6P1CODD38zQo/1QeBQNIIOz+QNBw9sbwNP9LQeEBU/zs/WSEtPay6ED+7H29AS/c8PwZjPz07yBM/ZfxkQHzvPT/MA1M9uuUWP1JnWkCd5j4/
4gtoPSsTGj+ZYU9AVts/P9WCfj0PUB0/3OxDQDzMQD8KNos9rJsgPxgLOEDkt0E/deKXPdj0Iz/avitA3JxCP7VDpT2ZWSc/FAsfQKF5Qz/qVbM9
+8YqP2XzEUCgTEQ/RxLCPdk5Lj/IewRAKhRFPwFu0T1RrjE/qFHtP4HORT/oW+E9nR81Pzr/0D/ceUY/V83xPQCIOD+AC7Q/dBRHPx5YAT5Y4Ts/
0oKWP4icRz8x9wk+ICU/PzPmcD9xEEg/D7gSPnxMQj8z1TM/qG5IP82OGz5xUEU/cuHrPtu1SD96biQ+4ilIP0pjXT725Eg/dUktPtTRSj9I9Pm8
NPtIPwQRNj6qQU0/BciOvi/4SD9Htj4+WHNPP0RGB7/s20g/KCtHPpBhUT/1Tke/36ZIP+xhTz7RB1M/vquDv+1ZSD/XTFc+hGJUPwyco79x9kc/
H99ePidvVT/dZMO/O35HP8ANZj5mLFY/LvPiv5LzRj8Uz2w+CJpWPwkaAcAhWUY/jxpzPgC5Vj+YihDA5rFFP27peD53i1Y/asIfwBgBRT9GN34+
rRRWPxO5LsAYSkQ/yYCBPixZVT+3Zj3AWZBDP7Cjgz5nXlQ/PMRLwEfXQj/ghIU+gipTP7zKWcArIkI/AiaHPvjDUT84dGfAFHRBP5mJiD6uMVA/
obp0wL3PQD/asok+rXpOPx3MgMCAN0A/zaWKPi6mTD+1A4fASa0/P1tniz59u0o/tAGNwJQyPz/4/Is+YsFIP5/EksBryD4/dWyMPg6+Rj+PS5jA
aG8+P/67jD4Et0Q/wpWdwLMnPj8I8ow+CrFCP4OiosAO8T0/DBWNPm+wQD9PcafA5Mo9P2crjT7EuD4/mQGswFa0PT9sO40+rMw8PxtTsMBHrD0/
TkuNPujtOj8VZrTAbLE9P+FgjT5qHTk/zzq4wF7CPT+EgY0+a1s3P9vRu8Cq3T0/KbKNPnKnNT8ZLL/A1wE+P1H3jT58ADQ/gkrCwG0tPj/kVI4+
E2UyPw8uxcD6Xj4/QM6OPlDTMD/118fAEJU+P0Zmjz6BSC8/4EnKwFHOPj9WH5A+rcEtP7qFzMBwCT8/O/uQPvE7LD9ljc7AK0U/Pz37kT5MtCo/
p2LQwFaAPz9GIJM+wicpP38H0sDcuT8/3mqUPmSTJz8QftPAuPA/PyHblT4c9CU/+sjUwO8jQD/NcJc+H0ckP+vq1cCZUkA/YSuZPqiJIj+G5tbA
4HtAPxsKmz5IuSA/Cr7XwP6eQD8HDJ0+m9MeP45z2MBKu0A/EjCfPn3WHD8YCdnAONBAPxl1oT5nwBo/q4DZwGXdQD/o2aM+apAYP1fc2cCN4kA/
Kl2mPrNFFj8rHtrAjd9AP3b9qD7l3xM/9UfawFjUQD9huas+TV8RP1hb2sD4wEA/co+uPrfEDj+lWdrAhaVAPxJ+sT5BEQw/TETawCqCQD+hg7Q+
mkYJP2Ic2sAfV0A/gJ63Pi9nBj/T4tnArCRAP/TMuj4ldgM/B5jZwBzrPz8NDb4+vHYAPzI82cDDqj8/slzBPgTZ+j6Iz9jABWQ/P8i5xD7vtvQ+
D1LYwFIXPz8rIsg++o/uPqHD18AsxT4/jJPLPq5t6D7ZI9fAMG4+P24Lzz7JWeI+WXLWwBYTPj9Ah9I+6V3cPtau1cCwtD0/YgTWPnyD1j432dTA
7lM9Pw6A2T6a09A+8fDTwOXxPD9e99w+PlfLPoj10sDbjzw/Y2fgPv8Wxj5z5tHAPS88PxbN4z7jGsE+iMPQwKfROz87Jec+A2q8PsSMz8DkeDs/
amzqPuoKuD40Qs7A8CY7Pyef7T5IA7Q+auTMwO3dOj/nufA+EliwPjB0y8AUoDo/GrnzPo0NrT6v8snAsG86PymZ9j7QJqo+AmHIwBVPOj+JVvk+
naanPsvAxsCVQDo/re37PluQpT6aE8XAekY6P/ta/j7s5qM+K1vDwP5iOj9oTQA/5ayiPlaZwcA/mDo/yFQBP+bkoT460L/AMOg6P9NBAj/zkaE+
CQK+wJJUOz+5EgM/ZLehPu0wvMDt3js/ssUDP9VYoj4sX7rAjog8PwxZBD/YeqM+7Y64wHtSPT8vywQ/pyGlPjTCtsBwPT4/mRoFP6NSpz7i+rTA
2kk/P+ZFBT9SE6o+7jqzwOl3QD/ZSwU/GGqtPkaEscCLx0E/VisFPw1dsT6H2K/AdDhDP1vjBD8w8rU+7DiuwBjKRD8IcwQ/lC+7PlCmrMCve0Y/
pNkDPzUbwT6FIavAO0xIP6cWAz+Kusc+FaupwH86Sj+2KQI/fxLPPjRDqMADRUw/shIBPyAn1z6u6abAJGpOP2yj/z5W+98+9p2lwB2oUD8xzvw+
tJDpPoBfpMD//FI/vKb5Po7m8z7FLaPArGZVP3su9j7L+f4+5weiwM7iVz9ZZ/I+kWIFP93soMDWblo/tlPuPlugCz+Z25/AAAhdP1X26T4LMRI/
0dKewFSrXz9RUuU+WQ4ZP0PRncCsVWI/JmvgPm8wID+01ZzAvQNlP69E2z5tjic/0t6bwBayZz8Y49U+Nx4vPwXrmsAqXWo/3UrQPubUNj8m+JnA
WgFtP72Ayj4zpz4/FwSZwACbbz+nicQ+X4hGPwkNmMB8JnI/l2q+PudqTj9vEZfARaB0P5oouD6yQFY/6Q+WwAkFdz/VyLE+q/tdPx4HlcC7UXk/
ZVCrPvuNZT+A9ZPAnIN7Py/EpD6Q6mw/QNmSwE2YfT/GKJ4+jgV0P52wkcDRjX8/dYKXPlPUej/ieZDATrGAP0/VkD6hpoA/VjOPwMqKgT8wJYo+
HrSDP6bbjcAKU4I/zXWDPm6Phj+tcYzA8AmDP2iVeT5MNok/IfSKwJavgz9xTmw+c6eLP3ZhicBGRIQ/dhxfPqfijT8LuIfAcMiEP0AEUj6J6I8/
gvaFwKk8hT/YCUU+drqRP6QbhMCloYU/eTA4Pnhakz9tJoLAL/iFP3V6Kz4dy5Q/NxaAwB9Bhj9E6R4+Sw+WP1DVe8BYfYY/pX0SPh8qlz/VR3fA
ya2GP5U3Bj7+Hpg/2oRywGvThj/pLPQ9kvGYP8iNbcA574Y/ijLcPaKlmT9yZGjAKwKHP+Z9xD2wPpo/QwtjwEINhz+8DK0937+aP4uFXcCNEYc/
ytyVPf8rmz+U11fAPBCHPzzYfT3BhZs/hQZSwJUKhz/RclA9iM+bPwgYTMDkAYc/0IcjPVQLnD+SEkbAbveGP5ct7jx3Opw/p/w/wGnshj8KQpY8
MV6cP/zcOcD34YY/6E39O6B3nD9KuzPAFdmGP1icNLvHh5w/TaAtwJTShj9+yVa8f4+cPySVJ8AQz4Y/eg2/vNePnD8FoyHA7c6GP227CL0eipw/
fdIbwFXShj9YQzG9sn+cPzAsFsAp2YY/5A9ZvSlynD82uBDA++KGP1QIgL3eYpw/e34LwATvhj/vGZO9HVOcPzCGBsAj/IY/w7OlvVlEnD/31QHA
6AiHPwvNt71AOJw/L+f6v5QThz8cXcm9YTCcP6vJ8r8uGoc/blvavfotnD/hXOu/kxqHPyfA6r26MZw/Yqnkv5MShz9OhPq9IDycP4O03r8HAIc/
4tAEvkdNnD9agdm/4+CGP7AJDL4bZZw/KhHVv0mzhj+k6hK+QIOcPzli0b+cdYY/hXIZvkinnD8ocM6/kCaGP7igH76R0Jw/ODTMvzbFhT86dSW+
Rv6cP2ioyr8RUYU/s/AqvnovnT/3xMm/EsqEP3YUML4mY50/MoLJv54whD9X4jS+LpidP43Xyb+FhYM/nFw5vmXNnT+du8q/+cmCPwuGPb7UAZ4/
mSPMv37/gT/PYUG+pDSePwcFzr/WJ4E/M/NEviVlnj8IVtC/7kSAP4k9SL6kkp4/SQ3Tv6exfj9EREu+ZLyeP8Mi1r89y3w/6QpOvlDinj+jj9m/
xNp6P+uUUL5FBJ8//k3dvzPkeD+u5VK+CCKfP4JY4b8w63Y/kgBVvv46nz/bq+W/6vJ0P8voVr5LTp8/HkfqvwL+cj9IoVi+rlqfP+0q779zDnE/
2CxavmJenz9jWfS/fiVvP3GOW75WV58/0NX5v7lDbT8iyVy+RUOfP4+l/78OaWs/EOBdvp0fnz+35wLAwJRpP5/WXr6N6Z4/8S0GwI/FZz+ssF++
C56eP7ypCcDN+WU/fHJgvu05nj9+Xw3AhC9kP5wgYb4Bup0/ZlMRwJxkYj/8v2G+XBudP/qJFcDxlmA/C1Zivo5bnD+RBxrAg8ReP8DoYr6/eJs/
DNAewJPrXD+qfmO+s3GaPx/nI8ChCls/JR9kvvBFmT/3TynAmiBZPyXSZL6o9Zc//AwvwMAsVz/un2W+m4GWP/AfNcDkLlU//JBmvgbrlD+NiTvA
fydTPwquZ77BM5M/WElCwL8XUT8cAGm+g16RP7BdScBnAU8/QJBqvtlujz+8w1DAsOZMP3RnbL60aI0/NndYwDDKSj/Ljm6+RlCLP5hyYMCwrkg/
iw9xvsEpiT/br2jA/pZGP+nyc752+YY/CyhxwM2FRD+8QXe+/MOEPzPTecCdfUI/RAR7vqiNgj86VIHAr4BAP+JBf75pWoA/6c6FwAWRPj9qAIK+
YVt8PwJUisBJsDw/FaOEvvwUeD9p3Y7Ayd86P/+Kh75/5nM/xWSTwFwgOT+4uYq+yNNvP9Pjl8Bncjc/UDCOvvjfaz9WVJzA69U1P07vkb7tDWg/
P7CgwJ9KND/G9pW+7V9kP4bxpMD8zzI/aEaavszXYD9JEqnAXGUxP4bdnr6sdl0/kAytwAYKMD8Pu6O+SD1aP4PasMBNvS4/pd2ovlQsVz9zdrTA
nn4tP6lDrr6wRFQ/Sdu3wI9NLD8v67O+74dRP7gEu8DsKSs/AtK5vm33Tj+w7r3AwhMqP6r1v75/lEw/ypTAwF0LKT9/U8a+IGBKP0/zwsA+ESg/
qOjMvnFbSD/yBsXACyYnPx2y075qh0Y/Kc3GwH1KJj/MrNq+COVEPxNEyMBgfyU/stXhvjR1Qz92asnAgcUkP+Ep6b6ROEI/5T/KwJodJD95pvC+
qi9BP53EysBDiCM/vEj4vsNaQD9S+crA6QUjPwwHAL+yuT8/KN/KwLyWIj8G+gO/sUs/P6V3ysCqOiI/DPwHv0EPPz8IxcnAZPEhP9oLDL9xAj8/
HsrIwGi6IT8nKBC/HiM/P2SKx8ADlSE/n08UvxFvPz+nCcbAY4AhP+SAGL9n4z8/UEzEwJp7IT+cuhy/Q31APwJXwsCdhSE/bvsgv7k5QT+QLsDA
S50hP/NBJb/wFUI/K9i9wHDBIT+rjCm/6w5DPxhZu8DO8CE/A9otv6YhRD+mtrjAIyoiP08oMr9lS0U/Ifa1wB1sIj+8dTa/c4lGP38ds8BotSI/
VMA6v2XZRz8lMrDAxQQjPwkGP78iOUk/ZzmtwCNZIz/JREO/6qZKP3w4qsCdsSM/XHpHv30hTD9sNKfAbg0kP3CkS7+op00/9TGkwPRrJD+mwE+/
bThPP3I1ocC/zCQ/p8xTv1DTUD+nQp7AnC8lPxzGV7/jd1I/tVybwJSUJT+lqlu/nSVUP3qGmMD++yU/33dfvybcVT9RwpXAgWYmP3srY798m1c/
QBKTwAzVJj85w2a/ZGJZP/B3kMDeSCc/7Dxqv/kwWz+G9I3AhMMnP5GWbb8zB10/l4iLwPZFKD9wznC/HOVeP4I0icD50Sg/FeNzv73KYD+M+IbA
XWkpPz3Tdr/7t2I/ntSEwAMOKj/inXm/m6xkP63IgsC6wSo/R0J8vy6oZj9u1IDAL4YrP/W/fr/Yqmg//e19wMFcLD9Vi4C/WrRqP3peesB2Ri0/
LqOBv83DbD9a93bA4kMuP5+ngr/I124/ObdzwAhVLz/jmIO/o+5wP/mdcMBDeTA/U3eEv3EGcz8+q23APa8xP2NDhb/EHHU/dt5qwNz0Mj+i/YW/
mi53P103aMAtRzQ/raaGv484eT+UtmXAX6I1PyI/h7+lNns/z1xjwN4BNz+vx4e/eyR9PxgrYcBuYDg/F0GIv5r9fj+rIl/AQ7g5PyCsiL/VXoA/
B0VdwCEDOz+LCYm/6C+BP9STW8ChOjw/D1qJv5DvgT+kEFrAZ1g9P1Weib9xm4I/HL1YwFtWPj/81om/PjGDP5WaV8DVLj8/jwSKv9Wugz+KqlbA
1dw/P4Mnir9oEoQ/Wu5VwDpcQD84QIq/jFqEPyJnVcDyqUA/8k6Kv0OGhD+pFVXAEcRAP9dTir/plIQ/bfpUwPg4ZD+ctCU/cZQXP9RbnUDrPmQ/
ncIlPxS4Fz/BO51AiFBkP6fsJT+VIhg/l9ucQBZtZD/bMiY/c9IYP2w7nEBrk2Q/epUmPyXFGT+JW5tAAsJkP9UUJz8/9xo/eDyaQAf3ZD9FsSc/
fGQcP0DfmEBpMGU/MWsoP9AHHj/HRJdA6mtlPxtDKT+E2x8/z22VQD+nZT+QOSo/NNkhPy1bk0Ak4GU/IU8rP+r5Iz9qDpFAcxRmP2uELD9SNiY/
GImOQDRCZj8h2i0/4IYoP3vMi0CoZ2Y/+VAvP9zjKj/W2YhAWINmP6fpMD9dRS0/87KFQCCUZj/npDI/gqMvP6FZgkAtmWY/fIM0Pz32MT+OoH1A
AJJmPyOGNj/XNTQ/YjJ2QGd+Zj+CrTg/41o2P8FtbkB1XmY/L/o6PzReOD9DWGZAcDJmP7hsPT86OTo/q/hdQMr6ZT+MBUA//eU7Pz9WVUAVuGU/
9MRCP8FePT+SeExA8WplPx2rRT9Lnj4/nGdDQPQTZT8iuEg/+p8/PzosOkCps2Q/8OtLP6hfQD9Y0DBAeEpkPzdGTz+V2UA/ml4nQJrYYz9zxlI/
ggpBPxPiHUAKXmM/9mtWP7PvQD+KZhRAQ9piP9c1Wj/zhkA/W/gKQNdMYj/dIl4/kc4/Py2kAUAbtWE/jjFiP1TFPj8A7vA/KhJhPzJgZj9Iaj0/
NfzeP+ViYD++rGo/OL07P1yNzT8Fpl8/0BRvP2W+OT+su7w/LNpeP9GVcz+Sbjc/DaGsP/j9XT8CLXg/DM80PztXnT8HEF0/Z9d8P7rhMT8i944/
Hg9cP97IgD8gqS4/LZiBPz36Wj9NLIM/YSgrPzOfaj+s0Fk/SZSFP0ljJz+PYFQ/FJJYPwf/hz9UXiM/gJRAP5g+Vz+8aoo/nR4fP45TLz/f1lU/
kNWMP9upGj/7ryA/J1xUP7E9jz9mBhY/hLMUPz/QUj9coZE/ETsRP7llCz+ENVE/1/6TPyNPDD9nxwQ/245PP3hUlj9CSgc/M9EAP6XfTT+toJg/
VTQCP4bq/j6xK0w/EOKaP/sq+j7KngA/OXdKP2YXnT/C6+8+mzMEP7/GSD+aP58/AbvlPogTCj/4Hkc/y1mhPz+o2z6WGBI/rYRFP0hloz89wtE+
kxgcP578Qz+XYaU/3xbIPhbmJz9si0I/Zk6nPwKzvj4SUjU/fzVBP5krqT9IorU+UCxEP9/+Pz9M+ao/5u6sPvBDVD8V6z4/zLesP3KhpD4JaGU/
Dv09P5dnrj/gwJw+72h3PwM3PT9ZCbA/bVKVPuELhT9mmjw/7p2xP+9Zjj7xo44/3Sc8P14msz/w2Yc+vmeYPy3fOz/Qo7Q/Z9OBPqtDoj83vzs/
iRe2PzmMeD52JKw/+MU7P+mCtz9vYW4+0/e1P4vwOz9c57g/riFlPuGsvz9EOzw/U0a6PyjGXD42Nck/x6E8P0Ghuz8wRlU+doTSPxgfPT+U+bw/
QZdOPrOP2z+7rT0/r1C+P8itSD6bTOQ/1kc+P9+nvz86fUM+wbHsP1TnPj9ZAME/BPg+PsC29D8Hhj8/NVvCP+APOz5tVPw/0B1AP2m5wz/rtTc+
J8IBQMCoQD/AG8U/a9s0PhMgBUBFIUE/2oLGPz9xMj4rQQhAPoJBPyfvxz+2aDA+gyILQBTHQT/gYMk/iLIuPjLBDUDP60E/CNjKP1w/LT7BGhBA
Ke1BP2tUzD+ZACw+GS0SQJPIQT+j1c0/b+cqPgz2E0A/fEE/FVvPP4blKT7JcxVAHQdBP/Lj0D+Z7ig+8KQWQNhoQD9Ab9I/cPcnPnWIF0DNoT8/
1/vTP4H1Jj47HRhA97I+P2eI1T/N3yU+o2IYQPGdPT95E9c/Fq8kPgZZGEDkZDw/dZvYP15dIz4GAhhAdwo7P7Ae2j/d5SE+4l8XQLuROT9qm9s/
HUUgPoh0FkAg/jc/2Q/dPwd5Hj7eQRVAYFM2PzF63j/lgBw+zMoTQGiVND+q2N8/K10aPmwTEkBLyDI/gynhP3UPGD4EIBBALvAwPwRr4j9RmhU+
ZfQNQDsRLz+Pm+M/HAETPhqVC0CFLy0/n7nkP8dHED5rCAlAAE8rP8vD5T/Pcg0+HlUGQHBzKT/OuOY/GocKPnyBA0BuoCc/jpfnP9CJBz4lkwBA
UtklPx9f6D88gAQ+5Rv7PzMhJD/FDuk/iG8BPkjs9D/ReiI/96XpP8S5/D0soe4/k+ggP2Ik6j+7mvY9+ULoP3xsHz/qieo/vIvwPQPU4T8yCB4/
odbqP2eW6j31Uts/A70cP8YK6z/2w+Q9UsLUP+uLGz/JJus/XB3fPSwmzj+bdRo/RCvrP+6q2T3ngMc/cXoZP/kY6z+IdNQ95tLAP42aGD/R8Oo/
0IHPPWYauj/V1Rc/17PqP5fayj1xVLM/CCwXPzlj6j8fh8Y9lHusP8mcFj87AOo/so/CPc2IpT+nJxY/NIzpPzz8vj0ZdZ4/KswVP4sI6T+q1Ls9
eziXP9iJFT+sdug/wSG5PbLKjz83YBU/BNjnP3Putj2iIog/0E4VP/8t5z9GRbU9fjeAP0BVFT8DeuY/FzG0PdEAcD8xcxU/ab3lPw+9sz12514/
aagVP3n55D+D87M9KRBNP870FT9eL+Q/Kt60PZxoOj91WBY/KmDjP02Htj3V3yY/ntMWP9CM4j+o+bg9jmUSP6xmFz8etuE/xD+8PafX+T4qEhg/
wNzgP1ljwD2P0sw+ztYYPzkB4D+SbsU9g6+dPnm1GT/hI98/W2zLPQ/KWD4yrxo/5ETePy9o0j3Wo+M9HMUbP0Fk3T9SbNo9zIvNO3v4HD/Ngdw/
74HjPTy30r2jSh4/Np3bPyux7T0Cal2+7bwfPwe22j/lAPk94saqvqpQIT+sy9k/jbsCPrPA6L4RByM/c93YPyaMCT4gOxS/M+EkP5Pq1z+C8xA+
fNk0v+7fJj8q8tY/2/EYPnkeVr/aAyk/S/PVP/2FIT5a6Xe/OE0rP/3s1D+grSo+TAuNv+m7LT9F3tM/WWU0Ps8/nr9jTzA/LsbSP4OoPj6nfa+/
rwYzP9ej0T86cEk+bq7Av2TgNT99dtA/uLNUPvK60b+m2jg/fT3PP9JoYD52iuK/GfM7P134zT+UhGw+TgTzv+UmPz/Rpsw/hfp4PsKHAcC3ckI/
v0jLP0Tegj7GSQnAyNJFP0LeyT9sXYk+bLwQwORCST+wZ8g/T/KPPmrUF8B1vkw/oOXGP22Ulj47hx7Ai0BQP+RYxT9lO50+wcskwObDUz+DwsM/
wN6jPk2aKsD0Qlc/tyPCP+N1qj547C/A2rdaP+19wD97+LA+2Lw0wIQcXj+/0r4/w163PkYHOcCramE/8CO9P4yhvT5uyTzA5JtkP1lzuz8MusM+
pQJAwLKpZz/twrk/FaLJPsOzQsCljWo/phS4PxZUzz4q30TAdEFtP3xqtj++ytQ+FIhGwBm/bz9bxrQ/WAHaPs6xR8D0AHI/FyqzP//z3j58YEjA
5QF0P2aXsT9mn+M+9plIwG+9dT/TD7A/8QDoPjZlSMDUL3c/tpSuP58W7D4cykfAO1Z4Py4nrT/Z3u8+z9BGwMoueT8eyKs/1FjzPhGCRcDCuHk/
J3iqPyiE9j5I5kPAh/R5P6Q3qT/1YPk+qAVCwK3jeT+vBqg/DvD7PnzoP8ABiXk/H+WmPwcz/j6alz3Afuh4P4nSpT9CFgA/OBw7wD4HeD9HzqQ/
IvAAP9F+OMBk63Y/fdejP22pAT/hxTXA+5t1PyHtoj++RAI/4/YywNEgdD/4DaI/5MQCP0AWMMA/gnI/oDihP/UsAz8wJy3AAMlwP5RroD8/gAM/
NiwqwAf+bj8ypZ8/jcIDP1wnJ8BNKm0/xuOePwT4Az9HGiTAnFZrP5Ulnj/zJAQ/ZAYhwGKLaT/yaJ0/FE4EP5HsHcCF0Gc/RKycP194BD/XzBrA
PS1mPwfumz/wqAQ/2KUXwPOnZD/NLJs/luQEP251FMAdRmM/O2eaP6MvBT+nORHAMwxiPxOcmT8CjgU/5fENwK79YD81ypg/yAIGP2udCsAJHWA/
q/CXP2GQBj+ROQfAwWtfP68Olz+IOAc/0sIDwEzqXj+rI5Y/hvwHP1w4AMArmF4/My+VPxbdCD9UNPm/B3RePwkxlD9J2gk/9NDxv7Z7Xj8ZKZM/
bPMKP61I6r9TrF4/dheSP+0mDD9RnuK/XwJfP1P8kD9ncg0/9NXav9F5Xz8D2I8/u9IOP/zy0r8tDmA/AquOPzJEED/L+cq/nbpgP/J1jT+qwhE/
ZfHCvwp6YT+bOYw/kEkTP87iur8uR2I/6/aKP+DTFD9a2bK/oBxjP/yuiT87XBY/auGqv+f0Yz8IY4g/Yt0XP+8Io79/ymQ/XRSHPxJSGT9nX5u/
8JdlP1LEhT/vtBo/RvSTv9NXZj9IdIQ/jAAcPwDXjL/nBGc/oCWDP9QvHT8oFoa/K5pnP77ZgT9UPh4/RoB/v+cSaD8KkoA/NCgfP4XHc7/Damg/
3p9+PyLqHz9tIGm/151oP6EpfD9FgSA/4ahfv76oaD/1w3k/UesgP1B9V7+ViGg/OXF3P78mIT9VtlC/ADtoP5MzdT/fMiE/SWZLvza+Zz/dDHM/
sA8hPxmaR78CEWc/lP5wP9C9ID/NWUW/0jJmP+AJbz+dPiA/CKhEv7QjZT+VL20/UZQfP/aBRb9d5GM/KHBrP/vBHj9p4Ee/H3ZiP5rLaT8kyx0/
MLVLv97aYD98QWg/7LMcPwfrUL8FFV8/7NBmP76AGz+dZle/eSddP5d4ZT8vNho/7wZfv4wVWz+wNmQ/C9kYPyKmZ7/n4lg/DwljPzVuFz9XGnG/
gpNWP0DtYT+L+hU/5zZ7v5UrVD+F4GA/8IIUP7Tmgr+Er1E/x99fPwsMEz9PVoi/0iNPP6znXj93mhE/wtCNvxaNTD+o9F0/hTIQP148k7/u70k/
CgNdPxPYDj88gJi/8FBHPxMPXD+Ajg0/4IOdv6K0RD/8FFs/rFgMPwYvor9sH0I/DxFaP/c4Cz99a6a/iJU/P6P/WD+SMQo/wCSqv/AaPT8u3Vc/
lEQJP49Hrb9hszo/V6ZWP/RzCD9zwq+/QWI4PwRYVT8fwQc/LYexv5sqNj9T71M/KS0HP0SKsr8aDzQ/mmlSP7i4Bj8Lw7K/ChIyP3LEUD9RZAY/
nSqyv0g1MD+8/U4/IzAGP168sL84ei4/ohNNP+EbBj+kdq6/xuEsP5QESz/hJgY/klqrv3hsKz9Uz0g/GVAGP6Jsp795Gio/9nJGP4WWBj/ytKK/
nOsoP87uQz8q+QY/4jydv17fJz9sQkE/3XYHP94Ol78A9SY/om0+P1wOCD8kNpC/gSsmP4JwOz/tvQg/676Iv6CBJT9RSzg/d4MJP6a2gL/v9SQ/
f/40P5NcCj9nVnC/04YkP62KMT+nRgs/2Vdev5MyJD+18C0//D4MP42PS79f9yM/oTEqP9JCDT/WGji/W9MjP59OJj+MTw4/pxYkv6TEIz8PSSI/
wmIPP8OdD79PySM/fSIePyh6ED99l/W+bt8jP43cGT+CkxE/K3vLvhkFJD/qeBU/o6wSP0Meob5yOCQ/TfkQP5HDEz/2Zm2+qXckP4BfDD+01hQ/
E88YvvvAJD9XrQc/7uQVP7x6ib2+EiU/uOQCP2HtFj/WXmk8W2slP1oP/D6S7xc/TgPCPVbJJT+4MPI+bOsYP7BlMj5YKyY/0THoPhThGT9eVIE+
QpAmP9YW3j7w0Bo/Yd2oPij3Jj/949M+kLsbP1/Lzz5GXyc/i53JPpyhHD9YIfY+/McnP61Hvz7cgx0/1vQNP9IwKD9/5rQ+OWMeP9uZID9vmSg/
QH6qPstAHz9NBzM/mAEpPzoToD6xHSA/FEZFPyxpKT+WqZU+BPsgPyZdVz8j0Ck/SEWLPuHZIT+QU2k/gTYqPzHqgD50uyI/AzF7P1qcKj8/OG0+
uKAjP/V/hj/dASs/Nr1YPmqKJD8yZ48/XGcrP7dpRD4ReSU/21WYPzrNKz/JQzA+Sm0mPylSoT/rMyw/W1EcPnhnJz/JYKo/AJwsPw+YCD7kZyg/
loWzPycGLT8yOuo9q24pP/XDvD8ocy0/OsvDPcl7Kj9qH8Y/6eMtP/vtnT0Wjys/bZrPP31ZLj+1WXE9L6gsPxU22T8h1S4/ACIoParGLT878uI/
NVgvP3KMwDxv6S4/g87sPz3kLz/hxs47sw8wP0XJ9j/xejA/YU0svIc4MT+jbwBAbh0xP3XZ3LwWYzI/4YUFQF3NMT8VIjC9j44zP5ikCkBPjDI/
MyFwvfS5ND8FyQ9AwlszP98rl71F5DU/HvAUQA89ND82WrW9Ugw3PwUWGkBPMTU/7JLSvQExOD+FNh9AQDk2P57M7r0oUTk/2EwkQDlVNz/E/gS+
vWs6PxxUKUAThTg/GA4Svrx/Oz84Ry5ADcg5P3mPHr5GjDw/liAzQMEcOz/JfSq+MpA9P2raN0AdgTw/zdM1vm6KPj/KbjxAY/I9P4SMQL4Fej8/
/NdAQBhtPz8Lo0q+El5AP00QRUAN7UA/bxJUvp81QT8JEklAcW1CP8zVXL6u/0E/8NdMQO/oQz986GS+VrtCP9hcUEDEWUU/50VsvspnQz/Um1NA
3blGP27pcr4yBEQ/SJBWQAcDSD/Nzni+1o9EPxI2WUAkL0k/YfJ9vi4KRT+ViVtAYDhKP34ogb6+ckU/g4ddQGUZSz/Y84K+CMlFP58sX0CQzUs/
D1qEvqkMRj9YdmBAGlFMP2Nahb5OPUY/2mJhQDKhTD9h9IW+qlpGPxzxYUAXvEw/wCeGvntkRj+JIGJAKRhmP48klz/TsUM/rioWPw8UZj8FLZc/
aKdDP2dkFT+yB2Y/bkaXP+CHQz8gERM/8fJlP9twlz+CUkM/0DEPP6rVZT90rJc/+AVDP3rNCT+zr2U/Z/mXP3GgQj/L7wI/0IBlP+NXmD/QH0I/
hU31PsBIZT8cyJg/0oFBP6cK4j5LB2U/UkqZPyfEQD9MRMw+MrxkP8PemT9q5D8/vC60PiRnZD+rhZo/TOA+P+wImj7KB2Q/PT+bP561PT/oOHw+
2J1jP68LnD9YYjw/WntBPvUoYz8r65w/t+Q6P1mRBD6xqGI/y92dP0k7OT+Aiow9lRxiP5jjnj/tZDc/18jtOyWEYT+V/J8/7GA1PwAuXL3d3mA/
sSihPwsvMz/gXui9IyxgP8Rnoj+kzzA/EP4uvlZrXz+PuaM/iEMuPyhwZr7Tm14/xB2lP+aLKz9LvYy+8LxdP/eTpj9Aqig/RIijvvTNXD+eG6g/
aqAlP1wVt74tzls/FrSpP3xwIj/L5ca+DL1aP69cqz/gHB8/soDSvhCaWT+hFK0/N6gbP1h02b7GZFg/CNuuP08VGD9zWdu+7BxXP/KusD8bZxQ/
etbXvn3CVT9hj7I/rKAQP7Sczr5YVVQ/Qnu0PyPFDD+lbb+++9VSP2lxtj/m1wg/6RqqvhVFUT+ccLg/TNwEP4yJjr6Mo08/n3e6P53UAD94Ylm+
kPJNPyqFvD8Rifk+IDgJvn4zTD/xl74/eF/xPvIvM73YZ0o/ra7AP0oz6T6QB249RJFIPyzIwj93C+E+FC8vPpOxRj8/48Q/1e7YPnbLlj6jykQ/
wP7GP//j0D5j/No+U95CP50ZyT9d8cg+Ht4RP4buQD/mMss/Bh3BPo1IOD8n/T4/2UnNP6tsuT5ZemA/Fgw9P6hdzz/L5bE+OxWFPxwdOz+RbdE/
qI2qPtCFmj/vMTk/43jTPzdpoz6KY7A/Okw3PxB/1T/+fJw+0IfGP5RtNT+if9c/8cyVPjDN3D+DlzM/K3rZP2Ncjz7CDvM/jcsxP09u2z9VLok+
2JMEQDcLMD/HW90/bkWDPk95D0ALWC4/YELfPxpIez7WJRpAh7MsP+kh4T+UmHA+nIgkQD4fKz88+uI/039mPr6SLkDWnCk/QsvkP7AAXT7JNjhA
BS4oP+mU5j+xHFQ+rGhBQJHUJj8YV+g/TNRLPjodSkBRkiU/rhHqPwonRD6YSlJAJWkkP5HE6z8REz0+u+dZQNlaIz+mb+0/mpU2PnnsYEAdaSI/
zBLvPx2rMD4hUWdAd5UhP+Ot8D/QTys+Eg9tQD/hID/YQPI/fX8mPkYgckB4TSA/ocvzP/I0Ij4FgHZAw9ofPzVO9T8nah4+cCp6QEeJHz+SyPY/
IBgbPqEcfUCnWB8/vjr4P/s2GD54VH9A5UcfP8uk+T/9vRU+SmiAQFlVHz/LBvs/yKMTPv3HgECvfh8/32D8P3PeET71yIBA4cAfPz2z/T/jYxA+
LWuAQDcYID8v/v4/sykPPlJef0BOgCA/BSEAQBUlDj7HK31AMfQgP5u/AEBUSw0+FkF6QHVuIT8VWwFAsZEMPmGhdkBV6SE/svMBQHztCz4nUXJA
1V4iP7CJAkCWVAs+x1VtQPDIIj9PHQNAu70KPta1Z0DGISM/ya4DQI8gCj56eGFAvGMjP1I+BEBtdQk+1KVaQKaJIz8WzARAqrUIPgtHU0D5jiM/
MVgFQLzbBz4vZktA4m8jP7PiBUAX4wY+IQ5DQF4pIz+gawZAR8gFPlFKOkBGuSI/4/IGQOmIBD4DJzFAZh4iP1h4B0C+IwM+LLAnQHpYIT/F+wdA
oJgBPjryHUAdaCA/3HwIQK/Q/z3N+hNAwk4fPzf7CEANKfw959cJQKYOHj9adglANj/4PSAv/z+yqhw/tu0JQDAZ9D2mjuo/WSYbP61gCkDuve89
2OnVP3iFGT+PzgpAaTXrPX5cwT9BzBc/ozYLQHyI5j0rAa0/DP8VPyaYC0CewOE9FfKYP0QiFD9U8gtAXufcPcBHhT9EOhI/ZkQMQFYG2D2XMWQ/
RUsQP5aNDEDWJtM9lfM+P1ZZDj8qzQxAt1HOPRP5Gj9GaAw/cwINQEGPyT2OwvA+onsKP9UsDUAb58Q9EI+uPrGWCD/KSw1AQ2DAPaoTXz5rvAY/
5l4NQBEBvD0hjc89du8EP9ZlDUD3zrc9FjEHvCgyAz9iYA1Afs6zPRGq4r2YhgE/aE4NQEsDsD2ZsFK+Kd3/PuQvDUBocKw9uzaWvkPX/D7vBA1A
LhipPeFBv774/fk+xM0MQFv8pT0Cd+S+QFP3Pr6KDEANHqM9IOcCv4vY9D5bPAxA6n2gPVufEb/AjvI+NOMLQP8bnj1rYh6/UXbwPgGAC0A2+Js9
hTIpv1OP7j6NEwtAYBKaPdAWMr+T2ew+uZ4KQFZqmD0jHDm/k1TrPnYiCkDN/5Y9slI+v53/6T6/nwlAndKVPQ7OQb/k2eg+nBcJQNHilD3fpEO/
lOLnPhuLCEDcMJQ99fBDv9gY5z5L+wdA172TPYrPQr/5e+Y+O2kHQOqLkz2HYkC/cgvmPvPVBkA2npM9Vs48vw7H5T5yQgZAdviTPYQ5OL/zruU+
rK8FQC6flD3IyzK/r8PlPoMeBUBbl5U9lK8sv1IG5j7GjwRA5eaWPeUQJr9meOY+KgQEQMuUmD1AHB+/+BvnPkt8A0DxqJo9XfwXv5Pz5z6l+AJA
yCudPXPZEL9HAuk+k3kCQKMloD1d2Qm/jUvqPk//AUCGn6M9ISADvzHT6z7xiQFA+6KnPUqg+b4une0+axkBQGA5rD2NFu6+i63vPo+tAEBjbLE9
j93jviQI8j4NRgBAxkW3PUUh275+sPQ+6cT/PwfPvT1N/NO+mKn3PnME/z9YEcU9YH/OvsT1+j5oSf4/3hTNPVWxyr5tlv4+RpL9P+3g1T0IlMi+
90UBP1zd/D8CfN89rB7IvrVqAz/ZKPw/+OrpPaU6yb5iuAU/0nL7P+Ex9T1Bwcu+PC0IP0a5+j/vqQA+uIDPvtLGCj8t+vk/YSkHPmI51L4Sgg0/
hTP5PxMXDj7Fo9m+W1sQP1Nj+D/vcRU+9HDfvpJOEz+wh/c/4TcdPn1N5b42VxY/z572P8dlJT7d5Oq+iHAZPwin9T/o9y0+suXvvq+VHD/VnvQ/
4uk2PsUC9L7awR8/3ITzP3I2QD5y9va+XfAiP/VX8j9o10k+x4D4vtkcJj80F/E/uMVTPuZp+L5hQyk/6cHvP8P5XT7Ogva+jGAsP6ZX7j+Qa2g+
baXyvoNxLz8/2Ow/pBJzPka67L4OdDI/1UPrP8vlfT65uOS+mWY1P8qa6T93bYQ+maPavi5IOD/E3ec/mPOJPhqGzr5lGDs/qQ3mP+t/jz7FeMC+
V9c9P6Er5D/RDJU+xqKwvoSFQD8COeI/vZSaPoI6n762I0M/UDfgPyESoD6nfIy+47JFPzco3j88f6U+FlVxviM0SD+MDdw/O9aqPiQOSL6PqEo/
ROnZPxkRsD5ruB2+JhFNP2q91z+nKbU+IN/lvahuTz8hjNU/jRm6PpejkL2GwVE/llfTP0Tavj7o0PO81QlUP/0h0T9PZcM+Qm4gPEBHVj+C7c4/
I7THPt/6Qj3/eFg/QbzMP2fAyz7Iiqo93J1aP0WQyj8dhM8+oW3uPTq0XD96a8g/z/nSPqpCFj4Xul4/oU/GPwwc1j5uLjI+Iq1gP1E+xD8g5tg+
L9ZKPryKYj/rOMI/cFTbPuEmYD4GUGQ/l0DAP2Nk3T6ZIXI+8PllPzdWvj9AFN8+lHKAPlqFZz9merw/gGPgPqhShj4872g/d626PwVT4T7W0Yo+
wzRqP2/vuD+I5eE+KxiOPm9Taz8HQLc/2h/iPmpXkD4rSWw/s561P8wI4j4JzZE+eBRtP6YKtD+sqOE+KrySPou0bT/RgrI/JgnhPrRokz5sKW4/
2wWxP6k14D69EpQ+AnRuPyuSrz9/O98+e/aUPiiWbj/wJa4/5SjePn1Qlj6skm4/K7+sP+cM3T6GYJg+O21uP7dbqz/49ts+4GebPlUqbj9V+ak/
VfbaPlmmnz41z20/uZWoPw0a2j41U6U+rGFtP40upz9fcNk+NpmsPu3nbD+AwaU/QgbZPgGStT5maGw/VEykP1Hn2D6hSsA+helrP/DMoj82Hdk+
5MnMPodxaz9hQaE/aq/ZPl4S2z46Bms/4KefPzKj2j56JOs+xKxqP9v+nT9k+9s+vPv8Pn1paj8FRZw/R7jdPmlGCD/LP2o/XHmaP7DX3z5p4hI/
CjJqPyubmD/rVOI+PEQeP3lBaj8TqpY/DSnlPj5aKj87bmo/EqaUP2BL6D78Djc/YrdqP3iPkj/Pses+XUpEP/Uaaz/pZpA/9VDvPk/wUT/8lWs/
Wy2OP5Yc8z5t4V8/mCRsPxfkiz8ICPc+oPttPyzCbD+njIk/WAb7PtQbfD+GaW0/zyiHPw0L/z6nD4U/ABVuP4e6hD9BhQE/G/KLP6a+bj/4Q4I/
In0DP+mjkj9bYG8/x45/P5doBT/sEpk/8fNvPzWOej+7Qwc/DC2fP0FzcD/pinU/awsJP9fgpD9R2HA/lIlwP3O9Cj8PHao/aB1xP7iOaz97WAw/
69GuPyM9cT+KnmY/DdwNP1bwsj+TMnE/5rxhP3dIDz8BarY/UflwP0ftXD96nhA/TDG5P5mNcD+jMlg/m98RP7Q5uz9k7G8/VY9TP7cNEz/Cd7w/
ehNvPyQFTz8EKxQ/seG8P4UBbj9ElUo/DjoVPztvvD8ltmw/PEBGP4k9Fj+xGbs/AzJrP9wFQj8hOBc/ZNy4P8x2aT9J5T0/YCwYP060tT8zh2c/
CN05P4IcGT+Dn7E/8WZlPwDrNT+BCho/QZ6sP64aYz93DDI/zvcaP6uypj/9p2A/ND4uP3blGz8u4J8/OhVeP5l8Kj/60xw/USyYP2lpWz+rwyY/
V8MdPyeejz8ArFg/FA8jPw2zHj85P4Y/ruRVP1BaHz+Eoh8/ZTV4PywbUz/BoBs/1pAgPy96Yj8MV1A/v90XP/B8IT/sZ0s/jZ9NP6YMFD+QZSI/
OR4zP2f7Sj8EKRA/ekkjP/+/GT+jcEg/ty4MP7UnJD/o5f4+gQRGP/MZCD9R/yQ/UL3IPma7Qz9F5wM/gM8lP5dXkT7HmEE/SSf/PpyXJj8vETI+
MZ8/Pxo59j51Vyc/maGAPUfQPT/x/+w+Rw8oP21jR73RLDw/uXjjPte/KD+1qSO+wbQ6P22h2T4haik/rDWKvk1nOT8vec8+UA8qP5i0wb4UQzg/
KwDFPu6wKj9M+/e+LkY3P5E3uj7IUCs/lVkWv1VuNj+uIa8+3/ArP77DL7/9uDU/5cGjPmqTLD/8FEi/byM1P4AcmD6GOi0/Zyhfv+KqND96Now+
a+gtP8DcdL+KTDQ/hhWAPnGfLj90i4S/qwU0P/F/Zz60YS8/a9+Nv57TMz8veU4+NzEwP1xflr/XszM//SQ1PuMPMT+DAp6/5KMzP36SGz5i/zE/
EcOkv3GhMz+r0QE+MAEzP+Gdqr9VqjM/iuXPPa4WND9Zka+/mrwzP+ALnD3+QDU/6p2zv3LWMz86bVA9GIE2P07Gtr8u9jM//xbSPGfXNz/PDrm/
PBo0P5ELDDrDQzk/lny6vyxBND/t1Me8nsU6P/4Wu7+kaTQ/ggxJvf1bPD8w57q/Z5I0P0SAlr2PBT4/n/e5v2q6ND+nyse9lcA/PwtTuL/T4DQ/
LU/4vfuKQT9jBLa/+wQ1P6f8E75cYkM/IRazv2kmNT8gWyu+7UNFP9SSr7/WRDU/ATtCvq8sRz+Bhau/K2A1P9WVWL6kGUk/xvimv4B4NT9MZm6+
zgdLP4P2ob8mjjU/BNSBvjH0TD+yh5y/saE1P/srjL71204/xrOWv/KzNT83Opa+X7xQP/CAkL/txTU/b/6fviqTUj/284m/2tg1P+p4qb5mXlQ/
ARCDvyTuNT+6qrK+yBxWP6Gtd79oBzY/U5W7vkbNVz/rkWi/XCY2P+c6xL5Fb1k/lMtYv71MNj/Fncy+dgJbP3NXSL9SfDY/hMDUvraGXD9pMTe/
4LY2Pyum3L4D/F0/CVMlvxj+Nj/sUeS+kWJfPy21Er+LUzc/1sbrvmq6YD/0o/6+tLg3P/UH875oA2I/U0jWvuYuOD98GPq+Kz1jP4BPrL4mtzg/
vX0Av81nZD/VtIC+MlI5P8DZA790gmU/2vAmvo4AOj9oIQe/x4tmP695kr1Ewjo/w1UKvxyCZz/m47w8N5c7P7N3Db+LY2g/SeT2PeR+PD/ChxC/
2i1pP2QIYj6AeD0/NIYTv5jeaT/Fi6U+CYM+Px9zFr9Wc2o/VyjbPjudPz9YThm/A+pqP4/VCD+DxUA/VhccvwRBaz9ebiQ/EvpBP0rNHr8Hd2s/
ST9AP+Q4Qz88byG/P4trP2klXD+5f0Q///sjv4F9az9n+nc/FsxFPxdyJr9FTms/f8qJP1QbRz/dzyi/5f5qP+Jklz+oakg/mxMrv7yRaj9AtaQ/
HbdJP387Lb/7CWo/qKOxP5H9Sj+KRS+/tWtpP6oXvj+/Okw/pi8xv5i7aD93+ck/UmtNP8z3Mr/6/mc/VjHVP+uLTj/3mzS/wjtnP8+n3z8pmU8/
Hho2vwp4Zj+pRuk/x49QP1BwN7/nuWU/efnxP7JsUT/VnDi/TAdlPxCt+T8PLVI/HZ45v7plZD8CKABAR85SP7NyOr8F2mM/hukCQB5OUz9WGTu/
ZGhjP8wUBUDJqlM/FJE7v2AUYz8PpQZA9OJTPz7ZO7/K4GI/q5YHQMb1Uz9b8Tu/X89iP4TnB0D0n1k/E+bQP4fnHT/dcKDAQIxZPw7o0D9ayR0/
mkKgwBpRWT/q7dA/8G4dP5q3n8B47lg/bPfQP7LYHD8bz57AZ2RYPz0E0T9YBxw/AYidwBWzVz/uE9E/6PsaPzLhm8DT2lY/ACbRP563GT+T2ZnA
K9xVP/A50T/0Oxg/HnCXwBq4VD9BT9E/tYoWP8ejlMADcFM/dWXRP86lFD/Bc5HAowVSPxB80T+bjxI/W9+NwCB7UD+rktE/lUoQP2zmicAw004/
A6nRP3XZDT+/iYXA6BBNP/W+0T/qPgs/1MqAwJA3Sz971NE/7n0IP9RXd8CYSkk/t+nRP7mZBT9+X2zAgk1HP/P+0T/GlQI/27RgwMhDRT+jFNI/
hOv+PmtiVMClMEM/XSvSPx17+D7cdEfACBdBP+lD0j984vE+Gvo5wIH5Pj9IX9I/hCrrPgECLMAa2jw/pX7SPwFd5D7LnR3AP7o6P0yj0j9+hN0+
M+AOwNuaOD+dztI/sKvWPiS5/796fDY/CgLTP1Pdzz6iTOG/Vl80Pwk/0z8TJMk+XKLCv1hDMj8Eh9M/NIrCPnvio79dKDA/VtvTP5YZvD7zNIW/
aw4uP0c91D+727U+nYBNv1/1Kz/xrdQ/dNmvPt5SEb+Z3Sk/NS7VPyYaqj7FTKy+p8cnP62+1T9+pKQ+AuPhvXa0JT+xX9Y/AHyfPlJw4T1tpSM/
QRHXP1elmj6CzaU+VpwhPw3T1z+UI5Y+FMcHP0qbHz9ypNg/7PiRPvyyOj/CpB0/h4TZPyEmjj7PmGs/h7sbPwdy2j+gqoo+pjeNP4/iGT9Ya9s/
34SHPn6aoz/OHBg/oG7cP5uyhD5197g/Om0WP9Z53T/eMII+TFTNP7vWFD/8it4/Avh/Plq54D/9WxM/p5/fP3UffD4ZMvM/fP8RP0a14D8Wzng+
w2UCQHfDED9EyeE/+/h1PmvKCkDnqQ8/HNniP2CVcz5fzxJAZbQOP1/i4z9wmXE+wH0aQCrkDT+x4uQ/QfxvPp/eIUAmOg0/4dflP721bj4c+yhA
+rYMP/q/5j8Avm0+iNsvQN5aDD9Imec/mg1tPk2HNkChJQw/XWLoPzGdbD7fBD1A2RYMPxYa6T/NZmw+3VlDQNktDD+jv+k/g2RsPsyKSUCnaQw/
fFLqP7+QbD7cmk9AA8kMP17S6j9r5Ww+dItVQIBKDT9NP+s/vlxtPoRcW0CR7A0/kZnrP9zwbT50DWFAh60OP6zh6z8ynG4+DJ1mQJqLDz9MGOw/
g1lvPlYJbED2hBA/ST7sP4EjcD63T3FAv5cRP5xU7D/l9HA+G212QAnCEj9RXOw/hchxPipee0DlARQ/flbsP7iZcj6/D4BAblUVP0NE7D9hZHM+
hlaCQMO6Fj/FJuw/8yR0PjCBhEAAMBg/JP/rPxLYdD50jYZAK7MZP2zO6z9uenU+Y3mIQFhCGz+ales/0Qh2Pk5DikCh2xw/m1XrPzCAdj7h6YtA
EH0eP0IP6z+73XY+12uNQJQkID9Cw+o/vR53Pg/IjkAE0CE/O3LqP+lAdz6c/Y9AHn0jP7Qc6j9vQnc+ywuRQHQpJT8hw+k/8iF3PqfxkUB70iY/
2GXpP3Xedj52rpJAinUoPxoF6T9Ud3Y+6kGTQNkPKj8Uoeg/Sux1PlSsk0CInis/7DnoP1g9dT4+7pNAnx4tP8fP5z/PanQ+7geUQCCNLj/MYuc/
qnVzPrL5k0AP5y8/HfPmP6Ffcj7hw5NAeCkxP8+A5j/dKnE+wGaTQHZRMj/wC+Y/ytlvPmvikkBTXDM/kpTlPzdvbj4EN5JAiUc0P8ka5T8d7mw+
hGSRQM8QNT+hnuQ/OFlrPrBqkEAetjU/GiDkPw2zaT54SY9AyjU2Pyuf4z8J/mc+bgCOQH+ONj/GG+M/lTxmPr2OjEBIvzY/0ZXiP+ZwZD7B84pA
icc2PzYN4j/xnGI+sy6JQASnNj/sgeE/LcJgPiE/h0DXXTY/8/PgP6XhXj7AJIVAcOw1P1hj4D/J+1w+MN+CQIZTNT8y0N8/FRBbPjBugEAalDQ/
ojrfP4IdWT7contAe68zP8ii3j9tIlc+YxF2QDWnMj++CN4/shxVPjEncEAVfTE/n2zdP+8JUz6U42lAKDMwP4bO3D+951A+J0ZjQL3LLj+MLtw/
h7NOPmxOXEBeSS0/zYzbP+dqTD7x+1RAz64rP17p2j+2C0o+GU9NQBX/KT9TRNo/QZRHPi1KRUB1PSg/uJ3ZP28DRT668DxAbW0mP5D12D/LWEI+
REc0QLOSJD/SS9g/1pQ/PudSK0A9sSI/baDXPye5PD5YGSJAPM0gP0Tz1j9ryDk+zKAYQBbrHj8uRNY/WsY2PrHwDkBcDx0//ZLVP323Mz4REQVA
yT4bP3Pf1D94oTA+exX2Pyd+GT9KKdQ/64otPqnN4T870hc/K3DTP6p7Kj6UXs0/sj8WP7iz0j/3fCc+4t24PxvLFD+O89E/75gkPpdipD/TeBM/
QC/RP6HaIT7uBZA/9EwSP1lm0D+ZTR8+JMF3P0VLET9mmM8/zv0cPvEWUD83dxA/88TOP7z3Gj52PCk/1dMPP4rrzT+4Rxk+nl0DP8VjDz+3C80/
b/oXPudJvT49KQ8/EyXMPzgdFz5T82w+DyYPP0A3yz+CvRY+GnrKPaRbDz/lQco/segWPtFl37z5yg8/rkTJP7SrFz6l9RW+pXQQP1I/yD8SExk+
VS2Evt5YET+KMcc/rCsbPu9Tub53dxI/FBvGP9ACHj4gPOq+488TP637xD/jpCE+jlwLvzFhFT8W08M/sR0mPtZQH78aKhc/EqHCP2N3Kz7H6DC/
8igZP11lwT+7uTE+ohVAv6RbGz+qH8A/U+o4PkrLTL+xvx0/p8++PzUNQT5LAVe/MVIgP/10vT9fJEo+vLFev9MPIz9KD7w/ni9UPinZY7/i9CU/
IZ66P0osXz5Md2a/SP0oPxQhuT9DFWs+7o5mv5gkLD+zl7c/DeN3Ps0lZL8RZi8/igG2P+PFgj6VQ1+/pbwyPyRetD+bAYo+IvJXvw0jNj8UrbI/
mJ2RPqA+Tr/hkzk/++2wP9+RmT4rOkK/qAk9P4ogrz9w1aE+e/kzv+1+QD+HRK0/dl6qPv6UI79Y7kM/2VmrP4Misz5/JxG/x1JHP4lgqT/7Frw+
DJ75vl+nSj/BWKc/ZTHFPhdazb6a500/0EKlP4Fnzj4Jz52+WA9RPzAfoz8er9c+U51WvvQaVD+C7qA/5P3gPnbA2L1DB1c/j7GeP8JJ6j4+HBg7
oNFZP0RpnD8EifM+MMHpPfR3XD+3Fpo/j7L8PvZVaj66+F4/IruXP/LeAj+x+bA+/FJhP+FXlT+QUQc/L3XtPkyGYz9u7pI/pK0LP4wbFT/HkmU/
Z4CQPwLwDz+iajM/AHlnP38Pjj/GFRQ/pnFRP/I5aT9qnYs/QxwYPyH5bj/s1mo/2CuJP+4AHD875YU/hVFsP268hj+OwR8/ONmTP4+rbT/BUIQ/
YlwjP91BoT8K524/SOqBP/7PJj8AC64/DQZwP7gUfz9XGyo/gSC6P7cKcT9sZHo/3T0tP9JwxT8a93E/0sV1PyM3MD9g7c8/Ls1yP6E6cT8pBzM/
xIrZP7+Ocz8fxGw/Oq41PwdB4j9bPXQ/I2NoP9IsOD85C+o/Stp0PxUYZD+6gzo/QebwP3hmdT/o4l8/hbM8P+7S9j924nU/LMNbP/O8Pj/Q1fs/
fk52Pxm4Vz/ToEA/C/X/P3+qdj+UwFM/CWBCP9ucAUAf9nY/F9tPP5z7Qz8N1wJA0zB3P7YFTD8UdEU/L68DQOtZdz82Pkg/8slGP5osBECwcHc/
E4JEP4X9Rz9LVwRAeHR3P4POQD//Dkk/JjgEQLJkdz96ID0/dv5JP+PYA0D3QHc/yHQ5P7zLSj8XRANAKwl3PyDINT9Rdks/54QCQIK9dj8eFzI/
h/1LP4KmAUCKXnY/X14uP6FgTD9stABAKe11P5OaKj/fnkw/1nP/P6VqdT+JyCY/h7dMPwSD/T+R2HQ/JuUiP8OpTD8kp/s/vzh0P3vtHj+zdEw/
pu/5Py+Ncz/I3ho/wxdMPyBr+D/813I/irYWP5aSSz/XJ/c/RBtyP3FyEj895Uo/fTP2PxBZcT9tEA4/VhBKP76a9T9Fk3A/yI4JP+4UST8IafU/
i8tvPx/sBD9U9Ec/D6j1P1EDbz9mJwA/M7BGP/xe9j+6O24/z3/2PpZKRT/7kvc/nnVtP51q7D74xUM/v0f5P42xbD9CD+I+OyVCP39++z/a72s/
Ym7XPqZrQD9qNv4/mjBrP0OJzD7dnD4/yrUAQLFzaj/kYcE+vLw8P1yMAkDkuGk/8fq1Pk3POj8tmwRA7v9oP51Xqj642Dg/Td4GQIRIaD+Ge54+
QN02P/xQCUBfkmc/u2qSPjrhND/G7QtATN1mP7Mphj6y6DI/Aa4OQDIpZj9uenM+YPcwP0+KEUAHdmU/nlRaPqAQLz+wehRAysNkP4jsQD5kNy0/
AncXQIASZD8XTSc+hW4rPyl3GkBAYmM/UoENPp64KT+jch1AJLNiP2Eo5z3xFyg/eGAgQEsFYj9DIbM9Z44mP2U3I0DQWGE/5wV+PZYdJT/Z7SVA
y61gP8jEFT3VxiM/fHooQDEEYD/2mzY8dYsiP1XUKkDaW18/g7RovJBsIT+w8ixAd7ReP5iSIb1kayA/hc0uQJ8NXj9UM4S9QIkfP01dMEDTZl0/
okS3vbTHHj+ImjFAiL9cP1Pu6b2pKB4//H0yQCgXXD9NEQ6+/60dP0wBM0AcbVs/qeomvp1ZHT8NHzNAycBaPw9+P76WLR0/YNIyQJoRWj8Bx1e+
2ysdPwQXMkASX1k/icFvvk5WHT9W6TBAzKhYPyy1g74Orx0/UUYvQHzuVz9rX4++IDgeP4QrLUDmL1c/ed6avhbzHj9PlypA+mxWP40xpr4h4R8/
tognQM2lVT8pWLG+FwMhP3v/I0CU2lQ/JVK8vo9ZIj/r+x9AqgtUP4Ufx74+5CM/JH8bQJc5Uz9zwNG+HKIlP6CKFkAaZVI/VzXcvleRJz8SIBFA
H49RP81+5r5vryk/lkELQK24UD92nfC+mPkrPwvyBEDt4k8/15H6viFsLj+Xafw/IQ9PPzIuAr/DAjE/MxzuP5k+Tj+8/ga/iLgzPyYF3z+kck0/
oroLvymINj+jLs8/laxMP+NhEL8SbDk/2KO+P8LtSz9y9BS/dF48P5twrT9qN0s/OXIZv1ZZPz/9oZs/rIpKPwLbHb+TVkI/UEWJP37oST95LiK/
+U9FP7vPbD+2UUk/NGwmv3o/SD+MLkY//MZIP7STKr9QH0s/osIeP8pISD9YpC6/DepNP5BY7T5210c/X50yv76aUD8DHJw+OHNHP/l9Nr8YLVM/
sC8UPiQcRz9HRTq/Up1VP7Swhrww0kY/TvI9v1boVz9MRza+SJVGP/+DQb+xC1o/dcmtvl5lRj9J+US/jQVcP9MJAL9mQkY/GlFIvyTVXT/q2ii/
VCxGP1uKS795el8/zjBRvykjRj/3o06/KfZgP0PjeL8EJ0Y/55xRv4NJYj/W5I+/CzhGPzp0VL+2dmM/Rd2iv21WRj8OKVe/e4BkP2pGtb9pgkY/
p7pZvxhqZT/mC8e/XrxGP3soXL9sN2Y/zhnYv7cERz80cl6/1uxmP3Zc6L/kW0c/sJdgv+6OZz+zwPe/WMJHPwKZYr99Img/dhkDwJA4SD98dmS/
pKxoPwXQCcD4vkg/sDBmv5QyaT8b+w/A61VJP2LIZ78VuWk/D5IVwLz9ST+ZPmm/5ERqP7aMGsC9tko/oZRqv3/aaj+w4x7ALoFLPwTMa79Ofms/
SpAiwCpdTD+K5my/NjRsP2uMJcDCSk0/POZtv4f/bD+/0ifA+0lOP2jNbr8W420/n14pwLhaTz+Knm+/W+FuPw8sKsC5fFA/O1xwvy78bz8iOCrA
rK9RPz8Jcb/5NHE/DYEpwDHzUj+HqHG/poxyPwwGKMC6RlQ/Ez1yv40DdD9exyXAjKlVP9nJcr8/mXU/M8YiwNEaVz/BUXO/Nkx3P1IFH8ClmVg/
qddzv1saeT99iBrA9CRaP09edL/FAHs/DFUVwHW7Wz856HS/kvt8PxBxD8DRW10/u3d1vxwGfz+l4wjAqgRfP/kOdr+IjYA/KLUBwHe0YD/Qr3a/
opqBP2Te879/aWI/wFt3vxKngj9gOOO/DiJkP+kTeL9Zr4M/yI/Rv1fcZT8a2Xi/06+EP7P9vr+Ulmc/wat5v8KkhT9Jnau/2U5pP+WLer9hioY/
14uXvzwDaz8leXu/A12HPz3ogr/2sWw/yHJ8v1YZiD9Lplu/SVluP7t3fb9vvIg/Utswv2f3bz+Phn6/4kOJP2mzBb+SinE/iJ1/v8+tiT8K5LS+
QBFzP11dgL/++Ik/eGo9vvuJdD8B7oC/7CSKP85AlrxV83U/iH+Bv8cxij86CRU+/Et3P7kQgr9xIIo/JHycPteSeD9UoIK/qfKJP/X56z7lxnk/
ES2DvxOriT8fPBw/Med6P6C1g78KTYk/hbxAP+Lyez+5OIS/g9yIPyhCYz9N6Xw/HbWEv/RdiD/oyYE/38l9P50phb9S1oc/3L2QPwaUfj8alYW/
wUqHPw5knj9DR38/jPaFv3LAhj+4pao/QON/PwhNhr9xPIY/sW61P9wzgD+6l4a/h8OFP1ytvj8waoA/5dWGvxpahT9SU8Y/gZSAP+oGh7/oA4U/
MVTMP8OygD9KKoe/BcSEP+Sl0D/yxIA/rD+Hv9ichD9/QNM/A8uAP9NGh7+oj4Q/QR/UPw==
";
}

}
