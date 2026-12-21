using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class OceanDrumMicMeter : MonoBehaviour
{
    private const int SampleRate = 48000;
    private const uint RingSamples = SampleRate * 2;
    private const int WindowSamples = SampleRate / 20;
    private const int BytesPerSample = sizeof(short);

    [SerializeField] private float quietDb = -55f;
    [SerializeField] private float strongDb = -18f;
    [SerializeField] private bool standaloneRecording;

    public float Level { get; private set; }
    public float InputDb => inputDb;
    public bool IsRecording => recordingId >= 0;
    public event Action<short[], int> SamplesRead;

    private readonly short[] samples = new short[WindowSamples];
    private readonly List<(int id, string name)> devices = new();
    private FMOD.System core;
    private FMOD.Sound buffer;
    private int selected;
    private int recordingId = -1;
    private uint previousPosition;
    private float lastSampleTime;
    private float inputDb = -100f;
    private string status;

    private void OnEnable()
    {
        Refresh();
    }

    private void Refresh()
    {
        StopRecording();
        devices.Clear();
        try
        {
            if (standaloneRecording)
            {
                if (!core.hasHandle())
                {
                    var initialization = FMOD.Factory.System_Create(out core);
                    if (initialization == FMOD.RESULT.OK)
                        initialization = core.init(1, FMOD.INITFLAGS.NORMAL, IntPtr.Zero);
                    if (initialization != FMOD.RESULT.OK)
                    {
                        ReleaseStandaloneCore();
                        status = "FMOD initialization: " + initialization;
                        return;
                    }
                }
            }
            else
            {
                core = FMODUnity.RuntimeManager.CoreSystem;
            }
        }
        catch (Exception error)
        {
            status = "FMOD initialization failed.";
            Debug.LogWarning(error.Message, this);
            return;
        }

        var result = core.getRecordNumDrivers(out int count, out _);
        if (result != FMOD.RESULT.OK)
        {
            status = "FMOD input list: " + result;
            return;
        }

        for (int id = 0; id < count; id++)
        {
            result = core.getRecordDriverInfo(id, out string name, 256, out _, out _, out _, out _, out var state);
            if (result == FMOD.RESULT.OK && (state & FMOD.DRIVER_STATE.CONNECTED) != 0)
                devices.Add((id, name));
        }

        selected = Mathf.Clamp(selected, 0, Mathf.Max(0, devices.Count - 1));
        StartRecording();
    }

    private void StartRecording()
    {
        StopRecording();
        if (devices.Count == 0)
        {
            status = "No input device. Connect the microphone and click Refresh.";
            return;
        }

        var settings = new FMOD.CREATESOUNDEXINFO
        {
            cbsize = Marshal.SizeOf<FMOD.CREATESOUNDEXINFO>(),
            length = RingSamples * BytesPerSample,
            numchannels = 1,
            defaultfrequency = SampleRate,
            format = FMOD.SOUND_FORMAT.PCM16
        };
        var result = core.createSound(IntPtr.Zero, FMOD.MODE.OPENUSER | FMOD.MODE.LOOP_NORMAL, ref settings, out buffer);
        if (result == FMOD.RESULT.OK)
        {
            int id = devices[selected].id;
            result = core.recordStart(id, buffer, true);
            if (result == FMOD.RESULT.OK)
            {
                recordingId = id;
                previousPosition = 0;
                lastSampleTime = Time.unscaledTime;
                status = "Recording";
                return;
            }
        }

        StopRecording();
        status = "FMOD recording: " + result;
    }

    private void Update()
    {
        if (standaloneRecording && core.hasHandle())
            core.update();

        if (recordingId < 0)
            return;

        var result = core.getRecordPosition(recordingId, out uint position);
        if (result != FMOD.RESULT.OK)
        {
            StopRecording();
            status = "FMOD input lost: " + result + ". Click Refresh.";
            return;
        }

        uint available = (position + RingSamples - previousPosition) % RingSamples;
        previousPosition = position;
        if (available > 0)
        {
            uint count = Math.Min(available, (uint)WindowSamples);
            uint start = (position + RingSamples - count) % RingSamples;
            result = buffer.@lock(start * BytesPerSample, count * BytesPerSample,
                out IntPtr first, out IntPtr second, out uint firstBytes, out uint secondBytes);
            if (result == FMOD.RESULT.OK)
            {
                try
                {
                    int firstCount = (int)(firstBytes / BytesPerSample);
                    if (firstBytes > 0)
                        Marshal.Copy(first, samples, 0, firstCount);
                    if (secondBytes > 0)
                        Marshal.Copy(second, samples, firstCount, (int)(secondBytes / BytesPerSample));
                    inputDb = MeasureDb((int)count);
                    lastSampleTime = Time.unscaledTime;
                }
                finally
                {
                    buffer.unlock(first, second, firstBytes, secondBytes);
                }
                SamplesRead?.Invoke(samples, (int)count);
            }
        }

        if (Time.unscaledTime - lastSampleTime > 0.25f)
            inputDb = -100f;

        float target = Mathf.InverseLerp(quietDb, Mathf.Max(quietDb + 1f, strongDb), inputDb);
        float responseSeconds = target > Level ? 0.08f : 0.35f;
        Level = Mathf.Lerp(Level, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime / responseSeconds));
    }

    private float MeasureDb(int count)
    {
        double sum = 0;
        double squares = 0;
        for (int index = 0; index < count; index++)
        {
            double sample = samples[index] / 32768.0;
            sum += sample;
            squares += sample * sample;
        }

        double mean = sum / count;
        double rms = Math.Sqrt(Math.Max(0, squares / count - mean * mean));
        return (float)(20 * Math.Log10(Math.Max(rms, 0.00001)));
    }

    private void OnGUI()
    {
        float width = Mathf.Clamp(Screen.width - 24f, 100f, 460f);
        float contentWidth = width - 12f;
        float buttonWidth = (contentWidth - 4f) * .5f;
        GUI.Box(new Rect(12f, 12f, width, 125f), GUIContent.none);
        GUI.Label(new Rect(18f, 18f, contentWidth, 22f), devices.Count > 0 ? devices[selected].name : "FMOD microphone");
        GUI.Label(new Rect(18f, 42f, contentWidth, 22f), $"{status}   Level {Level:F2}   {inputDb:F1} dBFS");
        GUI.HorizontalSlider(new Rect(18f, 66f, contentWidth, 16f), Level, 0f, 1f);
        if (devices.Count > 1 && GUI.Button(new Rect(18f, 86f, buttonWidth, 24f), "Next microphone"))
        {
            selected = (selected + 1) % devices.Count;
            StartRecording();
        }
        if (GUI.Button(new Rect(22f + buttonWidth, 86f, buttonWidth, 24f), "Refresh"))
            Refresh();
    }

    private void OnDisable()
    {
        StopRecording();
        ReleaseStandaloneCore();
    }

    private void ReleaseStandaloneCore()
    {
        if (standaloneRecording && core.hasHandle())
            core.release();
        core = default;
    }

    private void StopRecording()
    {
        if (recordingId >= 0)
        {
            core.recordStop(recordingId);
            recordingId = -1;
        }
        if (buffer.hasHandle())
        {
            buffer.release();
            buffer = default;
        }
        inputDb = -100f;
        Level = 0f;
    }
}
