using UnityEngine;
using UnityEngine.Rendering;

namespace Gameplay
{
    [RequireComponent(typeof(LineRenderer))]
    internal sealed class StadiumPulseEffect : MonoBehaviour
    {
        private const int Samples = 7;
        private const float TravelSeconds = 0.12f;
        private const float FadeSeconds = 0.10f;
        private static readonly Color32 Gold = new Color32(255, 209, 56, 255);

        private LineRenderer _line;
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
            pulse._line = effect.GetComponent<LineRenderer>();
            pulse._line.sharedMaterial = material;
            pulse._line.useWorldSpace = true;
            pulse._line.positionCount = Samples;
            pulse._line.numCapVertices = 3;
            pulse._line.widthCurve = AnimationCurve.Linear(0f, 0.35f, 1f, 1f);
            pulse._line.shadowCastingMode = ShadowCastingMode.Off;
            pulse._line.receiveShadows = false;
            pulse.DrawAt(0f);
            return pulse;
        }

        private void Update()
        {
            _elapsed += Time.deltaTime;
            if (_elapsed >= TravelSeconds + FadeSeconds)
            {
                Destroy(gameObject);
                return;
            }
            DrawAt(_elapsed);
        }

        private void DrawAt(float elapsed)
        {
            float travel = Mathf.Clamp01(elapsed / TravelSeconds);
            float fade = Mathf.Clamp01((elapsed - TravelSeconds) / FadeSeconds);
            float head = travel;
            float tail = Mathf.Lerp(Mathf.Max(0f, travel - 0.38f), 1f, fade);
            _line.widthMultiplier = (0.055f + 0.025f * Mathf.Sin(fade * Mathf.PI)) * (1f - fade) * _boardScale;
            Color tip = Gold;
tip.a = 1f - fade;
            _line.endColor = tip;
            tip.a *= 0.2f;
            _line.startColor = tip;

            for (int i = 0; i < Samples; i++)
            {
                float t = Mathf.Lerp(tail, head, i / (Samples - 1f));
                Vector3 position = Vector3.Lerp(_origin, _destination, t);
                position.y += t * (1f - t) * 1.1f * _boardScale;
                _line.SetPosition(i, position);
            }
        }
    }
}
