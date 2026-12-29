using UnityEngine;
using UnityEngine.Rendering;

namespace Gameplay
{
    [RequireComponent(typeof(LineRenderer))]
    internal sealed class StadiumPulseEffect : MonoBehaviour
    {
        private const int Samples = 9;
        private const int StreakCount = 9;
        private const float TravelSeconds = 0.16f;
        private const float FadeSeconds = 0.12f;
        private const float StaggerSeconds = 0.008f;
        private const float MaxDelay = 3f * StaggerSeconds;
        private static readonly Color32 Gold = new Color32(255, 209, 56, 255);
        private static readonly Color32 PaleGold = new Color32(255, 234, 147, 255);

        private readonly LineRenderer[] _streaks = new LineRenderer[StreakCount];
        private readonly Vector3[] _spreadOffsets = new Vector3[StreakCount];
        private Vector3 _origin;
        private Vector3 _destination;
        private float _boardScale;
        private float _elapsed;

        internal static StadiumPulseEffect Spawn(Vector3 origin, Vector3 destination, float boardScale, Material material)
        {
            var effect = new GameObject("Stadium Strike", typeof(StadiumPulseEffect));
            var pulse = effect.GetComponent<StadiumPulseEffect>();
            pulse._origin = origin;
            pulse._destination = destination;
            pulse._boardScale = boardScale;

            Vector3 along = Vector3.ProjectOnPlane(destination - origin, Vector3.up).normalized;
            Vector3 across = along == Vector3.zero ? Vector3.right : Vector3.Cross(Vector3.up, along);
            var taper = AnimationCurve.Linear(0f, 0.25f, 1f, 1f);

            for (int i = 0; i < StreakCount; i++)
            {
                LineRenderer line;
                if (i == 0)
                {
                    line = effect.GetComponent<LineRenderer>();
                }
                else
                {
                    var streak = new GameObject("Streak", typeof(LineRenderer));
                    streak.transform.SetParent(effect.transform, false);
                    line = streak.GetComponent<LineRenderer>();
                    float angle = (i - 1) * (2f * Mathf.PI / (StreakCount - 1));
                    pulse._spreadOffsets[i] = (across * (0.38f * Mathf.Cos(angle)) +
                        Vector3.up * (0.31f * Mathf.Sin(angle))) * boardScale;
                }

                pulse._streaks[i] = line;
                line.sharedMaterial = material;
                line.useWorldSpace = true;
                line.positionCount = Samples;
                line.numCapVertices = 3;
                line.widthCurve = taper;
                line.shadowCastingMode = ShadowCastingMode.Off;
                line.receiveShadows = false;
            }

            pulse.DrawAt(0f);
            return pulse;
        }

        private void Update()
        {
            _elapsed += Time.deltaTime;
            if (_elapsed >= TravelSeconds + FadeSeconds + MaxDelay)
            {
                Destroy(gameObject);
                return;
            }
            DrawAt(_elapsed);
        }

        private void DrawAt(float elapsed)
        {
            for (int streak = 0; streak < StreakCount; streak++)
            {
                var line = _streaks[streak];
                bool isCore = streak == 0;
                float age = elapsed - (isCore ? 0f : (1 + (streak - 1) % 3) * StaggerSeconds);
                line.enabled = age > 0f && age < TravelSeconds + FadeSeconds;
                if (!line.enabled) continue;

                float travel = Mathf.Clamp01(age / TravelSeconds);
                float fade = Mathf.Clamp01((age - TravelSeconds) / FadeSeconds);
                float tailLength = isCore ? 0.48f : (streak % 2 == 0 ? 0.24f : 0.34f);
                float tail = Mathf.Lerp(Mathf.Max(0f, travel - tailLength), 1f, fade);
                line.widthMultiplier = (isCore ? 0.11f : 0.075f) * (1f - fade) * _boardScale;

                Color tip = isCore || streak % 2 == 0 ? Gold : PaleGold;
                tip.a = (isCore ? 1f : 0.84f) * (1f - fade);
                line.endColor = tip;
                tip.a *= 0.2f;
                line.startColor = tip;

                for (int sample = 0; sample < Samples; sample++)
                {
                    float t = Mathf.Lerp(tail, travel, sample / (Samples - 1f));
                    float arc = t * (1f - t);
                    Vector3 position = Vector3.Lerp(_origin, _destination, t);
                    position += (Vector3.up * (1.6f * _boardScale) + 4f * _spreadOffsets[streak]) * arc;
                    line.SetPosition(sample, position);
                }
            }
        }
    }
}
