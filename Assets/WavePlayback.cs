using UnityEngine;
using UnityEngine.Formats.Alembic.Importer;

[RequireComponent(typeof(AlembicStreamPlayer))]
[DisallowMultipleComponent]
public sealed class WavePlayback : MonoBehaviour
{
    [SerializeField, Min(0f)] private float playbackSpeed = 1f;
    [SerializeField] private OceanDrumMicMeter microphoneMeter;
    [SerializeField, Min(1f)] private float loudHeightMultiplier = 2.2f;
    [SerializeField, Min(1f)] private float loudPlaybackMultiplier = 1f;
    [SerializeField, Range(0f, 0.95f)] private float minimumInputLevel = 0.15f;
    [SerializeField] private bool reverseAtLoopEnds;

    private AlembicStreamPlayer stream;
    private Vector3 originalScale;
    private float heightEnvelope;
    private float playbackPhase;

    private void Awake()
    {
        stream = GetComponent<AlembicStreamPlayer>();
        stream.CurrentTime = 0f;
        originalScale = transform.localScale;
    }

    private void Update()
    {
        if (microphoneMeter)
        {
            float level = microphoneMeter.isActiveAndEnabled ? microphoneMeter.Level : 0f;
            float target = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(minimumInputLevel, 1f, level));
            float responseSeconds = target > heightEnvelope ? 0.25f : 0.85f;
            heightEnvelope = Mathf.Lerp(heightEnvelope, target, 1f - Mathf.Exp(-Time.deltaTime / responseSeconds));

            Vector3 scale = originalScale;
            scale.y *= Mathf.Lerp(1f, loudHeightMultiplier, heightEnvelope);
            transform.localScale = scale;
        }

        float duration = stream.Duration;
        if (duration <= 0f)
            return;

        float speed = playbackSpeed * Mathf.Lerp(1f, loudPlaybackMultiplier, heightEnvelope);
        if (reverseAtLoopEnds)
        {
            playbackPhase = Mathf.Repeat(playbackPhase + Time.deltaTime * speed, 2f * duration);
            stream.CurrentTime = Mathf.PingPong(playbackPhase, duration);
        }
        else
        {
            stream.CurrentTime = Mathf.Repeat(stream.CurrentTime + Time.deltaTime * speed, duration);
        }
    }

    private void OnDisable()
    {
        heightEnvelope = 0f;
        if (stream && microphoneMeter)
            transform.localScale = originalScale;
    }
}
