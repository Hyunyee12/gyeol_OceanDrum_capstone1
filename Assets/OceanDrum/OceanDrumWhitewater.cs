// OceanDrum - FLIP 포말·거품·물보라를 실제 3D 입자로 그린다 (OceanDrumHeightmapWave 와 같이 쓴다)
// 데이터 (Assets/StreamingAssets/OceanDrum3D/): L2_ww_f16.bytes / L2_ww_counts.bytes, L3_ww_f16.bytes / L3_ww_counts.bytes
//   Blender FLIP 캐시에서 프레임마다 뽑은 입자 위치 (od3_ww_extract.py). Level 1 은 포말이 거의 없어서 데이터를 만들지 않았다.
// 바다(OceanDrumHeightmapWave)의 현재 프레임·세기를 그대로 따라간다:
//   세기 0→1 사이에서는 Level 2 입자가 점점 진해지고, 1→2 에서는 Level 2 가 빠지면서 Level 3 입자가 들어온다.
// 그리기: GPU 버퍼에 모든 프레임의 입자를 올려 두고, 카메라 CommandBuffer 로 DrawProcedural (입자당 사각형 1개).
// ※ Unity 2022.3 배치 모드에서 렌더까지 확인했다 (README_particles.md). Play 모드 실시간 재생은 아직 확인 전.
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

public class OceanDrumWhitewater : MonoBehaviour
{
    public OceanDrumHeightmapWave wave;
    public Material material;                          // OceanDrum/Whitewater 셰이더로 만든 Material 에셋 (Project 창에서 Create > Material). 코드에서 new Material 로 만들면 색이 어둡게 나오는 것을 확인함
    public Camera[] cameras;                           // 비워 두면 Camera.main
    public string dataFolder = "OceanDrum3D";
    public string[] levelNames = { "", "L2", "L3" };  // 세기 0/1/2 에 해당하는 입자 데이터 (Level 1 은 없음)
    [Range(0f, 3f)] public float opacity = 1f;         // 전체 진하기 (임펄스 때 wave 의 포말 배율이 곱해진다)

    class Level { public ComputeBuffer buf; public int[] start, nf, nb, ns; public int frames; public float density = 1f; }
    [System.Serializable] class WhitewaterMetadata { public float density_comp; }
    readonly Level[] levels = new Level[3];
    readonly Dictionary<Camera, CommandBuffer> cbs = new Dictionary<Camera, CommandBuffer>();
    MaterialPropertyBlock mpb;

    void Start()
    {
        mpb = new MaterialPropertyBlock();
        for (int i = 0; i < levelNames.Length && i < 3; i++) if (!string.IsNullOrEmpty(levelNames[i])) levels[i] = Load(levelNames[i]);
        if (GraphicsSettings.currentRenderPipeline != null) return;
        if (cameras == null || cameras.Length == 0) cameras = new[] { Camera.main };
        foreach (var cam in cameras) if (cam != null) { var cb = new CommandBuffer { name = "OceanDrum whitewater" }; cam.AddCommandBuffer(CameraEvent.AfterForwardAlpha, cb); cbs[cam] = cb; }
    }

    Level Load(string name)
    {
        string dir = Path.Combine(Application.streamingAssetsPath, dataFolder);
        string pc = Path.Combine(dir, name + "_ww_counts.bytes"), pp = Path.Combine(dir, name + "_ww_f16.bytes");
        if (!File.Exists(pc) || !File.Exists(pp)) { Debug.LogWarning("OceanDrumWhitewater: 데이터 없음 " + name); return null; }
        var cnt = File.ReadAllBytes(pc); int frames = cnt.Length / 12;
        var L = new Level { frames = frames, start = new int[frames], nf = new int[frames], nb = new int[frames], ns = new int[frames] };
        int total = 0;
        for (int f = 0; f < frames; f++)
        {
            L.start[f] = total; L.nf[f] = System.BitConverter.ToInt32(cnt, f * 12); L.nb[f] = System.BitConverter.ToInt32(cnt, f * 12 + 4); L.ns[f] = System.BitConverter.ToInt32(cnt, f * 12 + 8);
            total += L.nf[f] + L.nb[f] + L.ns[f];
        }
        var raw = File.ReadAllBytes(pp); var pos = new Vector3[total];
        for (int i = 0; i < total; i++)
            pos[i] = new Vector3(Mathf.HalfToFloat(System.BitConverter.ToUInt16(raw, i * 6)), Mathf.HalfToFloat(System.BitConverter.ToUInt16(raw, i * 6 + 2)), Mathf.HalfToFloat(System.BitConverter.ToUInt16(raw, i * 6 + 4)));
        L.buf = new ComputeBuffer(Mathf.Max(total, 1), 12); L.buf.SetData(pos);
        string metadataPath = Path.Combine(dir, name + "_ww_meta.json");
        if (File.Exists(metadataPath))
        {
            var metadata = JsonUtility.FromJson<WhitewaterMetadata>(File.ReadAllText(metadataPath));
            if (metadata.density_comp > 0f) L.density = metadata.density_comp;
        }
        return L;
    }

