using UnityEngine;

// Works on 48 kHz PCM blocks from OceanDrumMicMeter.
internal sealed class OceanDrumFirstPassFilter
{
    private const int Downsample = 6;
    private const int AnalysisRate = 8000;
    private const int WindowSize = 320;
    // About -81 dBFS at the analysis rate.
    private const float MinimumRms = .00009f;
    private const int RequiredWindows = 5;
    private const int VoiceHoldWindows = 8;
    private const int ReleaseWindows = 12;
    private const float MinimumBandShare = .70f;
    private const float MinimumRollBandDb = -60f;
    private const int QuietWindowCount = 15;
    private const int RequiredQuietWindows = 6;
    private const float QuietBandShare = .76f;
    private const float QuietBandMinDb = -73f;
    private const float QuietBandMaxDb = -56f;
    private static readonly float[] BandCoefficients = CreateBandCoefficients();
    private static readonly float[] WindowWeights = CreateWindowWeights();
    private readonly float[] window = new float[WindowSize];
    private int samplesInWindow;
    private int samplesInGroup;
    private int groupSum;
    private int continuousWindows;
    private int voiceHold;
    private int outputHold;
    private int quietHistory;
    private int quietMatches;
    private double rawSum, rawSquares;
    public bool Wide { get; set; }
    public bool VoiceBlocked => voiceHold > 0;

    public bool Passed => outputHold > 0;
    public float InputGainDb { get; set; }
    public float Score => Mathf.Clamp01((float)continuousWindows / RequiredWindows);
    public float DrumBandDb { get; private set; } = -100f;
    public float OutputDb { get; private set; } = -100f;
    public bool QuietOutput { get; private set; }
    public bool FreshMatch { get; private set; }
    public string Status { get; private set; } = "Quiet";

    public void Push(short[] samples, int count)
    {
        for (int i = 0; i < count; i++)
        {
            if (Wide)
            {
                double sample = samples[i] / 32768.0;
                rawSum += sample;
                rawSquares += sample * sample;
            }
            groupSum += samples[i];
            if (++samplesInGroup < Downsample) continue;
            window[samplesInWindow++] = groupSum / (32768f * Downsample);
            samplesInGroup = 0;
            groupSum = 0;
            if (samplesInWindow < WindowSize) continue;
            AnalyzeWindow();
            rawSum = rawSquares = 0;
            samplesInWindow = 0;
        }
    }

