using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public sealed class OceanDrumThreeMicDemo : MonoBehaviour
{
    private const int SampleRate = 48000;
    private const int WindowFrames = SampleRate / 20;
#if OCEANDRUM_SINGLE_MIC
    private static readonly bool SingleMic = true;
    private const string MicKey = "OceanDrum.SingleUSB.v1.";
#else
    private static readonly bool SingleMic = false;
    private const string MicKey = "OceanDrum.USB.v1.";
#endif
    private string[] devices = System.Array.Empty<string>();
    private int deviceIndex;
    // Shared starting calibration from the 120 cm drum recordings, in roll-band dBFS.
    private const float InputFloorDb = -76f;
    private const float FullWaveDb = -31f;
    private const float ProjectionFullWaveDb = -36f;
    private const string PeakSettingKey = "OceanDrum.FloorProjection.FullWaveDb";
    private const float ResponseExponent = 1.4f;
    private static readonly string[] HorizonWaveZones = { "Center", "Left", "Right" };

    private enum HorizonZone { All, Center, Left, Right }

    private sealed class Source
    {
        public string Name;
        public AudioClip Clip;
        public float[] Samples;
        public int Position;
    }

    private sealed class Channel
    {
        public Source Source;
        public int Index;
        public string Id => Source.Name + "/" + Index;
        public readonly short[] Pcm = new short[WindowFrames];
        public readonly OceanDrumFirstPassFilter Filter = new();
        public float Db = -100f;
        public float LastUpdate = float.NegativeInfinity;
        public float PeakUntil = float.NegativeInfinity;
        public float TestPeak, TestDrive;
        public int TestReads, TestBlocked;
    }

    private readonly List<Source> sources = new();
    private float testEnd;
    private readonly List<Channel> channels = new();
    private readonly int[] assignments = new int[SingleMic ? 1 : HorizonWaveZones.Length];
    [SerializeField] private bool sideViewControls;
    [SerializeField] private bool enableTiltInput = true;
    [SerializeField] private string preferredTiltPort = "";
    [SerializeField] private Shader projectionMappingShader;
    [SerializeField] private bool enableTwoWallOutput;
    private OceanDrumHeightmapWave wave;
    private ResonanceHorizon.OceanDrumHeightmapWave horizon;
    private bool WholeWave => SingleMic || (horizon && projectionMapper);
    private HorizonZone horizonZone = HorizonZone.All;
    private float horizonStrength = .65f;
    private bool showMeters = true;
    private bool testTilt;
    private float sensorTilt;
    private float lastTiltSample = float.NegativeInfinity;
    private OceanDrumMpu6050 serialTilt;
    private string tiltPortEntry = "";
    private bool editingTiltPort;
    private OceanDrumProjectionMapper projectionMapper;
    private OceanDrumSideViewCamera presentationCamera;
    private OceanDrumTwoWallOutput twoWalls;
    private float lastWallSample = float.NegativeInfinity;
    private float projectionFullWaveDb;
    public bool Manual { get; internal set; }

    private void Awake()
    {
        if (OceanDrumProjectionMapper.RightWallOnly) enableTwoWallOutput = false;
        wave = GetComponent<OceanDrumHeightmapWave>();
        horizon = GetComponent<ResonanceHorizon.OceanDrumHeightmapWave>();
        if (sideViewControls && Camera.main is Camera view)
        {
            presentationCamera = view.gameObject.AddComponent<OceanDrumSideViewCamera>();
            presentationCamera.Initialize(transform.position.y);
            if (projectionMappingShader)
            {
                projectionMapper = view.gameObject.AddComponent<OceanDrumProjectionMapper>();
                projectionMapper.Initialize(view, projectionMappingShader);
                projectionFullWaveDb = Mathf.Clamp(PlayerPrefs.GetFloat(PeakSettingKey, ProjectionFullWaveDb), -48f, -24f);
                if (enableTwoWallOutput && horizon && Display.displays.Length >= 3)
                {
                    twoWalls = gameObject.AddComponent<OceanDrumTwoWallOutput>();
                    twoWalls.Initialize(view, horizon, projectionMapper, projectionMappingShader);
                    horizon.motionSource = ResonanceHorizon.OceanDrumHeightmapWave.MotionSource.Calibrated;
                }
            }
        }
        if (sideViewControls && enableTiltInput)
        {
            serialTilt = new OceanDrumMpu6050();
            tiltPortEntry = preferredTiltPort;
            serialTilt.SelectPort(preferredTiltPort);
        }
    }

    private void OnEnable() => RefreshInputs();

    private void RefreshInputs()
    {
        testEnd = 0;
        StopMicrophones();
        devices = Microphone.devices;
        deviceIndex = SingleMic ? Mathf.Max(0, System.Array.IndexOf(devices, PlayerPrefs.GetString(MicKey + "Device"))) : 0;
        for (int attempt = 0; attempt < devices.Length; attempt++)
        {
            int index = (deviceIndex + attempt) % devices.Length;
            string device = devices[index];
            var clip = Microphone.Start(device, true, 2, SampleRate);
            if (!clip) continue;
            if (clip.frequency != SampleRate)
            {
                Microphone.End(device);
                Destroy(clip);
                continue;
            }
            var source = new Source
            {
                Name = device,
                Clip = clip,
                Samples = new float[clip.channels * WindowFrames]
            };
            sources.Add(source);
            for (int i = 0; i < clip.channels; i++)
            {
                var channel = new Channel { Source = source, Index = i };
                if (projectionMapper)
                {
                    channel.Filter.InputGainDb = Mathf.Clamp(PlayerPrefs.GetFloat(MicKey + "Gain." + channel.Id, 6f), 0f, 18f);
                    channel.Filter.Wide = PlayerPrefs.GetInt(MicKey + "Wide." + channel.Id) == 1;
                }
                channels.Add(channel);
            }
            if (SingleMic)
            {
                deviceIndex = index;
                break;
            }
        }
        System.Array.Fill(assignments, -1);
        if (SingleMic)
        {
            if (channels.Count > 0)
                assignments[0] = Mathf.Clamp(PlayerPrefs.GetInt(MicKey + "Channel." + devices[deviceIndex]), 0, channels.Count - 1);
            return;
        }
        for (int i = 0; i < assignments.Length; i++)
        {
            if (!projectionMapper) { assignments[i] = i < channels.Count ? i : -1; continue; }
            string saved = PlayerPrefs.GetString(MicKey + "Slot." + i);
            int found = channels.FindIndex(c => c.Id == saved);
            if (found >= 0 && System.Array.IndexOf(assignments, found) < 0) assignments[i] = found;
        }
        // Prefer one channel per USB device before using a second stereo channel.
        for (int pass = 0; pass < 2; pass++)
        for (int i = 0; i < assignments.Length; i++)
        {
            if (assignments[i] >= 0) continue;
            for (int j = 0; j < channels.Count; j++)
            {
                if (System.Array.IndexOf(assignments, j) >= 0) continue;
                if (pass == 0 && System.Array.Exists(assignments, a => a >= 0 && channels[a].Source == channels[j].Source)) continue;
                assignments[i] = j;
                break;
            }
        }
    }

    private void Update()
    {
        foreach (var source in sources)
        {
            if (!Microphone.IsRecording(source.Name)) continue;
            int position = Microphone.GetPosition(source.Name);
            if (position < 0) continue;
            int size = source.Clip.samples;
            int remaining = Mathf.Min((position + size - source.Position) % size, WindowFrames * 4);
            source.Position = position;
            // Keep contiguous audio when rendering both walls takes longer than 50 ms.
            while (remaining > 0)
            {
                int count = Mathf.Min(remaining, WindowFrames);
                if (!source.Clip.GetData(source.Samples, (position + size - remaining) % size)) break;
                remaining -= count;
                foreach (int index in assignments)
                {
                    if (index < 0) continue;
                    var channel = channels[index];
                    if (channel.Source == source) ReadChannel(channel, count);
                }
            }
        }
        if (horizon || sideViewControls)
            UpdatePresentation();
        else if (!Manual && wave && wave.useMics)
            wave.SetInputs(Drive(0), Drive(1), Drive(2), wave.tilt);
    }

    // Supply the current normalized sensor reading on Unity's main thread.
    public void SetSensorTilt01(float value)
    {
        if (!enableTiltInput) return;
        if (float.IsNaN(value) || float.IsInfinity(value))
        {
            lastTiltSample = float.NegativeInfinity;
            return;
        }
        sensorTilt = Mathf.Clamp01(value);
        lastTiltSample = Time.unscaledTime;
    }

    private bool HasLiveTilt => Time.unscaledTime - lastTiltSample <= 1f;
    private float Tilt
    {
        get
        {
            if (!enableTiltInput) return 0f;
            if (testTilt) return 1f;
            if (serialTilt != null && serialTilt.HasSignal) return serialTilt.Tilt01;
            return HasLiveTilt ? sensorTilt : 0f;
        }
    }

    private float WholeWaveLevel()
    {
        if (Manual) return horizonStrength;
        // Keep the original peak response without applying directional weights.
        float peak = 0f;
        for (int i = 0; i < assignments.Length; i++)
            peak = Mathf.Max(peak, Drive(i));
        return 2f * peak;
    }

    private void UpdatePresentation()
    {
        serialTilt?.Update();
        bool mappingKeys = !editingTiltPort && projectionMapper && projectionMapper.HandleKeys();
        if (!editingTiltPort && !mappingKeys) UpdatePresentationKeys();
        bool whole = WholeWave;
        float center = whole ? WholeWaveLevel() : Manual ? TestLevel(HorizonZone.Center) : 2f * Drive(0);
        float left = whole ? center : Manual ? TestLevel(HorizonZone.Left) : 2f * Drive(1);
        float right = whole ? center : Manual ? TestLevel(HorizonZone.Right) : 2f * Drive(2);
        if (horizon)
        {
            if (whole) horizon.SetBaseLevel(center);
            else if (!horizon.tryThreeInputs) horizon.SetMicLevels(left, center, right);
            if (sideViewControls) horizon.SetTiltPlayback(Tilt);
            if (twoWalls && serialTilt != null && serialTilt.HasSignal && serialTilt.HasLeftAxis && serialTilt.SampleTime != lastWallSample)
            {
                lastWallSample = serialTilt.SampleTime;
                horizon.SetDrumMotion(serialTilt.SignedTilt01, 0f);
            }
        }
        else if (wave)
            wave.SetInputs(center * .5f, left * .5f, right * .5f, Tilt);
    }

    private void UpdatePresentationKeys()
    {
#if ENABLE_INPUT_SYSTEM
        var keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.digit0Key.wasPressedThisFrame) SelectHorizonStrength(0f);
            if (keyboard.digit1Key.wasPressedThisFrame) SelectHorizonStrength(.65f);
            if (keyboard.digit2Key.wasPressedThisFrame) SelectHorizonStrength(1.25f);
            if (keyboard.digit3Key.wasPressedThisFrame) SelectHorizonStrength(2f);
            if (keyboard.leftArrowKey.wasPressedThisFrame) SelectHorizonZone(HorizonZone.Left);
            if (keyboard.upArrowKey.wasPressedThisFrame) SelectHorizonZone(HorizonZone.Center);
            if (keyboard.rightArrowKey.wasPressedThisFrame) SelectHorizonZone(HorizonZone.Right);
            if (keyboard.downArrowKey.wasPressedThisFrame) SelectHorizonZone(HorizonZone.All);
            if (keyboard.hKey.wasPressedThisFrame) showMeters = !showMeters;
            if (sideViewControls && enableTiltInput && keyboard.tKey.wasPressedThisFrame) testTilt = !testTilt;
            if (keyboard.cKey.wasPressedThisFrame) CalibrateTilt();
            if (twoWalls && keyboard.lKey.wasPressedThisFrame) serialTilt?.CalibrateLeft();
            if (keyboard.mKey.wasPressedThisFrame) UseLiveInputs();
            if (keyboard.escapeKey.wasPressedThisFrame) EscapePresentation();
        }
