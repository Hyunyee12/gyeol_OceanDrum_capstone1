// OceanDrum - 방식 2 (입자 버전용 v2: 현재 프레임·세기를 읽기 전용으로 내보냄, 동작은 v1과 같음): FLIP 캐시에서 뽑은 높이·포말 맵으로 Unity 안의 실제 3D 메시를 변형한다
// ※ Blender 쪽에서 작성했고 Unity에서 컴파일·실행해 보지 못한 코드다. (README_3D.md 의 "검증 여부" 참고)
//
// 재료 (Assets/StreamingAssets/OceanDrum3D/)
//   L1_height_f16.bytes, L2_height_f16.bytes, L3_height_f16.bytes   프레임 x 360 x 640, float16, 잔잔한 수면 기준 높이(m), 0행 = 화면 아래
//   L1_foam_rg8.bytes,   L2_foam_rg8.bytes,   L3_foam_rg8.bytes     프레임 x 360 x 640 x 2, uint8 (R 진한 포말, G 포말 막·거품 섞인 물)
//   L1_meta.json ...                                                  크기·프레임 수
// 세 단계는 같은 시뮬레이션 시각에서 잘라 왔기 때문에 같은 프레임 번호 = 같은 파도 위치다. 그래서 높이를 섞어도 파도 줄이 두 겹이 되지 않는다.
//
// 하는 일
//  - 시작할 때 세 단계 데이터를 Texture2DArray 로 GPU 에 올린다 (높이 RHalf, 포말 RG16).
//  - 가로 32 m x 세로 18 m 격자 메시를 만들고, 셰이더(OceanDrum/HeightmapWave)가 정점을 위로 밀어 올린다.
//  - level(0~2)에 따라 L1/L2/L3 높이·포말을 섞는다. heightScale, foamGain 으로 추가로 키우거나 줄일 수 있다.
//  - 프레임 사이도 섞어서(시간 보간) 24fps 보다 부드럽게 재생한다.
// 외부 연결: OceanDrumAudioInput 대신 쓸 수 있도록 SetBaseLevel(float) / Pulse(float, float) 를 OceanDrumWaveDirector 와 같은 이름으로 둔다.
using System.IO;
using UnityEngine;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class OceanDrumHeightmapWave : MonoBehaviour
{
    [Header("Data (StreamingAssets 기준 폴더)")]
    public string dataFolder = "OceanDrum3D";
    public string[] levelNames = { "L1", "L2", "L3" };
    public int width = 640, height = 360;
    public float fps = 24f;
    public bool pingPong = true;                 // 테스트 데이터(3초)는 루프가 아니라서 앞뒤로 왕복 재생한다. 30초 루프 데이터면 끈다.
    [Min(0f)] public float loopBlendSeconds;

    [Header("Mesh")]
    public Vector2 sizeMeters = new Vector2(32f, 18f);
    public int gridX = 320, gridY = 180;         // 정점 수 (지도 640x360 의 절반 해상도). 성능이 남으면 640x360 까지
    public Material material;                    // OceanDrum/HeightmapWave

    [Header("Response")]
    [Range(0f, 2f)] public float level = 0f;     // 0 = L1, 1 = L2, 2 = L3 (중간 값 = 보간)
    public float attackSeconds = 0.8f;           // 목표 세기로 올라가는 시간
    public float releaseSecondsPerLevel = 4f;    // 한 단계 내려가는 시간
    public float heightScale = 1f;               // 전체 파고 추가 배율 (임펄스 때 잠깐 키움)
    public float pulseHeightBoost = 0.35f;       // 임펄스 때 파고 +35%
    public float pulseFoamBoost = 0.5f;          // 임펄스 때 포말 +50%
    public float pulseDecaySeconds = 1.2f;

    public float TargetLevel { get; private set; }
    // 입자(OceanDrumWhitewater)가 같은 프레임·세기를 따라가도록 읽기 전용으로 내보낸다
    public int Frames => frames;
    public int CurrentFrame { get; private set; }
    public float CurrentFrameT { get; private set; }
    public int LoopTailFrame { get; private set; }
    public float LoopTailWeight { get; private set; }
    public float CurrentHeightScale { get; private set; } = 1f;
    public float CurrentFoamGain { get; private set; } = 1f;
    public Texture2DArray HeightArray => hTex;
    public Texture2DArray FoamArray => fTex;
    public int MapsPerSlice { get; private set; } = 1;
    public bool IsBakedLoop { get; private set; }
    Texture2DArray hTex, fTex; int frames; float t, pulse; float pulseHold; float pulseBack = -1f;
    static readonly int _H = Shader.PropertyToID("_HeightArr"), _F = Shader.PropertyToID("_FoamArr"), _Frames = Shader.PropertyToID("_Frames"),
        _FrameA = Shader.PropertyToID("_FrameA"), _FrameT = Shader.PropertyToID("_FrameT"), _Level = Shader.PropertyToID("_Level"),
        _HScale = Shader.PropertyToID("_HeightScale"), _FoamGain = Shader.PropertyToID("_FoamGain"), _Texel = Shader.PropertyToID("_TexelMeters");
    static readonly int LoopBlend = Shader.PropertyToID("_LoopBlend");
    [System.Serializable] class MapMetadata { public int width, height; public float fps; public bool loop; }

    void Start()
    {
        string metadataPath = Path.Combine(Application.streamingAssetsPath, dataFolder, levelNames[0] + "_meta.json");
        if (File.Exists(metadataPath))
        {
            var metadata = JsonUtility.FromJson<MapMetadata>(File.ReadAllText(metadataPath));
            if (metadata.width > 0 && metadata.height > 0) { width = metadata.width; height = metadata.height; }
            if (metadata.fps > 0f) fps = metadata.fps;
            IsBakedLoop = metadata.loop;
            if (IsBakedLoop) pingPong = false;
        }
        frames = -1;
        hTex = LoadArray("_height_f16.bytes", TextureFormat.RHalf, 2);
        fTex = LoadArray("_foam_rg8.bytes", TextureFormat.RG16, 2);
        if (hTex == null || fTex == null) { enabled = false; return; }
        GetComponent<MeshFilter>().sharedMesh = BuildGrid();
        GetComponent<MeshRenderer>().sharedMaterial = material;
        material.SetTexture(_H, hTex); material.SetTexture(_F, fTex); material.SetFloat(_Frames, frames);
        material.SetFloat("_MapsPerSlice", MapsPerSlice);
        material.SetFloat("_WrapFrames", IsBakedLoop ? 1f : 0f);
        material.SetVector(_Texel, new Vector4(sizeMeters.x / width, sizeMeters.y / height, 1f / width, 1f / height));
        TargetLevel = level;
        ReadInputs(0f);
    }

    // 단계 3개를 한 배열에 이어 붙인다: 슬라이스 = 단계 * frames + 프레임
    Texture2DArray LoadArray(string suffix, TextureFormat fmt, int bytesPerPixel)
    {
        var raws = new byte[levelNames.Length][];
        for (int i = 0; i < levelNames.Length; i++)
        {
            string p = Path.Combine(Application.streamingAssetsPath, dataFolder, levelNames[i] + suffix);
            if (!File.Exists(p)) { Debug.LogError("OceanDrumHeightmapWave: 파일 없음 " + p); return null; }
            raws[i] = File.ReadAllBytes(p);
        }
        int slice = width * height * bytesPerPixel, n = raws[0].Length / slice;
        if (n == 0 || (frames >= 0 && frames != n) || System.Array.Exists(raws, raw => raw.Length != n * slice))
        {
            Debug.LogError("OceanDrumHeightmapWave: Inconsistent frame data for " + suffix, this);
            return null;
        }
        frames = n;
        int mapCount = n * levelNames.Length;
        MapsPerSlice = Mathf.CeilToInt(mapCount / 2048f);
        var arr = new Texture2DArray(width * MapsPerSlice, height, Mathf.CeilToInt((float)mapCount / MapsPerSlice), fmt, false, true);
        arr.wrapMode = TextureWrapMode.Clamp; arr.filterMode = FilterMode.Bilinear;
        if (MapsPerSlice == 1)
        {
            for (int i = 0; i < levelNames.Length; i++)
                for (int f = 0; f < n; f++)
                    arr.SetPixelData(raws[i], 0, i * n + f, f * slice);
        }
        else
        {
            // D3D texture arrays are limited to 2048 slices. Tile maps within each layer.
            int rowBytes = width * bytesPerPixel;
            var packed = new byte[slice * MapsPerSlice];
            for (int layer = 0; layer < arr.depth; layer++)
            {
                for (int tile = 0; tile < MapsPerSlice; tile++)
                {
                    int map = Mathf.Min(layer * MapsPerSlice + tile, mapCount - 1);
                    for (int row = 0; row < height; row++)
                        System.Buffer.BlockCopy(raws[map / n], (map % n) * slice + row * rowBytes,
                            packed, (row * MapsPerSlice + tile) * rowBytes, rowBytes);
                }
                arr.SetPixelData(packed, 0, layer);
            }
        }
        arr.Apply(false, true);    // GPU 로 올리고 CPU 사본은 버린다
        return arr;
    }

    Mesh BuildGrid()
    {
        var m = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        var v = new Vector3[(gridX + 1) * (gridY + 1)]; var uv = new Vector2[v.Length]; var tri = new int[gridX * gridY * 6];
        for (int y = 0, k = 0; y <= gridY; y++)
            for (int x = 0; x <= gridX; x++, k++)
            {
                float u = (float)x / gridX, w = (float)y / gridY;
                v[k] = new Vector3((u - 0.5f) * sizeMeters.x, 0f, (w - 0.5f) * sizeMeters.y);   // XZ 평면, +Z = 화면 위 = 파도 진행 방향
                uv[k] = new Vector2(u, w);
            }
        for (int y = 0, i = 0; y < gridY; y++)
            for (int x = 0; x < gridX; x++)
            {
                int a = y * (gridX + 1) + x, b = a + 1, c = a + gridX + 1, d = c + 1;
                tri[i++] = a; tri[i++] = c; tri[i++] = b; tri[i++] = b; tri[i++] = c; tri[i++] = d;
            }
        m.vertices = v; m.uv = uv; m.triangles = tri;
        m.bounds = new Bounds(Vector3.zero, new Vector3(sizeMeters.x, 8f, sizeMeters.y));     // 정점이 셰이더에서 올라가므로 넉넉하게
        return m;
    }

    public void SetBaseLevel(float lv)
    {
        lv = Mathf.Clamp(lv, 0f, 2f);
        if (pulseBack >= 0f) { pulseBack = lv; TargetLevel = Mathf.Max(TargetLevel, lv); } else TargetLevel = lv;
    }

    public void Pulse(float lv = 2f, float holdSeconds = 2f)
    {
        pulse = 1f; if (pulseBack < 0f) pulseBack = TargetLevel;
        TargetLevel = Mathf.Max(TargetLevel, Mathf.Clamp(lv, 0f, 2f)); pulseHold = holdSeconds;
    }

    [Header("3 microphones / tilt - normalized inputs")]
    public bool useMics = true;
    public bool driveLevel = true;
    [Range(0,1)] public float mic1, mic2, mic3;
    [Range(0,1)] public float tilt;
    [Range(0,1)] public float noiseGate = 0.04f;
    [Range(0,1)] public float focus = 0.93f;
    public Vector2 point1 = new Vector2(0.5f, 0.8f), point2 = new Vector2(0.35f, 0.35f),
                   point3 = new Vector2(0.65f, 0.35f);
    public Vector2 spread = new Vector2(0.14f, 0.25f);
    [Range(0.3f,2)] public float flatSpeed = 0.8f, tiltedSpeed = 1.35f;
    public float Speed { get; private set; } = 1;
    Vector3 levels, localMix = Vector3.one, lastActiveMix = Vector3.one;
    public Vector4 LocalMix => new Vector4(localMix.x, localMix.y, localMix.z, 0f);
    public Vector4 Pair12 => new Vector4(point1.x,point1.y,point2.x,point2.y);
    public Vector4 Point3 => new Vector4(point3.x, point3.y, 0f, 0f);
    public Vector4 Radius => new Vector4(Mathf.Max(.03f,spread.x),Mathf.Max(.03f,spread.y),0,0);

    // Call on the main thread with the top, bottom-left and bottom-right envelopes.
    public void SetInputs(float top, float bottomLeft, float bottomRight, float tilt01)
    {
        useMics = true;
        mic1 = Clean(top);
        mic2 = Clean(bottomLeft);
        mic3 = Clean(bottomRight);
        tilt = Clean(tilt01);
    }
    static float Clean(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0 : Mathf.Clamp01(v);
    float Gate(float v) => Mathf.InverseLerp(Mathf.Min(noiseGate,.99f),1f,Clean(v));

    void ReadInputs(float dt)
    {
        var input = new Vector3(Gate(mic1), Gate(mic2), Gate(mic3));
        levels = Vector3.Lerp(levels,input,1f-Mathf.Exp(-dt/.14f));
        float peak = Mathf.Max(Mathf.Max(levels.x, levels.y), levels.z);
        if (useMics && driveLevel) SetBaseLevel(2f*peak);
        float speed = useMics ? Mathf.Lerp(flatSpeed,tiltedSpeed,Clean(tilt)) : 1f;
        Speed = Mathf.Lerp(Speed,speed,1f-Mathf.Exp(-dt/.32f));
        // Keep the previous direction during the release tail.
        if (!useMics) localMix = Vector3.one;
        else if (peak > .01f)
            localMix = Vector3.one - focus * (peak * Vector3.one - levels) / Mathf.Max(.08f,peak*1.025f);
        if (useMics && peak < .08f && level > .16f) localMix = lastActiveMix;
        if (useMics && peak >= .08f) lastActiveMix = localMix;
        material.SetVector("_MicMix",LocalMix);
        material.SetVector("_Mic12",Pair12);
        material.SetVector("_Mic3",Point3);
        material.SetVector("_Radius",Radius);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        ReadInputs(dt);
        if (pulseBack >= 0f) { pulseHold -= dt; if (pulseHold <= 0f) { TargetLevel = Mathf.Min(TargetLevel, pulseBack); pulseBack = -1f; } }
        if (TargetLevel > level) level = Mathf.MoveTowards(level, TargetLevel, dt * 2f / Mathf.Max(attackSeconds, 0.05f));
        else level = Mathf.MoveTowards(level, TargetLevel, dt / Mathf.Max(releaseSecondsPerLevel, 0.05f));
        pulse = Mathf.MoveTowards(pulse, 0f, dt / Mathf.Max(pulseDecaySeconds, 0.05f));

        t += dt * fps * Speed;
        float span = frames - 1, ft;
        float tailTime = 0f;
        LoopTailWeight = 0f;
        if (pingPong) { float c = Mathf.Repeat(t, 2f * span); ft = c <= span ? c : 2f * span - c; }
        else
        {
            int overlap = IsBakedLoop ? 0 : Mathf.Clamp(Mathf.RoundToInt(loopBlendSeconds * fps), 0, frames / 2);
            int period = frames - overlap;
            t = Mathf.Repeat(t, period);
            ft = t;
            if (ft < overlap)
            {
                tailTime = period + ft;
                LoopTailWeight = Mathf.SmoothStep(1f, 0f, ft / overlap);
            }
        }
        LoopTailFrame = Mathf.FloorToInt(tailTime);
        material.SetVector(LoopBlend, new Vector4(LoopTailFrame, tailTime - LoopTailFrame, LoopTailWeight, 0f));
        int fa = Mathf.Min(Mathf.FloorToInt(ft), frames - 1);
        CurrentFrame = fa; CurrentFrameT = ft - fa; CurrentHeightScale = heightScale * (1f + pulseHeightBoost * pulse); CurrentFoamGain = 1f + pulseFoamBoost * pulse;
        material.SetFloat(_FrameA, fa); material.SetFloat(_FrameT, ft - fa);
        material.SetFloat(_Level, level);
        material.SetFloat(_HScale, CurrentHeightScale);
        material.SetFloat(_FoamGain, CurrentFoamGain);
    }

    void OnDestroy() { if (hTex) Destroy(hTex); if (fTex) Destroy(fTex); }
}
