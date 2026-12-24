using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Gameplay
{
    internal sealed class ParkingCarDeparture : MonoBehaviour
    {
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private readonly Dictionary<Material, Material> _fadeMaterials = new Dictionary<Material, Material>();
        private Vector3 _start;
        private Vector3 _control;
        private Vector3 _destination;
        private Vector3 _startScale;
        private Quaternion _startRotation;
        private Vector3 _startDirection;
        private float _duration;
        private float _elapsed;

        internal void Begin(Vector3 destination, Vector3 spotForward, float duration)
        {
            _start = transform.position;
            _startScale = transform.localScale;
            _startRotation = transform.rotation;
            _destination = destination;
            _duration = duration;

            Vector3 towardCenter = _destination - _start;
            _startDirection = Vector3.ProjectOnPlane(spotForward, Vector3.up).normalized;
            // Start in the parking spot's forward direction when it points into the lot.
            _control = Vector3.Dot(_startDirection, towardCenter) > 0f
                ? _start + _startDirection * (towardCenter.magnitude / 3f)
                : Vector3.Lerp(_start, _destination, 0.5f);

            foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
            {
                Material[] materials = renderer.sharedMaterials;
                for (int slot = 0; slot < materials.Length; slot++)
                {
                    Material original = materials[slot];
                    if (original == null || !original.HasProperty(BaseColor) || !original.HasProperty("_Surface")) continue;
                    if (!_fadeMaterials.TryGetValue(original, out Material fade))
                    {
                        fade = new Material(original);
                        fade.SetFloat("_Surface", 1f);
                        fade.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                        fade.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                        fade.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                        fade.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                        fade.SetFloat("_ZWrite", 0f);
                        fade.SetOverrideTag("RenderType", "Transparent");
                        fade.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                        fade.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                        fade.DisableKeyword("_ALPHAMODULATE_ON");
                        fade.SetShaderPassEnabled("ShadowCaster", false);
                        fade.renderQueue = (int)RenderQueue.Transparent;
                        _fadeMaterials.Add(original, fade);
                    }
                    materials[slot] = fade;
                }
                renderer.sharedMaterials = materials;
            }
        }

        private void Update()
        {
            _elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_elapsed / _duration));
            Vector3 entry = Vector3.Lerp(_start, _control, t);
            Vector3 exit = Vector3.Lerp(_control, _destination, t);
            transform.position = Vector3.Lerp(entry, exit, t);
            Vector3 tangent = exit - entry;
            if (_startDirection.sqrMagnitude > 0f && tangent.sqrMagnitude > 0.000001f)
            {
                float yaw = Vector3.SignedAngle(_startDirection, tangent, Vector3.up);
                transform.rotation = Quaternion.AngleAxis(yaw * Mathf.Clamp01(t * 4f), Vector3.up) * _startRotation;
            }

            float remaining = 1f - t;
            transform.localScale = _startScale * remaining;
            foreach (var pair in _fadeMaterials)
            {
                Color color = pair.Key.GetColor(BaseColor);
                color.a *= remaining;
                pair.Value.SetColor(BaseColor, color);
            }
            if (t >= 1f) Destroy(gameObject);
        }

        private void OnDestroy()
        {
            foreach (Material fade in _fadeMaterials.Values) Destroy(fade);
        }
    }
}
