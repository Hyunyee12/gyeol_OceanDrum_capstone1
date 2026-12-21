// OceanDrum - B안(선택): 시뮬레이션으로 구운 "전환 영상"을 쓰는 방식
// ※ Unity에서 실행해 검증하지 못한 코드다. A안(OceanDrumWaveDirector, 실시간 블렌딩)이 기본이고, 이 스크립트는 전환 장면을 실제 유체 그대로 보여 주고 싶을 때 쓴다.
//
// 재료 (Assets/StreamingAssets)
//   루프:  OD2_L1_loop30s.mp4, OD2_L2_loop30s.mp4, OD2_L3_loop30s.mp4      (세 루프 모두 0초 = 같은 파도 위상)
//   전환:  T12(잔잔→중), T13(잔잔→강), T23(중→강), T31(강→잔잔)  ← 없는 파일은 칸을 비워 두면 된다
// 전환 영상은 "출발 루프의 특정 시각"에서 이어지게 구워져 있고, 끝나면 "도착 루프의 특정 시각"으로 그대로 이어진다(같은 시뮬레이션).
//   T12, T13 : 출발 = L1 루프 0초,   도착 = L2 / L3 루프 handoff12 / handoff13 초
//   T23, T31 : 출발 = L2 / L3 루프 10초, 도착 = L3 / L1 루프 0초
// 요청이 들어온 순간 루프가 그 출발 시각이 아니면, startFade 초 동안 섞어서 전환 영상으로 넘어간다(잔잔한 상태에서는 거의 티가 안 난다).
// 전환 영상이 없는 조합(예: 강→중, 중→잔잔)은 같은 시각의 도착 루프로 directFade 초 동안 섞는다(세 루프의 위상이 같아서 가능).
using System.Collections;
using UnityEngine;
using UnityEngine.Video;

public class OceanDrumClipDirector : MonoBehaviour
{
    public Material wallLeft, wallRight;                 // OceanDrum/ClipBlend. 오른쪽은 _Mirror = 1 로 두면 A 방식(좌우 반전)
    public string[] loopFiles = { "OD2_L1_loop30s.mp4", "OD2_L2_loop30s.mp4", "OD2_L3_loop30s.mp4" };
    public string t12 = "OD2_T12_calm_to_mid_10s.mp4", t13 = "OD2_T13_calm_to_strong_10s.mp4", t23 = "", t31 = "";
    public double handoff12 = 10.0, handoff13 = 10.0, handoff23 = 0.0, handoff31 = 0.0;   // 전환이 끝난 뒤 이어질 도착 루프의 시각(초)
    public float startFade = 0.5f, directFade = 3f;
    public int Level { get; private set; }               // 0,1,2 (지금 재생 중이거나 향하고 있는 단계)

    VideoPlayer a, b; RenderTexture rtA, rtB; bool showB; float blend, blendTarget, fadeSpeed = 2f; bool busy; int queued = -1;
    static readonly int _TexA = Shader.PropertyToID("_TexA"), _TexB = Shader.PropertyToID("_TexB"), _Blend = Shader.PropertyToID("_Blend");

    VideoPlayer Make(RenderTexture rt)
    {
        var v = gameObject.AddComponent<VideoPlayer>(); v.source = VideoSource.Url; v.renderMode = VideoRenderMode.RenderTexture; v.targetTexture = rt;
        v.playOnAwake = false; v.skipOnDrop = true; v.waitForFirstFrame = true; v.audioOutputMode = VideoAudioOutputMode.None; return v;
    }
    string Url(string f) { return System.IO.Path.Combine(Application.streamingAssetsPath, f); }
    VideoPlayer Shown { get { return showB ? b : a; } }
    VideoPlayer Hidden { get { return showB ? a : b; } }

    void Start()
    {
        rtA = new RenderTexture(1920, 1080, 0); rtB = new RenderTexture(1920, 1080, 0); a = Make(rtA); b = Make(rtB);
        foreach (var m in new[] { wallLeft, wallRight }) { if (m == null) continue; m.SetTexture(_TexA, rtA); m.SetTexture(_TexB, rtB); }
        a.url = Url(loopFiles[0]); a.isLooping = true; a.Play();
    }

    void Update()
    {
        blend = Mathf.MoveTowards(blend, blendTarget, Time.deltaTime * fadeSpeed);
        if (wallLeft) wallLeft.SetFloat(_Blend, blend); if (wallRight) wallRight.SetFloat(_Blend, blend);
        if (!busy && queued >= 0 && queued != Level) { int q = queued; queued = -1; StartCoroutine(Go(q)); }
    }

    /// <summary>0 = Level 1, 1 = Level 2, 2 = Level 3. 전환 중에 들어온 요청은 전환이 끝난 뒤 처리한다.</summary>
    public void SetLevel(int level) { queued = Mathf.Clamp(level, 0, 2); }

    // 숨은 플레이어에 영상을 올리고 time 초 위치에서 첫 프레임이 준비될 때까지 기다린다
    IEnumerator Load(VideoPlayer v, string file, double time, bool loop)
    {
        v.Stop(); v.url = Url(file); v.isLooping = loop; v.Prepare();
        while (!v.isPrepared) yield return null;
        v.time = time; v.Play();
        float t0 = Time.time; while (v.frame < 0 && Time.time - t0 < 1f) yield return null;      // 첫 프레임이 나올 때까지(최대 1초)
    }
    void Flip(float seconds) { showB = !showB; blendTarget = showB ? 1f : 0f; fadeSpeed = 1f / Mathf.Max(seconds, 0.02f); if (seconds <= 0.02f) blend = blendTarget; }

    IEnumerator Go(int to)
    {
        busy = true; int from = Level; Level = to;
        string clip = ""; double hand = 0;
        if (from == 0 && to == 1) { clip = t12; hand = handoff12; }
        else if (from == 0 && to == 2) { clip = t13; hand = handoff13; }
        else if (from == 1 && to == 2) { clip = t23; hand = handoff23; }
        else if (from == 2 && to == 0) { clip = t31; hand = handoff31; }
        if (string.IsNullOrEmpty(clip))
        {   // 전환 영상이 없는 조합: 같은 시각의 도착 루프로 천천히 섞는다
            double t = Shown.time;
            yield return Load(Hidden, loopFiles[to], t, true); Flip(directFade);
            yield return new WaitForSeconds(directFade);
        }
        else
        {
            yield return Load(Hidden, clip, 0, false); Flip(startFade);                  // 1) 전환 영상으로
            VideoPlayer clipPlayer = Shown; yield return new WaitForSeconds(startFade + 0.1f);
            VideoPlayer loopPlayer = Hidden;                                             // 2) 그동안 도착 루프를 이어질 시각에 세워 둔다
            loopPlayer.Stop(); loopPlayer.url = Url(loopFiles[to]); loopPlayer.isLooping = true; loopPlayer.Prepare();
            while (!loopPlayer.isPrepared) yield return null;
            loopPlayer.time = hand; loopPlayer.Play(); yield return null; loopPlayer.Pause();
            while (clipPlayer.isPlaying && clipPlayer.time < clipPlayer.length - 0.06) yield return null;   // 3) 전환 영상이 끝나는 순간
            loopPlayer.Play(); Flip(0f);                                                 //    같은 시뮬레이션의 다음 프레임이라 바로 넘겨도 이어진다
        }
        busy = false;
    }

    void OnDestroy() { if (rtA) rtA.Release(); if (rtB) rtB.Release(); }
}
