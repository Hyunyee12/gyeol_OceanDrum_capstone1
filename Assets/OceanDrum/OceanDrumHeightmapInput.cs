using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

[RequireComponent(typeof(OceanDrumHeightmapWave))]
public sealed class OceanDrumHeightmapInput : MonoBehaviour
{
    [SerializeField] private OceanDrumMicMeter microphone;
    private OceanDrumHeightmapWave wave;
    private bool useMicrophone = true;
    private readonly OceanDrumFirstPassFilter filter = new();
    private float lastSamples = float.NegativeInfinity;
    private OceanDrumThreeMicDemo demo;

    private void Awake()
    {
        wave = GetComponent<OceanDrumHeightmapWave>();
        if (wave.useMics)
            demo = gameObject.AddComponent<OceanDrumThreeMicDemo>();
    }

    private void OnEnable()
    {
        if (microphone) microphone.SamplesRead += AnalyzeSamples;
    }

    private void OnDisable()
    {
        if (microphone) microphone.SamplesRead -= AnalyzeSamples;
        filter.Reset();
        lastSamples = float.NegativeInfinity;
    }

    private void AnalyzeSamples(short[] samples, int count)
    {
        float now = Time.unscaledTime;
        if (now - lastSamples > .2f) filter.Reset();
        lastSamples = now;
        filter.Push(samples, count);
    }

    private void Update()
    {
        if (wave.useMics)
        {
            UpdateDemoControls();
            return;
        }
#if ENABLE_INPUT_SYSTEM
        var keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.digit1Key.wasPressedThisFrame) SelectLevel(0f);
            if (keyboard.digit2Key.wasPressedThisFrame) SelectLevel(1f);
            if (keyboard.digit3Key.wasPressedThisFrame) SelectLevel(2f);
            if (keyboard.mKey.wasPressedThisFrame) useMicrophone = true;
        }
#elif ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.Alpha1)) SelectLevel(0f);
        if (Input.GetKeyDown(KeyCode.Alpha2)) SelectLevel(1f);
        if (Input.GetKeyDown(KeyCode.Alpha3)) SelectLevel(2f);
        if (Input.GetKeyDown(KeyCode.M)) useMicrophone = true;
#endif
        if (useMicrophone)
            wave.SetBaseLevel(HasLiveInput && filter.Passed ? 2f * microphone.Level : 0f);
    }

    private void UpdateDemoControls()
    {
#if ENABLE_INPUT_SYSTEM
        var keyboard = Keyboard.current;
        if (keyboard == null) return;
        if (keyboard.digit0Key.wasPressedThisFrame) SelectDemoDirection(0);
        if (keyboard.digit1Key.wasPressedThisFrame) SelectDemoDirection(1);
        if (keyboard.digit2Key.wasPressedThisFrame) SelectDemoDirection(2);
        if (keyboard.digit3Key.wasPressedThisFrame) SelectDemoDirection(3);
        if (keyboard.digit4Key.wasPressedThisFrame) SelectDemoDirection(4);
        if (keyboard.mKey.wasPressedThisFrame && demo) demo.Manual = false;
        if (keyboard.tKey.wasPressedThisFrame) wave.tilt = wave.tilt < .5f ? 1f : 0f;
        if (keyboard.escapeKey.wasPressedThisFrame) Application.Quit();
#elif ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.Alpha0)) SelectDemoDirection(0);
        if (Input.GetKeyDown(KeyCode.Alpha1)) SelectDemoDirection(1);
        if (Input.GetKeyDown(KeyCode.Alpha2)) SelectDemoDirection(2);
        if (Input.GetKeyDown(KeyCode.Alpha3)) SelectDemoDirection(3);
        if (Input.GetKeyDown(KeyCode.Alpha4)) SelectDemoDirection(4);
        if (Input.GetKeyDown(KeyCode.M) && demo) demo.Manual = false;
        if (Input.GetKeyDown(KeyCode.T)) wave.tilt = wave.tilt < .5f ? 1f : 0f;
        if (Input.GetKeyDown(KeyCode.Escape)) Application.Quit();
#endif
    }

    private void SelectDemoDirection(int direction)
    {
        if (demo) demo.Manual = true;
        bool all = direction == 4;
        wave.SetInputs(
            all || direction == 1 ? 1f : 0f,
            all || direction == 2 ? 1f : 0f,
            all || direction == 3 ? 1f : 0f,
            wave.tilt);
    }

    private bool HasLiveInput => microphone && microphone.isActiveAndEnabled &&
        microphone.IsRecording && Time.unscaledTime - lastSamples <= .2f;

    private void SelectLevel(float level)
    {
        useMicrophone = false;
        wave.SetBaseLevel(level);
    }

    private void OnGUI()
    {
        if (!wave || wave.useMics) return;

        float width = Mathf.Clamp(Screen.width - 24f, 100f, 460f);
        GUI.Box(new Rect(12f, 145f, width, 146f), GUIContent.none);
        float contentWidth = width - 12f;
        GUI.Label(new Rect(18f, 151f, contentWidth, 22f),
            useMicrophone ? "Wave input: microphone (first-pass filter)" : "Wave input: manual");
        string inputReading = microphone && microphone.IsRecording
            ? $"{microphone.InputDb:F1} dBFS  |  {microphone.Level:P0}"
            : "No live input";
        GUI.Label(new Rect(18f, 175f, contentWidth, 22f), $"Mic input: {inputReading}");
        GUI.Label(new Rect(18f, 199f, contentWidth, 22f),
            HasLiveInput ? $"Filter score: {filter.Score:P0}  |  {filter.Status}" : "Filter score: waiting for samples");
        GUI.Label(new Rect(18f, 223f, contentWidth, 22f), $"Wave strength: {wave.level:F2} / 2  |  Target: {wave.TargetLevel:F2}");
        GUI.HorizontalSlider(new Rect(18f, 247f, contentWidth, 16f), wave.level, 0f, 2f);
        GUI.Label(new Rect(18f, 265f, contentWidth, 22f), "1-3: manual strength   M: microphone");
    }
}