    void LateUpdate()
    {
        if (!wave || !wave.HeightArray) return;
        foreach (var kv in cbs)
        {
            kv.Value.Clear();
            DrawWave(kv.Value);
        }
    }

    // 외부(테스트 러너)에서 프레임·세기를 직접 줄 때도 쓴다
    public void Record(int frame, float level, float heightScale, float foamGain)
    {
        foreach (var kv in cbs)
        {
            var cb = kv.Value; cb.Clear();
            Draw(cb, frame, level, heightScale, foamGain);
        }
    }

    internal void DrawCamera(CommandBuffer cmd, Camera camera)
    {
        if (!isActiveAndEnabled || !wave || !wave.isActiveAndEnabled || !material ||
            !wave.HeightArray || mpb == null) return;
        if (cameras != null && cameras.Length > 0 ? System.Array.IndexOf(cameras, camera) < 0 : camera != Camera.main)
            return;
        DrawWave(cmd, camera);
    }

    void DrawWave(CommandBuffer cb, Camera camera = null)
    {
        float tailWeight = wave.LoopTailWeight;
        if (tailWeight > 0f)
            Draw(cb, wave.LoopTailFrame, wave.level, wave.CurrentHeightScale, wave.CurrentFoamGain * tailWeight, camera);
        Draw(cb, wave.CurrentFrame, wave.level, wave.CurrentHeightScale, wave.CurrentFoamGain * (1f - tailWeight), camera);
    }

    void Draw(CommandBuffer cb, int frame, float level, float heightScale, float foamGain, Camera camera = null)
    {
        for (int i = 0; i < 3; i++)
        {
                var L = levels[i]; if (L == null) continue;
                if (level <= i - 1f) continue;
                float w = opacity * foamGain * L.density; if (w <= 0.001f) continue;
                int f = Mathf.Clamp(frame, 0, L.frames - 1); int n = L.nf[f] + L.nb[f] + L.ns[f]; if (n == 0) continue;
                mpb.Clear();
                mpb.SetBuffer("_Pos", L.buf); mpb.SetInt("_Base", L.start[f]); mpb.SetInt("_NFoam", L.nf[f]); mpb.SetInt("_NBubble", L.nb[f]); mpb.SetInt("_NSpray", L.ns[f]);
                mpb.SetFloat("_Level", level);
                mpb.SetFloat("_SourceLevel", i);
                mpb.SetVector("_MicMix", wave.LocalMix);
                mpb.SetVector("_Mic12", wave.Pair12);
                mpb.SetVector("_Mic3", wave.Point3);
                mpb.SetVector("_Radius", wave.Radius);
                mpb.SetFloat("_Weight", w); mpb.SetFloat("_HeightScale", heightScale);
                mpb.SetFloat("_Slice", i * wave.Frames + f);                             // this level's own height slice, same frame
                mpb.SetFloat("_MapsPerSlice", wave.MapsPerSlice);
                mpb.SetFloat("_MapTexelX", 1f / wave.width);
                mpb.SetTexture("_HeightArr", wave.HeightArray); mpb.SetMatrix("_SeaToWorld", wave.transform.localToWorldMatrix);
                if (camera)
                {
                    mpb.SetFloat("_ExplicitCamera", 1f);
                    mpb.SetMatrix("_ParticleView", camera.worldToCameraMatrix);
                    mpb.SetMatrix("_ParticleProjection", GL.GetGPUProjectionMatrix(camera.projectionMatrix, true));
                }
                cb.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, n * 6, 1, mpb);
        }
    }

    void OnDestroy()
    {
        foreach (var kv in cbs) if (kv.Key != null) kv.Key.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, kv.Value);
        foreach (var L in levels) if (L != null && L.buf != null) L.buf.Release();
    }
}