#elif ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.Alpha0)) SelectHorizonStrength(0f);
        if (Input.GetKeyDown(KeyCode.Alpha1)) SelectHorizonStrength(.65f);
        if (Input.GetKeyDown(KeyCode.Alpha2)) SelectHorizonStrength(1.25f);
        if (Input.GetKeyDown(KeyCode.Alpha3)) SelectHorizonStrength(2f);
        if (Input.GetKeyDown(KeyCode.LeftArrow)) SelectHorizonZone(HorizonZone.Left);
        if (Input.GetKeyDown(KeyCode.UpArrow)) SelectHorizonZone(HorizonZone.Center);
        if (Input.GetKeyDown(KeyCode.RightArrow)) SelectHorizonZone(HorizonZone.Right);
        if (Input.GetKeyDown(KeyCode.DownArrow)) SelectHorizonZone(HorizonZone.All);
        if (Input.GetKeyDown(KeyCode.H)) showMeters = !showMeters;
        if (sideViewControls && enableTiltInput && Input.GetKeyDown(KeyCode.T)) testTilt = !testTilt;
        if (Input.GetKeyDown(KeyCode.C)) CalibrateTilt();
        if (twoWalls && Input.GetKeyDown(KeyCode.L)) serialTilt?.CalibrateLeft();
        if (Input.GetKeyDown(KeyCode.M)) UseLiveInputs();
        if (Input.GetKeyDown(KeyCode.Escape)) EscapePresentation();
