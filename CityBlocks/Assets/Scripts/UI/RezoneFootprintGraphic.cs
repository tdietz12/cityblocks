using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace UI
{
    internal sealed class RezoneFootprintGraphic : MonoBehaviour
    {
        private readonly List<Vector3> _vertices = new List<Vector3>();
        private readonly List<Color> _colors = new List<Color>();
        private readonly List<int> _indices = new List<int>();
        private Mesh _mesh;
        private Material _material;
        private MeshRenderer _renderer;

        internal void Initialize(Shader shader)
        {
            _mesh = new Mesh { name = "Rezone perimeter mesh", hideFlags = HideFlags.HideAndDontSave };
            _mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = gameObject.AddComponent<MeshRenderer>();
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            _renderer.sharedMaterial = _material;
        }

        internal void ClearGeometry()
        {
            _vertices.Clear();
            _colors.Clear();
            _indices.Clear();
        }

        internal void AddEdge(Vector3 a, Vector3 b, float width, Color color)
        {
            Vector3 along = (b - a).normalized * (width * 0.5f);
            Vector3 normal = Vector3.Cross(Vector3.up, along);
            int start = _vertices.Count;
            _vertices.Add(transform.InverseTransformPoint(a - along + normal));
            _vertices.Add(transform.InverseTransformPoint(b + along + normal));
            _vertices.Add(transform.InverseTransformPoint(b + along - normal));
            _vertices.Add(transform.InverseTransformPoint(a - along - normal));
            if (QualitySettings.activeColorSpace == ColorSpace.Linear) color = color.linear;
            for (int i = 0; i < 4; i++) _colors.Add(color);
            _indices.Add(start); _indices.Add(start + 1); _indices.Add(start + 2);
            _indices.Add(start); _indices.Add(start + 2); _indices.Add(start + 3);
        }

        internal void ApplyGeometry()
        {
            _mesh.Clear();
            _mesh.SetVertices(_vertices);
            _mesh.SetColors(_colors);
            _mesh.SetTriangles(_indices, 0);
        }

        internal void Release()
        {
            if (Application.isPlaying) { Destroy(_mesh); Destroy(_material); }
            else { DestroyImmediate(_mesh); DestroyImmediate(_material); }
            _mesh = null;
            _material = null;
        }

        private void OnDestroy() => Release();
    }
}