    private void AnalyzeWindow()
    {
        float mean = 0f;
        foreach (float value in window) mean += value;
        mean /= WindowSize;

        float energy = 0f;
        for (int i = 0; i < WindowSize; i++)
        {
            window[i] -= mean;
            energy += window[i] * window[i];
        }

        float gain = Mathf.Pow(10f, InputGainDb / 20f);
        bool audible = energy * gain * gain >= MinimumRms * MinimumRms * WindowSize;
        if (audible && HasVoicePeriod()) voiceHold = VoiceHoldWindows;
        else if (voiceHold > 0) voiceHold--;

        // Keep the same voice detector, but measure the full 48 kHz signal
        // before downsampling for microphones that mainly pick up bead hiss.
        float bandShare = !Wide && audible ? GetBandShare() : 0f;
        float bandRms = Mathf.Sqrt(energy * bandShare / WindowSize);
        if (Wide)
        {
            const int count = WindowSize * Downsample;
            double average = rawSum / count;
            bandRms = Mathf.Sqrt(Mathf.Max(0f, (float)(rawSquares / count - average * average)));
            audible = bandRms * gain >= MinimumRms;
        }
        DrumBandDb = 20f * Mathf.Log10(Mathf.Max(1e-5f, bandRms * gain));
        bool matches = voiceHold == 0 && (Wide ? DrumBandDb >= QuietBandMinDb :
            DrumBandDb >= MinimumRollBandDb && bandShare >= MinimumBandShare);
        bool quietMatch = !Wide && voiceHold == 0 && bandShare >= (InputGainDb > 0 ? MinimumBandShare : QuietBandShare)
            && DrumBandDb >= QuietBandMinDb && DrumBandDb <= QuietBandMaxDb;
        if (voiceHold > 0)
        {
            continuousWindows = 0;
            outputHold = 0;
            quietHistory = quietMatches = 0;
        }
        else if (matches) continuousWindows = Mathf.Min(continuousWindows + 1, RequiredWindows + 2);
        else continuousWindows = Mathf.Max(0, continuousWindows - 1);

        quietMatches -= (quietHistory >> (QuietWindowCount - 1)) & 1;
        quietMatches += quietMatch ? 1 : 0;
        quietHistory = ((quietHistory << 1) | (quietMatch ? 1 : 0)) & ((1 << QuietWindowCount) - 1);
        bool strongPass = matches && continuousWindows >= (Wide ? 3 : RequiredWindows);
        bool quietPass = quietMatch && quietMatches >= (InputGainDb > 0 ? 4 : RequiredQuietWindows)
            && (!Passed || QuietOutput || InputGainDb > 0);
        FreshMatch = strongPass || quietPass;
        if (FreshMatch)
        {
            outputHold = ReleaseWindows;
            OutputDb = DrumBandDb;
            QuietOutput = !strongPass;
        }
        else if (outputHold > 0)
        {
            outputHold--;
            OutputDb -= .5f;
        }
        if (!Passed) OutputDb = -100f;
        Status = voiceHold > 0 ? "Voice-like: blocked"
            : strongPass ? "Passed"
            : quietPass ? "Passed: soft roll"
            : Passed ? "Passed: releasing"
            : quietMatch ? "Checking soft roll"
            : !audible ? "Quiet"
            : !matches ? (Wide ? "Low input" : "Outside drum band")
            : "Checking duration";
    }

    private float GetBandShare()
    {
        float energy = 0f;
        for (int i = 0; i < WindowSize; i++)
        {
            window[i] *= WindowWeights[i];
            energy += window[i] * window[i];
        }
        if (energy <= 0f) return 0f;

        float bandPower = 0f;
        foreach (float coefficient in BandCoefficients)
        {
            float previous = 0f, older = 0f;
            foreach (float sample in window)
            {
                float current = sample + coefficient * previous - older;
                older = previous;
                previous = current;
            }
            bandPower += previous * previous + older * older - coefficient * previous * older;
        }
        return Mathf.Clamp01(2f * bandPower / (WindowSize * energy));
    }

    private static float[] CreateBandCoefficients()
    {
        // At 8 kHz, each bin is 25 Hz. Use 200 Hz through 2375 Hz.
        const int first = 8, end = 96;
        var coefficients = new float[end - first];
        for (int bin = first; bin < end; bin++)
            coefficients[bin - first] = 2f * Mathf.Cos(2f * Mathf.PI * bin / WindowSize);
        return coefficients;
    }

    private static float[] CreateWindowWeights()
    {
        var weights = new float[WindowSize];
        for (int i = 0; i < weights.Length; i++)
            weights[i] = .5f - .5f * Mathf.Cos(2f * Mathf.PI * i / (weights.Length - 1));
        return weights;
    }

    private bool HasVoicePeriod()
    {
        for (int lag = AnalysisRate / 400; lag <= AnalysisRate / 80; lag++)
        {
            float cross = 0f, firstEnergy = 0f, secondEnergy = 0f;
            for (int i = lag; i < WindowSize; i++)
            {
                float first = window[i - lag], second = window[i];
                cross += first * second;
                firstEnergy += first * first;
                secondEnergy += second * second;
            }
            if (cross > .72f * Mathf.Sqrt(firstEnergy * secondEnergy)) return true;
        }
        return false;
    }

    public void Reset()
    {
        rawSum = rawSquares = 0;
        samplesInWindow = samplesInGroup = groupSum = continuousWindows = voiceHold = outputHold = 0;
        quietHistory = quietMatches = 0;
        QuietOutput = false;
        FreshMatch = false;
        DrumBandDb = OutputDb = -100f;
        Status = "Quiet";
    }
}