#endif
    }

    private void CalibrateTilt()
    {
        serialTilt?.Calibrate();
        if (twoWalls) horizon.ClearDrumMotion();
    }

    private void EscapePresentation()
    {
        if (presentationCamera && presentationCamera.IsFlying) presentationCamera.StopFlying();
        else Application.Quit();
    }

    private void UseLiveInputs()
    {
        Manual = false;
        testTilt = false;
    }

    private void SelectHorizonStrength(float strength)
    {
        Manual = true;
        horizonStrength = strength;
    }

    private void SelectHorizonZone(HorizonZone zone)
    {
        if (WholeWave) return;
        Manual = true;
        horizonZone = zone;
    }

    private float TestLevel(HorizonZone zone) => horizonZone == HorizonZone.All || horizonZone == zone ? horizonStrength : 0f;

    private void ReadChannel(Channel channel, int count)
    {
        float sum = 0f, energy = 0f;
        int stride = channel.Source.Clip.channels;
        for (int i = 0; i < count; i++)
        {
            float value = channel.Source.Samples[i * stride + channel.Index];
            sum += value;
            energy += value * value;
            channel.Pcm[i] = (short)Mathf.Clamp(Mathf.RoundToInt(value * 32768f), short.MinValue, short.MaxValue);
        }
        float mean = sum / count;
        channel.Db = 20f * Mathf.Log10(Mathf.Max(1e-5f, Mathf.Sqrt(Mathf.Max(0f, energy / count - mean * mean))));
        if (!IsLive(channel))
        {
            channel.Filter.Reset();
            channel.PeakUntil = float.NegativeInfinity;
        }
        channel.Filter.Push(channel.Pcm, count);
        channel.LastUpdate = Time.unscaledTime;
        if (projectionMapper)
        {
            if (!channel.Filter.Passed) channel.PeakUntil = float.NegativeInfinity;
            else if (channel.Filter.FreshMatch && channel.Filter.OutputDb >= projectionFullWaveDb)
                channel.PeakUntil = channel.LastUpdate + .4f;
            if (testEnd > channel.LastUpdate)
            {
                channel.TestPeak = Mathf.Max(channel.TestPeak, channel.Db);
                channel.TestDrive = Mathf.Max(channel.TestDrive, ChannelDrive(channel));
                channel.TestReads++;
                if (channel.Filter.VoiceBlocked) channel.TestBlocked++;
            }
        }
    }

    private static bool IsLive(Channel channel) => Time.unscaledTime - channel.LastUpdate <= .2f;

    private float Drive(int direction)
    {
        int index = assignments[SingleMic ? 0 : direction];
        if (index < 0) return 0f;
        return ChannelDrive(channels[index]);
    }

    private float ChannelDrive(Channel channel)
    {
        if (!IsLive(channel) || !channel.Filter.Passed) return 0f;
        if (projectionMapper && Time.unscaledTime <= channel.PeakUntil) return 1f;
        float ceiling = projectionMapper ? projectionFullWaveDb : FullWaveDb;
        float level = Mathf.InverseLerp(InputFloorDb, ceiling, channel.Filter.OutputDb);
        return Mathf.Pow(level, ResponseExponent);
    }

    private void ChangeProjectionPeak(float delta)
    {
        projectionFullWaveDb = Mathf.Clamp(projectionFullWaveDb + delta, -48f, -24f);
        foreach (var channel in channels) channel.PeakUntil = float.NegativeInfinity;
        PlayerPrefs.SetFloat(PeakSettingKey, projectionFullWaveDb);
        PlayerPrefs.Save();
    }

    private void OnGUI()
    {
        if (horizon || sideViewControls)
        {
            if (!showMeters || (projectionMapper && projectionMapper.IsCalibrating)) return;
            if (projectionMapper)
            {
                Rect area = projectionMapper.HudArea();
                GUI.BeginGroup(area);
                DrawPresentationMeters(area.width);
                GUI.EndGroup();
            }
            else DrawPresentationMeters(Screen.width);
            return;
        }
        float width = Mathf.Min(520f, Screen.width - 24f);
        GUI.Box(new Rect(12f, 12f, width, 168f), GUIContent.none);
        GUI.Label(new Rect(20f, 19f, width - 24f, 21f),
            Manual ? "Manual demo - M: live microphone" : $"Live microphones - {channels.Count} input channels");
        for (int i = 0; i < assignments.Length; i++)
        {
            float y = 43f + i * 28f;
            int index = assignments[i];
            var channel = index >= 0 ? channels[index] : null;
            string reading = channel == null ? "Unassigned" : $"{channel.Source.Name} / Ch {channel.Index + 1}";
            string level = channel != null && IsLive(channel)
                ? $"{channel.Db:F0} dBFS | {Drive(i):P0} | {channel.Filter.Status}"
                : "No live input";
            GUI.Label(new Rect(20f, y, width - 98f, 16f), $"Mic {i + 1}  {reading}");
            GUI.Label(new Rect(75f, y + 13f, width - 150f, 16f), level);
            if (GUI.Button(new Rect(width - 57f, y + 3f, 60f, 20f), "Next"))
                SelectNextChannel(i);
        }
        GUI.Label(new Rect(20f, 143f, width - 116f, 23f), "1-3: test   4: all   0: quiet   M: live   T: tilt   Esc: quit");
        if (GUI.Button(new Rect(width - 77f, 143f, 80f, 23f), "Refresh"))
            RefreshInputs();
    }

    private void DrawPresentationMeters(float availableWidth)
    {
        float width = Mathf.Clamp(availableWidth - 24f, 100f, 460f);
        float contentWidth = width - 12f;
        GUI.Box(new Rect(12f, 12f, width, 186f), GUIContent.none);
        string sceneName = projectionMapper ? "Foam / SixSky  |  " : "";
        GUI.Label(new Rect(18f, 18f, contentWidth, 22f), SingleMic ? "Single mic  |  Whole wave" :
            twoWalls && OceanDrumTwoWallOutput.SharedWave ? "3 mics  |  Whole wave  |  Shared render" :
            WholeWave ? "3 mics  |  Whole wave  |  Strongest input" : $"{sceneName}Microphone inputs ({channels.Count} channels)");
        if (SingleMic)
        {
            string name = sources.Count > 0 ? sources[0].Name : "No input device";
            GUI.Label(new Rect(18f, 88f, contentWidth, 42f), name);
            if (GUI.Button(new Rect(18f, 132f, 115f, 26f), "Next mic") && devices.Length > 0)
            {
                PlayerPrefs.SetString(MicKey + "Device", devices[(deviceIndex + 1) % devices.Length]);
                PlayerPrefs.Save();
                RefreshInputs();
                UseLiveInputs();
            }
            GUI.Label(new Rect(145f, 133f, width - 148f, 23f), devices.Length == 0 ? "Connect mic and Refresh" : $"Device {deviceIndex + 1} / {devices.Length}");
        }
        for (int i = 0; i < assignments.Length; i++)
        {
            float y = 41f + 42f * i;
            int index = assignments[i];
            var channel = index < 0 ? null : channels[index];
            bool live = channel != null && IsLive(channel);
            string device = channel == null ? "Unassigned" : $"{channel.Source.Name} / Ch {channel.Index + 1}";
            string label = WholeWave ? $"Mic {i + 1}  |  {device}" : $"Mic {i + 1} → {HorizonWaveZones[i]}  |  {device}";
            if (SingleMic) label = channel == null ? "No active input" : $"All zones  |  Channel {channel.Index + 1} / {channels.Count}";
            if (testEnd > 0 && channel != null)
                label = channel.TestReads == 0 ? $"Mic {i + 1}: no data" :
                    $"Mic {i + 1}: peak {channel.TestPeak:F0} dB | voice {(float)channel.TestBlocked/channel.TestReads:P0} | wave {channel.TestDrive:P0}";
            GUI.Label(new Rect(18f, y, width - 154f, 18f), label);
            if (projectionMapper && channel != null && GUI.Button(new Rect(width - 122f, y, 64f, 20f), channel.Filter.Wide ? "Wide" : "Drum"))
            {
                channel.Filter.Wide = !channel.Filter.Wide;
                channel.Filter.Reset();
                channel.PeakUntil = float.NegativeInfinity;
                PlayerPrefs.SetInt(MicKey + "Wide." + channel.Id, channel.Filter.Wide ? 1 : 0);
                PlayerPrefs.Save();
                testEnd = 0;
            }
            if ((!SingleMic || channels.Count > 1) && GUI.Button(new Rect(width - 56f, y, 62f, 20f), SingleMic ? "Ch >" : "Next"))
                SelectNextChannel(i);
            string status = live ? $"{channel.Db:F0} dB  |  {Drive(i):P0}  |  {channel.Filter.Status}" : "No live input";
            GUI.Label(new Rect(18f, y + 17f, width - 202f, 20f), status);
            float inputLevel = live ? Mathf.InverseLerp(-80f, 0f, channel.Db) : 0f;
            GUI.HorizontalSlider(new Rect(width - 181f, y + 20f, 72f, 16f), inputLevel, 0f, 1f);
            if (channel != null && projectionMapper)
            {
                if (GUI.Button(new Rect(width - 103f, y + 20f, 28f, 20f), "-")) AdjustMic(channel, -3);
                GUI.Label(new Rect(width - 71f, y + 19f, 50f, 20f), $"+{channel.Filter.InputGainDb:F0} dB");
                if (GUI.Button(new Rect(width - 23f, y + 20f, 29f, 20f), "+")) AdjustMic(channel, 3);
            }
        }
        if (projectionMapper && GUI.Button(new Rect(18f, 170f, 114f, 22f), testEnd == 0 ? "Test 5s" :
            testEnd > Time.unscaledTime ? $"Testing {testEnd-Time.unscaledTime:F1}s" : "Done / Close"))
        {
            if (testEnd > 0) testEnd = 0;
            else
            {
                foreach (var c in channels)
                {
                    c.TestPeak = -100f;
                    c.TestDrive = 0;
                    c.TestReads = c.TestBlocked = 0;
                }
                testEnd = Time.unscaledTime + 5f;
            }
        }
        if (GUI.Button(new Rect(width - 74f, 170f, 80f, 22f), "Refresh"))
            RefreshInputs();

        bool showTiltMeter = sideViewControls && enableTiltInput;
        float controlsHeight = (showTiltMeter ? 174f : 100f) + (projectionMapper ? 26f : 0f);
        GUI.Box(new Rect(12f, 206f, width, controlsHeight + (sideViewControls ? 42f : 0f) + (enableTwoWallOutput ? 22f : 0f)), GUIContent.none);
        GUI.Label(new Rect(18f, 212f, contentWidth, 22f), Manual ? $"Wave input: manual ({horizonZone})" : "Wave input: microphone (first-pass filter)");
        float level = horizon ? horizon.level : wave.level;
        float target = horizon ? horizon.TargetLevel : wave.TargetLevel;
        GUI.Label(new Rect(18f, 235f, contentWidth, 22f), $"Wave strength: {level:F2} / 2  |  Target: {target:F2}");
        GUI.HorizontalSlider(new Rect(18f, 259f, contentWidth, 16f), level, 0f, 2f);
        GUI.Label(new Rect(18f, 278f, contentWidth, 22f), WholeWave ? "0-3: strength   M: live   H: hide" : "0-3: strength   Arrow keys: direction   M: live   H: hide");
        if (showTiltMeter)
        {
            string state = testTilt ? "keyboard test" : serialTilt?.Status ?? "waiting for signal";
            GUI.Label(new Rect(18f, 301f, width - 78f, 22f), state);
            if (GUI.Button(new Rect(width - 56f, 302f, 62f, 20f), "Port")) serialTilt?.NextPort();
            float speed = horizon ? horizon.PlaybackSpeed : wave.Speed;
            string angle = serialTilt != null && serialTilt.HasSignal && !testTilt ? $"{serialTilt.AngleDegrees:F0}°  " : "";
            GUI.Label(new Rect(18f, 323f, contentWidth, 22f), $"Tilt {angle}{Tilt:P0}  |  Speed {speed:F2}x  |  C: zero   T: test");
            GUI.SetNextControlName("Tilt COM port");
            tiltPortEntry = GUI.TextField(new Rect(18f, 346f, 64f, 21f), tiltPortEntry, 8);
            if (GUI.Button(new Rect(88f, 346f, 78f, 21f), "Connect"))
            {
                if (serialTilt != null && serialTilt.SelectPort(tiltPortEntry)) GUI.FocusControl(null);
            }
            editingTiltPort = GUI.GetNameOfFocusedControl() == "Tilt COM port";
        }
        if (projectionMapper)
        {
            float peakRow = showTiltMeter ? 372f : 303f;
            GUI.Label(new Rect(18f, peakRow, width - 148f, 22f), $"Wave max at {projectionFullWaveDb:F0} dBFS (drum band)");
            if (GUI.Button(new Rect(width - 111f, peakRow, 54f, 22f), "Gain +")) ChangeProjectionPeak(-2f);
            if (GUI.Button(new Rect(width - 52f, peakRow, 54f, 22f), "Gain -")) ChangeProjectionPeak(2f);
        }
        if (sideViewControls)
        {
            GUI.Label(new Rect(18f, 202f + controlsHeight, contentWidth, 22f), "F: fly   WASD: move   Space / Shift: up / down");
            GUI.Label(new Rect(18f, 222f + controlsHeight, contentWidth, 22f), projectionMapper
                ? "Right drag: orbit   R: reset view   P: mapping"
                : "Right drag: orbit   R: reset view");
        }
        if (enableTwoWallOutput)
        {
            string direction = serialTilt != null && serialTilt.HasLeftAxis ? "tilt ready" : "L: set left tilt";
            GUI.Label(new Rect(18f, 242f + controlsHeight, contentWidth, 22f), twoWalls
                ? $"{projectionMapper.SelectedWallName} preview  |  Tab: wall  F8: swap  |  {direction}"
                : "Two walls require the laptop and two extended displays");
        }
    }

    private void SelectNextChannel(int direction)
    {
        testEnd = 0;
        if (SingleMic)
        {
            if (channels.Count == 0) return;
            assignments[0] = (assignments[0] + 1) % channels.Count;
            PlayerPrefs.SetInt(MicKey + "Channel." + devices[deviceIndex], assignments[0]);
            PlayerPrefs.Save();
            UseLiveInputs();
            return;
        }
        if (projectionMapper && channels.Count > 0)
        {
            int next = (assignments[direction] + 1) % channels.Count;
            int other = System.Array.IndexOf(assignments, next);
            if (other >= 0) assignments[other] = assignments[direction];
            assignments[direction] = next;
            for (int i = 0; i < assignments.Length; i++)
                if (assignments[i] >= 0) PlayerPrefs.SetString(MicKey + "Slot." + i, channels[assignments[i]].Id);
                else PlayerPrefs.DeleteKey(MicKey + "Slot." + i);
            PlayerPrefs.Save();
            return;
        }
        for (int index = assignments[direction] + 1; index < channels.Count; index++)
        {
            if (System.Array.IndexOf(assignments, index) >= 0) continue;
            assignments[direction] = index;
            return;
        }
        assignments[direction] = -1;
    }

    private static void AdjustMic(Channel channel, int delta)
    {
        channel.Filter.InputGainDb = Mathf.Clamp(channel.Filter.InputGainDb + delta, 0f, 18f);
        channel.Filter.Reset();
        channel.PeakUntil = float.NegativeInfinity;
        PlayerPrefs.SetFloat(MicKey + "Gain." + channel.Id, channel.Filter.InputGainDb);
        PlayerPrefs.Save();
    }

    private void OnDisable()
    {
        serialTilt?.Dispose();
        StopMicrophones();
    }

    private void StopMicrophones()
    {
        foreach (var source in sources)
        {
            Microphone.End(source.Name);
            Destroy(source.Clip);
        }
        sources.Clear();
        channels.Clear();
    }
}
