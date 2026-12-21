// OceanDrum - 물 표면 (120초 루프 · 넓은 바다 버전)
// 클래스 이름과 level / SetBaseLevel / Pulse 는 예전과 같다. 데이터(StreamingAssets/OceanDrumLoop30 의 30초 파일)도 그대로 쓴다.
//
// 바뀐 점
//  1) 30초 데이터를 파도 2~4개 묶음(세트)으로 나눠 120초 순서로 재생한다. 세트마다 좌우 반전·옆 이동·부서지는 위치·휘어짐·크기가 다르다.
//  2) 바다를 수평선까지 넓히고(데이터 바깥은 셰이더가 이어 그림) 밤하늘 배경을 자동으로 넣는다.
//  3) 단계마다 텍스처 배열을 따로 만든다. 720 x 3 = 2160 장은 DX11 한도(2048장)를 넘어서 한 배열에 못 넣는다.
using System.IO;
using UnityEngine;

namespace ResonanceHorizon
{

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class OceanDrumHeightmapWave : MonoBehaviour
{
    [Header("Data (StreamingAssets 기준 폴더)")]
    public string dataFolder = "OceanDrumLoop30";
    public string[] levelNames = { "L1", "L2", "L3" };
    public int width = 320, height = 180;        // 시작할 때 L1_meta.json 을 읽어 자동으로 맞춘다
    public float fps = 24f;

    [Header("Sea")]
    public Material material;                    // 셰이더 OceanDrum/HeightmapWaveLit
    public bool wideSea = true;                  // 끄면 예전처럼 32 x 18 m 만
    public bool nightSky = true;                 // 카메라 배경을 하늘로
    public enum SkyStyle { NavyNight, BlackNight, BeforeSunrise, SoftSunset, PinkDawn, ClearDay }   // 남색 밤, 검은 밤, 해 뜨기 전, 은은한 노을, 분홍 새벽, 맑은 낮
    public SkyStyle skyStyle = SkyStyle.SoftSunset;                     // Play 중에 바꿔도 바로 적용된다
    public bool forceVSync = true;               // 프로젝터 주사율에 맞춰 그려서 화면 끊김을 줄인다

    public enum SkyClock { Fixed, RealTime, FastDay }                  // 고정(Sky Style), 실제 시각, 빠른 하루
    public SkyClock skyClock = SkyClock.RealTime;
    public float fastDayMinutes = 10f;           // FastDay: 하루가 지나가는 데 걸리는 시간(분)
    [Range(-1f, 24f)] public float testHour = -1f;                     // 시험용: 0~24 를 넣으면 그 시각의 하늘. -1 = 안 씀
    public float SkyHour { get; private set; }

    [Header("Loop")]
    public bool variedLoop = true;               // 끄면 예전처럼 30초 반복
    [Range(0f, 0.15f)] public float tempoVariation = 0.09f;   // 파도 간격을 조금씩 빠르고 느리게 (0 = 항상 3.75초 간격)

    [Header("Wave shape")]
    public float seaScale = 1.35f;               // 바다 전체 크기
    public float breakShift = -5.5f;             // 부서지는 위치 m. 작을수록 먼바다(화면 왼쪽)에서부터 부서진다
    public float steepness = 1.25f;              // 파고 추가 배율
    [Range(0f, 1.5f)] public float lean = 0.09f;  // 물마루가 앞으로 기우는 정도
    public float sprayHeight = 1.4f;             // 물보라가 튀는 높이
    [Range(0f, 1.2f)] public float heightVariety = 0.9f;               // 파도마다 높이 차이. 0 = 비슷비슷, 클수록 큰 파도와 작은 파도가 섞인다
    public float offshoreSwell = 0.3f;           // 먼바다 너울을 키우는 정도

    [Header("Response")]
    [Range(0f, 2f)] public float level = 0f;     // 0 = L1, 1 = L2, 2 = L3 (중간 값 = 보간)
    public float attackSeconds = 0.35f;
    public float releaseSecondsPerLevel = 1.5f;
    public float heightScale = 1f;
    public float pulseHeightBoost = 0.35f;
    public float pulseFoamBoost = 0.5f;
    public float pulseDecaySeconds = 1.2f;

    [Header("One crest - v3.2, 30 s data only")]
    public bool accentEnabled = true;
    [Range(0f, 0.25f)] public float accentGain = 0.18f;
    [Range(1.25f, 2f)] public float accentThreshold = 1.60f;
    public bool driftTempo = true; // 120초 정시 반복이 필요하면 끈다.
    [Header("Incoming FLIP crests")]
    public bool incomingWaves = true;
    public bool IncomingActive { get; private set; }
    readonly Vector4[] crestLevels = new Vector4[32];
    float peak, peakHold;
    bool previousIncoming;
    public bool DrawLayer(int id)
    {
        if (!IncomingActive) return true;
        for (int i=0;i<32;i++)
            if (id == 1 ? crestLevels[i].x > 0.001f : crestLevels[i].x > 1.001f) return true;
        return false;
    }
    void UpdateCrests(float dt)
    {
        IncomingActive = incomingWaves && variedLoop && frames == 720 && Mathf.Abs(fps - 24f) < 0.01f;
        float drive = Mathf.Clamp(TargetLevel,0f,2f);
        if (IncomingActive && !previousIncoming)
        {
            for (int i=0;i<32;i++) crestLevels[i]=Vector4.zero;
            peak=peakHold=0f;
        }
        previousIncoming=IncomingActive;
        if (IncomingActive)
        {
            if (drive>=peak) { peak=drive; peakHold=0.32f; }
            else if (peakHold>0f) peakHold-=dt;
            else peak=Mathf.Max(drive,peak-dt*1.15f);
            for (int i=0;i<32;i++)
            {
                float ageSec=Mathf.Repeat(SeaTime-(2f+i*3.75f)+60f,120f)-60f;
                float a=crestLevels[i].x;
                // The foremost incoming crest accepts input. Older crests keep travelling.
                if (ageSec >= -1.05f && ageSec < 2.70f)
                {
                    float rate = peak>a ? 2.05f : 0.68f;
                    a=Mathf.MoveTowards(a,peak,rate*dt);
                }
                else if (ageSec>=2.70f && ageSec<6.5f)
                    a=Mathf.Max(0f,a-dt*(ageSec<4.7f?0.10f:1.25f));
                else a=0f;
                crestLevels[i]=new Vector4(a,0f,0f,1f);
            }
        }
        crestLevels[0].z=UsePatches?1f:0f;
        crestLevels[0].w=IncomingActive?1f:0f;
        Shader.SetGlobalVectorArray("_OdWaves",crestLevels);
    }
    public float AccentWeight { get; private set; }
    public float AccentPhase { get; private set; }
    float inputLevel, hot, quiet, lockout, age = 9f, sustain, xCentre, tickFoam, driftClock;
    int accentIndex;
    bool armed = true, receivedInput;
    static readonly float[] AccentCentres = { 4f, -3f, 7f, 0f, -6f };
    // 12/16 데모의 OceanDrumHeightmapInput은 0..1 값을 별도로 보낸다.
    // 이 콜백은 작은 즉시 반응 전용이다. 큰 파도의 재시작과 전체 파고 상승을 막는다.
    public void LiftCrest(float strength = 1f)
    {
        tickFoam = Mathf.Max(tickFoam, 0.10f * Mathf.Clamp01(strength));
    }

    // 이 함수는 SetBaseLevel이 보낸 입력을 쓴다. 천천히 감소하는 level이나 Pulse의 목표치는 쓰지 않는다.
    void TickAccent(float dt)
    {
        tickFoam = Mathf.MoveTowards(tickFoam, 0f, dt * 0.33f);
        lockout = Mathf.Max(0f, lockout - dt);
        age = Mathf.Min(9f, age + dt);
        quiet = inputLevel < 1.1f ? Mathf.Min(1f, quiet + dt) : 0f;
        if (quiet >= 0.45f) armed = true;
        hot = inputLevel >= accentThreshold ? hot + Mathf.Min(dt, 0.05f) : 0f;
        bool ok = accentEnabled && variedLoop && frames == 720 && Mathf.Abs(fps - 24f) < 0.01f;
        if (hot >= 0.12f && armed)
        {
            armed = false; // 잠금 중 들어온 소리도 소비하고, 다음 파도로 예약하지 않는다.
            if (ok && lockout <= 0f && pulseBack < 0f && pulse <= 0f)
            {
                // 강 단계에서 잰 마루 중심. 현재 시야 중앙 부근에 있는 주기 하나만 고른다.
                AccentPhase = Mathf.Repeat(2f + 3.75f * Mathf.Round((SeaTime - 1.1f - 2f) / 3.75f), 120f);
                xCentre = AccentCentres[accentIndex];
                accentIndex = (accentIndex + 1) % AccentCentres.Length;
                age = 0f; lockout = 10f; sustain = 1f;
                LiftCrest(inputLevel * 0.5f);
            }
        }
        if (!ok || pulseBack >= 0f || pulse > 0f) age = 9f;
        if (inputLevel < 1.1f) sustain = Mathf.MoveTowards(sustain, 0f, dt / 0.65f);
        float attack = Mathf.SmoothStep(0f, 1f, age / 0.40f);
        float fade = 1f - Mathf.SmoothStep(0f, 1f, (age - 1.35f) / 1.45f);
        AccentWeight = attack * fade * sustain;
    }

    // 세트: 시작 s, 데이터 시각 차이 s, 좌우, 옆 이동 m, 부서지는 위치 m(+ = 해변 쪽), 휘어짐 m, 휘어짐 파수, 위상, 파고 배율
    // 시작 시각과 데이터 시각은 "앞 세트와 새 세트가 둘 다 파도 사이 골일 때" 바뀌도록 계산해서 고른 값이라 따로 바꾸면 이음이 보일 수 있다
    public struct Set { public float start, off, mir, sx, dz, wa, wk, wp, amp; public Set(float s, float o, float m, float x, float d, float a, float k, float p, float h) { start = s; off = o; mir = m; sx = x; dz = d; wa = a; wk = k; wp = p; amp = h; } }
    static readonly Set[] Varied = {
        new Set(  0.00f, 10.36f,  1f,   10.84f,  0.50f, 0.93f, 0.191f, 4.96f, 1.02f),
        new Set( 11.25f, 17.07f, -1f,   13.51f,  4.20f, 1.49f, 0.198f, 1.89f, 0.78f),
        new Set( 18.75f, 26.28f, -1f,    9.97f, -2.60f, 0.54f, 0.250f, 3.94f, 1.26f),
        new Set( 30.00f, 16.87f,  1f,    0.94f,  2.20f, 1.52f, 0.221f, 5.79f, 0.95f),
        new Set( 45.00f,  0.22f, -1f,    9.86f, -3.60f, 0.68f, 0.204f, 0.50f, 0.72f),
        new Set( 52.50f,  8.88f,  1f,    3.56f,  5.00f, 0.56f, 0.192f, 0.41f, 1.32f),
        new Set( 63.75f,  6.93f,  1f,   10.37f, -1.20f, 0.91f, 0.200f, 5.31f, 0.89f),
        new Set( 75.00f, 17.18f, -1f,   13.03f,  3.20f, 0.62f, 0.289f, 5.21f, 1.16f),
        new Set( 82.50f, 18.81f,  1f,  -11.76f, -3.00f, 0.59f, 0.192f, 2.37f, 0.82f),
        new Set( 97.50f,  9.77f, -1f,   10.71f,  1.20f, 1.48f, 0.191f, 2.01f, 1.29f),
        new Set(108.75f,  8.93f,  1f,   10.32f,  4.60f, 0.64f, 0.198f, 5.59f, 0.95f),
    };
    static readonly Set[] Plain = { new Set(0, 0, 1, 0, 0, 0, 0, 0, 1) };
    static readonly Vector4[,] Palette = {        // 수평선(w = 구름 양), 하늘 중간, 하늘 위 (linear). 바다 색은 안 바꾼다
        { new Vector4(.072f, .133f, .282f, .38f), new Vector4(.023f, .048f, .145f, 0f), new Vector4(.004f, .010f, .048f, 0f) }, // 남색 밤
        { new Vector4(.024f, .050f, .121f, .22f), new Vector4(.0065f, .014f, .046f, 0f), new Vector4(.001f, .003f, .015f, 0f) }, // 깊은 밤
        { new Vector4(0.17f, 0.27f, 0.4f, 0.5f), new Vector4(0.045f, 0.11f, 0.25f, 0f), new Vector4(0.008f, 0.028f, 0.1f, 0f) },   // 해 뜨기 전
        { new Vector4(0.5f, 0.31f, 0.25f, 0.6f), new Vector4(0.21f, 0.16f, 0.27f, 0f), new Vector4(0.035f, 0.055f, 0.17f, 0f) },   // 은은한 노을
        { new Vector4(0.44f, 0.31f, 0.37f, 0.5f), new Vector4(0.21f, 0.2f, 0.37f, 0f), new Vector4(0.05f, 0.085f, 0.23f, 0f) },   // 분홍 새벽
        { new Vector4(0.42f, 0.56f, 0.68f, 0.7f), new Vector4(0.15f, 0.32f, 0.58f, 0f), new Vector4(0.045f, 0.15f, 0.39f, 0f) },   // 맑은 낮
    };
    // Local PC time. 0h and 24h share a colour. Keep SkyStyle enum order for existing scenes.
    static readonly (float hour, SkyStyle sky)[] Day = {
        (0f, SkyStyle.BlackNight), (4.5f, SkyStyle.NavyNight), (7.2f, SkyStyle.BeforeSunrise),
        (7.8f, SkyStyle.PinkDawn), (8.8f, SkyStyle.ClearDay), (16.0f, SkyStyle.ClearDay),
        (17.1f, SkyStyle.SoftSunset), (17.8f, SkyStyle.BeforeSunrise), (18.8f, SkyStyle.NavyNight),
        (24f, SkyStyle.BlackNight) };
    void ApplySkyColours()
    {
        int a = (int)skyStyle, b = a; float w = 0f;
        if (testHour >= 0f || skyClock != SkyClock.Fixed)
        {
            SkyHour = testHour >= 0f ? Mathf.Min(testHour, 24f) : skyClock == SkyClock.RealTime ? (float)System.DateTime.Now.TimeOfDay.TotalHours
                : Mathf.Repeat(12f + Time.time / (Mathf.Max(fastDayMinutes, 0.1f) * 60f) * 24f, 24f);
            int i = 0; while (i < Day.Length - 2 && SkyHour >= Day[i + 1].hour) i++;
            a = (int)Day[i].sky; b = (int)Day[i + 1].sky; w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Day[i].hour, Day[i + 1].hour, SkyHour));
        }
        for (int i = 0; i < 3; i++) Shader.SetGlobalVector(PalName[i], Vector4.Lerp(Palette[a, i], Palette[b, i], w));
    }
    const float VariedLoop = 120f, BlendSeconds = 0.9f, TempoPeriod = 60f;

    public float TargetLevel { get; private set; }
    public float LoopSeconds { get; private set; } = VariedLoop;
    public float SeaTime { get; private set; }                         // 0 ~ LoopSeconds. 입자도 이 시각을 쓴다
    public Set[] Sets { get; private set; } = Varied;
    public int Frames => frames;
    public int CurrentFrame => frames > 0 ? Mathf.FloorToInt(Mathf.Repeat(SeaTime * fps, frames)) % frames : 0;
    public float CurrentFrameT => Mathf.Repeat(SeaTime * fps, 1f);
    public float CurrentHeightScale { get; private set; } = 1f;
    public float PlaybackSpeed { get; private set; } = 1f;
    private float targetPlaybackSpeed = 1f;
    private float targetSprayTilt;
    private float sprayTilt;

    internal void SetTiltPlayback(float tilt)
    {
        targetPlaybackSpeed = Mathf.Lerp(.8f, 1.35f, tilt);
        targetSprayTilt = Mathf.Clamp01(tilt);
    }
    public float CurrentFoamGain { get; private set; } = 1f;
    public Texture2DArray HeightOf(int lv) => hTex[lv];
    // 예전 스크립트가 참조하던 이름 (다른 팀 스크립트가 오류 나지 않게 남겨 둠. 값은 쓰지 않는다)
    public Texture2DArray HeightArray => hTex[0];
    public Texture2DArray FoamArray => fTex[0];
    [HideInInspector] public bool pingPong = false;
    [HideInInspector] public Vector2 sizeMeters = new Vector2(32f, 18f);
    [HideInInspector] public int gridX = 320, gridY = 180;

    readonly Texture2DArray[] hTex = new Texture2DArray[3], fTex = new Texture2DArray[3];
    int frames = -1; float t, pulse, pulseHold, pulseBack = -1f; Material sky; Mesh mesh; bool ready;

    [System.Serializable] class Meta { public int width, height, frames; public float fps; public bool loop; }

    void Start()
    {
        overrideWall = ReadWallArgument(System.Environment.GetCommandLineArgs());
        Debug.Log("Resonance wall = " + ActiveWall + " / motion = " + motionSource);
        if (material == null) { Debug.LogError("OceanDrum: 물 머티리얼이 필요합니다."); enabled = false; return; }
        string p = Path.Combine(Application.streamingAssetsPath, dataFolder, levelNames[0] + "_meta.json");
        if (File.Exists(p)) { var m = JsonUtility.FromJson<Meta>(File.ReadAllText(p)); if (m.width > 0) { width = m.width; height = m.height; } if (m.fps > 0) fps = m.fps; }
        for (int i = 0; i < 3; i++)
        {
            hTex[i] = Load(levelNames[i] + "_height_f16.bytes", TextureFormat.RHalf); fTex[i] = Load(levelNames[i] + "_foam_rg8.bytes", TextureFormat.RG16);
            if (hTex[i] == null || fTex[i] == null) { enabled = false; return; }
            material.SetTexture("_HeightL" + i, hTex[i]); material.SetTexture("_FoamL" + i, fTex[i]);
        }
        if (frames * 1f / fps < 29f) variedLoop = false;                // 예전 3초 시험 데이터면 순서표를 쓸 수 없다
        Sets = variedLoop ? Varied : Plain; LoopSeconds = variedLoop ? VariedLoop : frames / fps;
        mesh = BuildGrid(); GetComponent<MeshFilter>().sharedMesh = mesh; GetComponent<MeshRenderer>().sharedMaterial = material;
        if (forceVSync) QualitySettings.vSyncCount = 1;
        if (nightSky && UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline == null) ApplySky();
        if (!receivedInput) TargetLevel = level; ready = true; Apply();
    }

    Texture2DArray Load(string file, TextureFormat fmt)
    {
        string p = Path.Combine(Application.streamingAssetsPath, dataFolder, file);
        if (!File.Exists(p)) { Debug.LogError("OceanDrumHeightmapWave: 파일 없음 " + p); return null; }
        var raw = File.ReadAllBytes(p); int slice = width * height * 2, n = raw.Length / slice;
        if (n <= 0 || raw.Length != n * slice || (frames >= 0 && n != frames))
        { Debug.LogError("OceanDrum: 데이터 크기 또는 프레임 수 불일치 " + p); return null; }
        if (frames < 0) frames = n;
        var arr = new Texture2DArray(width, height, n, fmt, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        for (int f = 0; f < n; f++) arr.SetPixelData(raw, 0, f, f * slice);
        arr.Apply(false, true); return arr;
    }

    void ApplySky()
    {
        var sh = Resources.Load<Shader>("OceanDrumNightSky");
        if (sh == null) { Debug.LogWarning("OceanDrumHeightmapWave: Resources/OceanDrumNightSky.shader 가 없어서 하늘을 못 넣음"); return; }
        sky = new Material(sh);
        RenderSettings.skybox = sky;
        foreach (var c in Camera.allCameras) if (c.clearFlags == CameraClearFlags.SolidColor || c.clearFlags == CameraClearFlags.Skybox) { c.clearFlags = CameraClearFlags.Skybox; if (c.farClipPlane < 900f) c.farClipPlane = 900f; }
    }

    // 가운데는 12 cm 간격, 바깥은 점점 넓어지는 격자
    static float[] Axis(float lo, float a, float b, float hi)
    {
        var l = new System.Collections.Generic.List<float>(); float d = 0.12f, x, s;
        for (x = a, s = d; x > lo;) { s *= x > -56 ? 1.016f : 1.05f; x -= s; l.Add(x); } l.Reverse();
        int n = Mathf.RoundToInt((b - a) / d); for (int i = 0; i <= n; i++) l.Add(a + (b - a) * i / n);
        for (x = b, s = d; x < hi;) { s *= x < 54 ? 1.016f : 1.05f; x += s; l.Add(x); }
        return l.ToArray();
    }
    Mesh BuildGrid()
    {
        float[] xs = wideSea ? Axis(-300, -20, 22, 300) : Axis(-16, -16, 16, 16), zs = wideSea ? Axis(-300, -18, 10, 340) : Axis(-9, -9, 9, 9);
        int nx = xs.Length, nz = zs.Length; var v = new Vector3[nx * nz]; var tri = new int[(nx - 1) * (nz - 1) * 6];
        for (int z = 0, k = 0; z < nz; z++) for (int x = 0; x < nx; x++, k++) v[k] = new Vector3(xs[x], 0, zs[z]);      // +Z = 파도 진행 방향
        for (int z = 0, i = 0; z < nz - 1; z++) for (int x = 0; x < nx - 1; x++) { int a = z * nx + x, b = a + 1, c = a + nx, e = c + 1; tri[i++] = a; tri[i++] = c; tri[i++] = b; tri[i++] = b; tri[i++] = c; tri[i++] = e; }
        var m = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, vertices = v, triangles = tri };
        m.bounds = new Bounds(Vector3.zero, new Vector3(800, 16, 800)); return m;
    }

    public void SetBaseLevel(float lv)
    {
        isSpatial=false;
        lv = Mathf.Clamp(lv, 0f, 2f);
        inputLevel = lv; receivedInput = true;
        if (pulseBack >= 0f) { pulseBack = lv; TargetLevel = Mathf.Max(TargetLevel, lv); } else TargetLevel = lv;
    }
    public void Pulse(float lv = 2f, float holdSeconds = 2f)
    {
        pulse = 1f; if (pulseBack < 0f) pulseBack = TargetLevel;
        TargetLevel = Mathf.Max(TargetLevel, Mathf.Clamp(lv, 0f, 2f)); pulseHold = holdSeconds;
    }

    void Update()
    {
        if (!ready) return; float dt = Time.deltaTime; DirectionInputs(dt);
        if (pulseBack >= 0f) { pulseHold -= dt; if (pulseHold <= 0f) { TargetLevel = Mathf.Min(TargetLevel, pulseBack); pulseBack = -1f; } }
        if (TargetLevel > level) level = Mathf.MoveTowards(level, TargetLevel, dt * 2f / Mathf.Max(attackSeconds, 0.05f));
        else level = Mathf.MoveTowards(level, TargetLevel, dt / Mathf.Max(releaseSecondsPerLevel, 0.05f));
        pulse = Mathf.MoveTowards(pulse, 0f, dt / Mathf.Max(pulseDecaySeconds, 0.05f));
        PlaybackSpeed = Mathf.Lerp(PlaybackSpeed, targetPlaybackSpeed, 1f - Mathf.Exp(-dt / .32f));
        sprayTilt = Mathf.Lerp(sprayTilt, targetSprayTilt, 1f - Mathf.Exp(-dt / .24f));
        float playbackStep = dt * PlaybackSpeed;
        t = Mathf.Repeat(t + playbackStep, LoopSeconds);
        driftClock = Mathf.Repeat(driftClock + playbackStep, 53f);
        Apply(dt);
    }

    // 검수용: 루프의 특정 시각을 바로 보여 준다
    public void Seek(float seconds)
    {
        t = Mathf.Repeat(seconds, LoopSeconds); driftClock = 0f;
        previousIncoming=false; age = 9f; hot = quiet = lockout = tickFoam = 0f; armed = true; Apply();
    }

    static readonly string[] PalName = { "_OdHorizon", "_OdMid", "_OdTop" };
    readonly Vector4[] A = new Vector4[16], B = new Vector4[16], C = new Vector4[16];
    void Apply(float dt = 0f)
    {
        float warp = variedLoop ? tempoVariation * TempoPeriod / (2f * Mathf.PI) * Mathf.Sin(2f * Mathf.PI * t / TempoPeriod) : 0f;
        if (driftTempo && variedLoop) warp += 0.30f * Mathf.Sin(2f * Mathf.PI * driftClock / 53f);
        SeaTime = Mathf.Repeat(t + warp, LoopSeconds);
        PlanWaves(dt);
        ApplyDrum(dt);
        UpdateCrests(dt);
        TickAccent(dt);
        Shader.SetGlobalVector("_OdStrike", new Vector4(AccentPhase, AccentWeight * Mathf.Clamp(accentGain, 0f, 0.25f), xCentre, 0f));
        float projectionLift = floorProjectionZones ? .6f * Mathf.Pow(Mathf.Clamp01(level * .5f), 1.4f) : 0f;
        CurrentHeightScale = heightScale * (1f + projectionLift + (IncomingActive ? 0f : pulseHeightBoost * pulse));
        CurrentFoamGain = 1f + (IncomingActive ? 0f : pulseFoamBoost * pulse + tickFoam);
        for (int i = 0; i < Sets.Length; i++) { var s = Sets[i]; A[i] = new Vector4(s.start, s.off, s.mir, s.sx); B[i] = new Vector4(s.dz, s.wa, s.wk, s.wp); C[i] = new Vector4(s.amp, 1, 0, 0); }
        // 물과 입자가 같이 쓰는 값은 전역으로
        Shader.SetGlobalVectorArray("_OdA", A); Shader.SetGlobalVectorArray("_OdB", B); Shader.SetGlobalVectorArray("_OdC", C);
        Shader.SetGlobalFloat("_OdCount", Sets.Length); Shader.SetGlobalFloat("_OdLoop", LoopSeconds); Shader.SetGlobalFloat("_OdBlend", Sets.Length > 1 ? BlendSeconds : 0.001f);
        Shader.SetGlobalVector("_OdSpace", new Vector4(seaScale, 0f, breakShift, steepness)); Shader.SetGlobalVector("_OdDyn", new Vector4(lean, sprayHeight, offshoreSwell, heightVariety));
        Shader.SetGlobalFloat("_OdSprayTilt", sprayTilt);
        ApplySkyColours();
        Shader.SetGlobalFloat("_OdTime", SeaTime); Shader.SetGlobalFloat("_Frames", frames); Shader.SetGlobalFloat("_Fps", fps);
        material.SetFloat("_Level", level); material.SetFloat("_HeightScale", CurrentHeightScale); material.SetFloat("_FoamGain", CurrentFoamGain);
    }

    [Header("Resonance / FLIP directions")]
    public bool surroundingWaves = true;
    public bool extraSpray = true;
    [Range(0,1)] public float extraSprayOpacity = 1f;
    [Range(0,1)] public float mic1Position = .18f, mic2Position = .50f, mic3Position = .82f;
    public bool floorProjectionZones;
    public Vector3 channelGain = Vector3.one;
    public Camera micReferenceCamera;
    public bool tryThreeInputs;
    [Range(.1f,2)] public float sweepThreshold = 1.08f;
    [Range(0,1)] public float minimumLead = .20f;
    [Range(.25f,3)] public float retriggerDelay = .80f;
    Vector3 sweepAge = Vector3.one*10f, sweepGain = Vector3.zero;
    float sinceSweep=10f;
    int held=-1;
    void TrackTilt(Vector3 levels,float peakInput) {
        int first=levels.x>=levels.y && levels.x>=levels.z ? 0 : levels.y>=levels.z ? 1 : 2;
        float next=Mathf.Max(levels[(first+1)%3],levels[(first+2)%3]);
        float lead=peakInput-next;
        if(peakInput<sweepThreshold*.62f || lead<minimumLead*.45f)held=-1;
        if(peakInput<sweepThreshold || lead<minimumLead || first==held || sinceSweep<retriggerDelay)return;
        held=first;sinceSweep=0;
        sweepGain=Vector3.zero;
        sweepGain[first]=Mathf.Clamp01(peakInput*.5f)*Mathf.Lerp(.65f,1,Mathf.Clamp01(lead));
        sweepAge=Vector3.zero;
    }
    [Range(0,2)] public float test1, test2, test3;
    readonly Vector4[] laneClock = new Vector4[45], laneShape = new Vector4[45], laneLook = new Vector4[45], rowX = new Vector4[9];
    readonly float[] delays = new float[6];
    bool isSpatial, wasTesting;
    Vector3 speakerWeights = Vector3.one, smoothedWeights = Vector3.one;
    public bool UsePatches => surroundingWaves && wideSea && variedLoop && frames == 720 && Mathf.Abs(fps-24)<.01f;
    public Vector4 GetPatch(int index) { return laneClock[index]; }
    public Vector4 GetPose(int index) { return laneShape[index]; }
    public bool HasSpatialInput => isSpatial;
    static float SafeInput(float v) { return float.IsNaN(v)||float.IsInfinity(v) ? 0 : Mathf.Clamp(v,0,2); }

    // Main thread. Order is physical input channel number, not device enumeration order.
    public void SetMicLevels(float channel1, float channel2, float channel3)
    {
        Vector3 a = new Vector3(SafeInput(channel1*channelGain.x),SafeInput(channel2*channelGain.y),SafeInput(channel3*channelGain.z));
        float peakInput = Mathf.Max(a.x,Mathf.Max(a.y,a.z));
        TrackTilt(a,peakInput);
        SetBaseLevel(peakInput);
        isSpatial = true;
        if(peakInput>.02f) speakerWeights = a/peakInput;
    }
    void DirectionInputs(float dt)
    {
        if(tryThreeInputs) SetMicLevels(test1,test2,test3);
        else if(wasTesting) SetBaseLevel(0);
        wasTesting=tryThreeInputs;
        sinceSweep=Mathf.Min(10f,sinceSweep+dt);
        sweepAge=Vector3.Min(Vector3.one*10,sweepAge+Vector3.one*dt);
        if(!isSpatial){held=-1;sweepGain=Vector3.zero;sinceSweep=10;}
        Shader.SetGlobalVector("TravelGain",sweepGain);
        Shader.SetGlobalVector("TravelAge",sweepAge);
        smoothedWeights=isSpatial?Vector3.Lerp(smoothedWeights,speakerWeights,1-Mathf.Exp(-dt/.105f)):Vector3.one;
        var c=micReferenceCamera ? micReferenceCamera : Camera.main;
        if(c && isSpatial) {
            Vector3 eye=transform.InverseTransformPoint(c.transform.position);
            Vector3 right=transform.InverseTransformDirection(c.transform.right);
            Vector3 fwd=transform.InverseTransformDirection(c.transform.forward);
            Shader.SetGlobalVector("_DrumEye",new Vector4(eye.x,eye.y,eye.z,c.projectionMatrix.m00));
            Shader.SetGlobalVector("_DrumRight",right);
            Shader.SetGlobalVector("_DrumForward",fwd);
        }
        else if (!c) {
            Shader.SetGlobalVector("_DrumRight",Vector4.zero);
            Shader.SetGlobalVector("_DrumEye",Vector4.zero);
            Shader.SetGlobalVector("_DrumForward",Vector4.zero);
        }
        Shader.SetGlobalVector("_DrumMicX",new Vector4(mic1Position,mic2Position,mic3Position,0));
        Shader.SetGlobalFloat("_OdFloorZones", floorProjectionZones ? 1f : 0f);
        Shader.SetGlobalVector("MicZones",new Vector4(smoothedWeights.x,smoothedWeights.y,smoothedWeights.z,(c && isSpatial)?1f:0f));
    }
    static float NoiseValue(int j,int prop,int slot)
    {
        unchecked {
            uint v=(uint)(j+31)*741103597u ^ (uint)(prop+1)*0x9e3779b9u ^ (uint)(slot+17)*0x85ebca6bu;
            v^=v>>16; v*=0x7feb352du; v^=v>>15; v*=0x846ca68bu; v^=v>>16;
            return (v>>8)*(1f/16777216f);
        }
    }
    static float Ease01(float x){x=Mathf.Clamp01(x);return x*x*(3-2*x);}
    static float DriftValue(int j,int prop,float time,int count) {
        float q=time*(count/120f)+NoiseValue(j,prop+50,0);
        int a=Mathf.FloorToInt(q);
        return Mathf.Lerp(NoiseValue(j,prop,a%count),NoiseValue(j,prop,(a+1)%count),Ease01(q-a));
    }
    static readonly float[] phaseOffsets={15f,3.75f,22.5f,11.25f,0,18.75f,7.5f,26.25f,15f};
    void PlanWaves(float dt) {
        for(int u=5;u>=0;u--){
            float a=u>0?delays[u-1]:level;
            delays[u]+=(a-delays[u])*(1-Mathf.Exp(-dt/(u>0?.24f:.12f)));
        }
        float t0=SeaTime;
        for(int j=0;j<9;j++){
            // Let the FLIP footage advance in world space. Use the same offset in
            // OceanDrumSea.cginc and the same centre for surface and spray.
            int r=j-4;
            bool advect = LoopSeconds>119f;
            float row = advect ? Mathf.Repeat(r+t0*(9f/120f)+4.5f,9f)-4.5f : r;
            float n=Mathf.Abs(row);
            int k0=Mathf.Min(4,(int)n);
            float drive=incomingWaves ? Mathf.Lerp(delays[k0],delays[k0+1],n-k0) : level;
            float sec=(advect ? .75f : 1f)*t0+phaseOffsets[j]+(3.75f/9f)*r+.165f*Mathf.Sin(1.88f*r+t0*.104719755f);
            float f=Mathf.Repeat(sec*24,720);int start=Mathf.Min(719,Mathf.FloorToInt(f));
            float wind=DriftValue(j,13,t0,17);
            float a=t0*.05235987756f;
            float dx=9f*Mathf.Sin(r*1.71f+.58f)+2.75f*Mathf.Sin(a*2+r*1.54f);
            for(int k=-2;k<=2;k++){
                int i=5*j+2+k;
                laneClock[i]=new Vector4(start,(start+1)%720,f-start,Mathf.Clamp(drive*(.96f-.021f*n)+.16f*Ease01((drive-.58f)/1.2f),0,2));
                laneShape[i]=new Vector4(dx,(1f-.06f*n)*(.86f+.26f*wind),(.99f-.055f*n)*(.645f+.48f*wind),row*12.25f);
            }
        }
        Shader.SetGlobalVectorArray("LaneClock",laneClock);
        Shader.SetGlobalVectorArray("LaneShape",laneShape);
    }


    // One Unity player per physical projection. No camera or monitor inference.
    public enum WallSide { Unassigned, Left, Right }
    [Header("Resonance / one wall per player")]
    public WallSide wallSide = WallSide.Unassigned;
    WallSide overrideWall;
    public WallSide ActiveWall { get { return overrideWall != WallSide.Unassigned ? overrideWall : wallSide; } }
    internal Vector4 WallMotion(WallSide wall) => drum.ForWall(wall);
    // With one render both walls receive the same tilt magnitude and impact.
    internal Vector4 SharedMotion => new Vector4(Mathf.Abs(drum.tilt), drum.hit, drum.hit > 0f ? drum.lane : -1, 0f);

    static WallSide ReadWallArgument(string[] args)
    {
        const string prefix = "--resonance-wall=";
        WallSide side = WallSide.Unassigned;
        foreach (string arg in args)
        {
            if (!arg.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase)) continue;
            string name = arg.Substring(prefix.Length);
            WallSide value = name.Equals("left", System.StringComparison.OrdinalIgnoreCase) ? WallSide.Left :
                name.Equals("right", System.StringComparison.OrdinalIgnoreCase) ? WallSide.Right : WallSide.Unassigned;
            if (value == WallSide.Unassigned || (side != WallSide.Unassigned && value != side))
                return WallSide.Unassigned;
            side = value;
        }
        return side;
    }

    public enum MotionSource { Off, Inspector, Calibrated }
    [Header("Resonance / drum motion (optional)")]
    public MotionSource motionSource = MotionSource.Off;
    [Range(-1f, 1f)] public float mockTilt;
    [Range(0f, 1f)] public float mockLinearAcceleration;

    // Optional main-thread adapter. Submit only fresh, calibrated samples.
    // Negative = audience left wall, positive = right wall. Acceleration
    // is a normalized gravity-free magnitude. Pass zero when unavailable.
    [Range(.25f, 3f)] public float motionTimeout = 1.25f;
    float sensedTilt, sensedAcceleration;
    bool denseSamples;
    double lastSample = -1;
    public void SetDrumMotion(float signedTilt, float linearAcceleration01)
    {
        if (motionSource != MotionSource.Calibrated) return;
        if (float.IsNaN(signedTilt) || float.IsInfinity(signedTilt) ||
            float.IsNaN(linearAcceleration01) || float.IsInfinity(linearAcceleration01))
        {
            ClearDrumMotion();
            return;
        }
        double now = Time.unscaledTimeAsDouble;
        // A half-second serial step cannot establish fast tilt speed.
        // Always allow calibrated acceleration as a separate input.
        denseSamples = lastSample >= 0 && now - lastSample <= .12;
        sensedTilt = Mathf.Clamp(signedTilt, -1f, 1f);
        sensedAcceleration = Mathf.Clamp01(linearAcceleration01);
        lastSample = now;
    }
    public void ClearDrumMotion() { lastSample = -1; }

    sealed class DrumResponse
    {
        public int lane = -1;
        public float tilt, hit;
        float direction;
        // The signed tilt is shared. Only the selected physical wall receives
        // the impulse. On the other wall, keep the microphone-driven sea.
        public Vector4 ForWall(WallSide wall)
        {
            float side = wall == WallSide.Left ? -1f : wall == WallSide.Right ? 1f : 0f;
            float local = tilt * side;
            float selectedHit = side * direction > 0f ? hit : 0f;
            float oppositeHit = side * direction < 0f ? hit : 0f;
            return new Vector4(local, selectedHit, selectedHit > 0f ? lane : -1, oppositeHit);
        }
        float filtered, rest, elapsed = 9f, power;
        bool primed, readyForHit;
        public void Step(float dt, bool valid, bool allowSpeed, float x, float accel, float mic, Vector4[] clocks, Vector4[] poses)
        {
            float sound = Ease01((mic - .32f) / 1.1f);
            if (!valid)
            {
                primed = readyForHit = false;
                rest = power = hit = 0;
                lane = -1;
                tilt = Mathf.MoveTowards(tilt, 0f, dt * 4f);
                return;
            }
            if (!primed) { filtered = x; primed = true; }
            float previous = filtered;
            filtered += (x - filtered) * (1f - Mathf.Exp(-dt / .13f));
            float speed = Mathf.Abs(filtered - previous) / Mathf.Max(dt, .001f);
            if (!allowSpeed) speed = 0f;
            tilt += (filtered * sound - tilt) * (1f - Mathf.Exp(-dt / .10f));
            elapsed += dt;
            rest = speed < .65f && accel < .23f ? rest + dt : 0f;
            if (rest >= .20f && elapsed > 1.15f) readyForHit = true;
            if (readyForHit && (speed > 2.05f || accel > .60f))
            {
                readyForHit = false;
                rest = elapsed = 0f;
                direction = x < -.06f ? -1f : x > .06f ? 1f : 0f;
                power = sound * Mathf.Lerp(.64f, 1f, Mathf.Max(
                    Ease01((speed - 2.05f) / 1.8f), Ease01((accel - .60f) / .35f)));
                // Lock one row already arriving near the audience. Prefer
                // frames just before the strong FLIP crest, never retime it.
                lane = -1;
                float best = float.MaxValue;
                for (int j = 0; j < 9 && power > 0f; j++)
                {
                    int i = j * 5 + 2;
                    float z = poses[i].w;
                    if (z < -39f || z > 6f || clocks[i].w < .62f) continue;
                    float phase = Mathf.Repeat(clocks[i].x + clocks[i].z - 66f + 45f, 90f) - 45f;
                    float score = Mathf.Abs(z + 6f) * .57f + Mathf.Abs(phase);
                    if (score < best) { best = score; lane = j; }
                }
            }
            // Allow tilt to follow a calibrated acceleration sample. With no
            // signed tilt there is no reliable wall, so neither gets a hit.
            if (lane >= 0 && elapsed < .15f && direction == 0f && Mathf.Abs(x) > .06f)
                direction = x < 0f ? -1f : 1f;
            if (lane >= 0 && x * direction < -.12f) { lane = -1; power = 0f; }
            // Track the peak during the initial rise, without re-triggering on a hold.
            if (lane >= 0 && elapsed < .15f)
                power = Mathf.Max(power, sound * Mathf.Max(Ease01((speed - 2.05f) / 1.8f),
                    Ease01((accel - .60f) / .35f)));
            if (sound <= 0f || elapsed >= .84f) { power = 0f; lane = -1; }
            hit = lane < 0 ? 0f : power * sound * Ease01(elapsed / .16f)
                * (1f - Ease01((elapsed - .27f) / .57f));
        }
    }

    readonly DrumResponse drum = new DrumResponse();
    MotionSource previousSource;
    void ApplyDrum(float dt)
    {
        bool preview = motionSource == MotionSource.Inspector;
        bool live = motionSource == MotionSource.Calibrated && lastSample >= 0 &&
            Time.unscaledTimeAsDouble - lastSample <= Mathf.Clamp(motionTimeout, .25f, 3f);
        if (previousSource != motionSource || dt <= 0f)
        {
            drum.Step(0f, false, false, 0f, 0f, 0f, laneClock, laneShape);
            drum.tilt = 0f;
            previousSource = motionSource;
        }
        if (!live) ClearDrumMotion();
        drum.Step(dt, UsePatches && (preview || live), preview || denseSamples,
            preview ? Mathf.Clamp(mockTilt, -1f, 1f) : sensedTilt,
            preview ? Mathf.Clamp01(mockLinearAcceleration) : sensedAcceleration,
            receivedInput ? inputLevel : level, laneClock, laneShape);
        Shader.SetGlobalVector("_OdMotion", drum.ForWall(ActiveWall));
    }


    void OnDestroy() { for (int i = 0; i < 3; i++) { if (hTex[i]) Destroy(hTex[i]); if (fTex[i]) Destroy(fTex[i]); } if (sky) Destroy(sky); if (mesh) Destroy(mesh); }
}
}
