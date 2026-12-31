using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace UI
{
    internal sealed class RezonePieceTint : System.IDisposable
    {
        private sealed class GraphicState
        {
            internal Material Original;
            internal Material Applied;
            internal Color OriginalColor;
            internal Color AppliedColor;
            internal bool TintVertexColor;
        }

        private readonly Dictionary<Renderer, Material[]> _renderers = new Dictionary<Renderer, Material[]>();
        private readonly Dictionary<UnityEngine.UI.Graphic, GraphicState> _graphics = new Dictionary<UnityEngine.UI.Graphic, GraphicState>();
        private readonly Dictionary<Material, Material> _meshMaterials = new Dictionary<Material, Material>();
        private readonly Dictionary<Material, Material> _particleMaterials = new Dictionary<Material, Material>();
        private readonly Dictionary<Material, Material> _graphicMaterials = new Dictionary<Material, Material>();
        private readonly Dictionary<Material, Material> _fontMaterials = new Dictionary<Material, Material>();
        private readonly List<Renderer> _rendererBuffer = new List<Renderer>();
        private readonly List<UnityEngine.UI.Graphic> _graphicBuffer = new List<UnityEngine.UI.Graphic>();
        private readonly Color _tint;
        private const float PieceTintStrength = 0.2f;
        private const float BuildingTintStrength = 0.75f;
        private const float TileTintStrength = 0.65f;
        private readonly Dictionary<Material, Material> _emptyTileMaterials = new Dictionary<Material, Material>();
        private readonly Dictionary<Material, Material> _buildingMaterials = new Dictionary<Material, Material>();
        private readonly Dictionary<Material, Material> _tileMaterials = new Dictionary<Material, Material>();
        private readonly Shader _meshShader;
        private readonly Shader _graphicShader;
        private readonly Color _authoredColor;

        internal RezonePieceTint(Color tint, Shader meshShader, Shader graphicShader)
        {
            _authoredColor = tint;
            _tint = tint.maxColorComponent < 0.01f ? new Color(0.24f, 0.24f, 0.24f, 1f) : tint;
            _meshShader = meshShader;
            _graphicShader = graphicShader;
        }

        internal void ApplyTile(GameObject root, bool empty) => ApplyVisuals(root, true, empty);
        internal void Apply(GameObject root) => ApplyVisuals(root, false);

        private void ApplyVisuals(GameObject root, bool tile, bool empty = false)
        {
            if (root == null) return;
            if (_meshShader != null && _meshShader.isSupported)
            {
                bool building = !tile && (root.TryGetComponent<Gameplay.TowerController>(out _) ||
                    (root.TryGetComponent(out Gameplay.BoardPieceDefinition piece) &&
                    (piece.Kind == Gameplay.BoardPieceKind.Tower || piece.Kind == Gameplay.BoardPieceKind.Stadium || piece.Kind == Gameplay.BoardPieceKind.ParkingStructure)));
                _rendererBuffer.Clear();
                root.GetComponentsInChildren(true, _rendererBuffer);
                foreach (Renderer renderer in _rendererBuffer)
                {
                    bool particle = renderer is ParticleSystemRenderer;
                    if (!(renderer is MeshRenderer || renderer is SkinnedMeshRenderer || particle) || _renderers.ContainsKey(renderer)) continue;
                    Material[] original = renderer.sharedMaterials;
                    if (original.Length == 0) continue;
                    var tinted = new Material[original.Length];
                    bool changed = false;
                    for (int i = 0; i < original.Length; i++)
                    {
                        Material slot = original[i];
                        if (slot == null || (!slot.HasProperty("_BaseColor") && !slot.HasProperty("_Color"))) { tinted[i] = slot; continue; }
                        tinted[i] = MeshMaterial(slot, particle, tile, building && !particle, empty);
                        changed = true;
                    }
                    if (!changed) continue;
                    _renderers.Add(renderer, original);
                    renderer.sharedMaterials = tinted;
                }
            }

            _graphicBuffer.Clear();
            root.GetComponentsInChildren(true, _graphicBuffer);
            foreach (UnityEngine.UI.Graphic graphic in _graphicBuffer)
            {
                if (_graphics.ContainsKey(graphic)) continue;
                if (graphic is TMPro.TMP_Text text)
                {
                    Material original = text.fontSharedMaterial;
                    if (original != null)
                    {
                        var state = new GraphicState { Original = original, Applied = FontMaterial(original), OriginalColor = text.color, AppliedColor = Tint(text.color), TintVertexColor = true };
                        _graphics.Add(text, state);
                        text.fontSharedMaterial = state.Applied;
                        text.color = state.AppliedColor;
                    }
                }
                else if (_graphicShader != null && _graphicShader.isSupported && (graphic is UnityEngine.UI.Image || graphic is UnityEngine.UI.RawImage))
                {
                    Material original = graphic.material;
                    if (original == null) continue;
                    Material applied = GraphicMaterial(original);
                    _graphics.Add(graphic, new GraphicState { Original = original, Applied = applied });
                    graphic.material = applied;
                }
            }
        }

        private Material MeshMaterial(Material original, bool particle, bool tile, bool building, bool empty)
        {
            var cache = empty ? _emptyTileMaterials : tile ? _tileMaterials : particle ? _particleMaterials : building ? _buildingMaterials : _meshMaterials;
            if (cache.TryGetValue(original, out Material cached)) return cached;
            var material = new Material(original) { shader = _meshShader, name = original.name + " (Rezone)", hideFlags = HideFlags.HideAndDontSave };
            material.SetFloat("_TintStrength", empty ? 1f : tile ? TileTintStrength : building ? BuildingTintStrength : PieceTintStrength);
            material.SetFloat("_FlatZoneColor", empty ? 1f : 0f);
            string texture = original.HasProperty("_BaseMap") ? "_BaseMap" : "_MainTex";
            if (original.HasProperty(texture))
            {
                material.SetTexture("_BaseMap", original.GetTexture(texture));
                material.SetTextureScale("_BaseMap", original.GetTextureScale(texture));
                material.SetTextureOffset("_BaseMap", original.GetTextureOffset(texture));
            }
            material.SetColor("_BaseColor", original.GetColor(original.HasProperty("_BaseColor") ? "_BaseColor" : "_Color"));
            material.SetColor("_ZoneColor", empty ? _authoredColor : _tint);
            material.SetFloat("_RezoneLit", original.shader.name.EndsWith("/Lit", System.StringComparison.Ordinal) ? 1f : 0f);
            material.SetFloat("_VertexTint", particle ? 1f : 0f);
            bool transparent = original.renderQueue >= (int)RenderQueue.Transparent;
            material.SetOverrideTag("RenderType", transparent ? "Transparent" : original.GetTag("RenderType", false, "Opaque"));
            material.SetFloat("_SrcBlend", Read(original, "_SrcBlend", transparent ? (float)BlendMode.SrcAlpha : (float)BlendMode.One));
            material.SetFloat("_DstBlend", Read(original, "_DstBlend", transparent ? (float)BlendMode.OneMinusSrcAlpha : (float)BlendMode.Zero));
            material.SetFloat("_ZWrite", Read(original, "_ZWrite", transparent ? 0f : 1f));
            material.SetFloat("_Cull", Read(original, "_Cull", (float)CullMode.Back));
            material.SetFloat("_AlphaClip", Read(original, "_AlphaClip", 0f));
            material.SetFloat("_Cutoff", Read(original, "_Cutoff", 0.5f));
            material.SetShaderPassEnabled("ShadowCaster", !transparent && original.GetShaderPassEnabled("ShadowCaster"));
            material.renderQueue = original.renderQueue;
            cache.Add(original, material);
            return material;
        }

        private Material GraphicMaterial(Material original)
        {
            if (_graphicMaterials.TryGetValue(original, out Material cached)) return cached;
            var material = new Material(original) { shader = _graphicShader, name = original.name + " (Rezone)", hideFlags = HideFlags.HideAndDontSave };
            material.SetColor("_ZoneColor", _tint);
            material.SetFloat("_RezoneZTest", original.renderQueue >= (int)RenderQueue.Overlay - 10 ? (float)CompareFunction.Always : (float)CompareFunction.LessEqual);
            material.renderQueue = original.renderQueue;
            _graphicMaterials.Add(original, material);
            return material;
        }

        private Material FontMaterial(Material original)
        {
            if (_fontMaterials.TryGetValue(original, out Material cached)) return cached;
            var material = new Material(original) { name = original.name + " (Rezone)", hideFlags = HideFlags.HideAndDontSave };
            if (material.HasProperty("_OutlineColor")) material.SetColor("_OutlineColor", Tint(material.GetColor("_OutlineColor")));
            if (material.HasProperty("_UnderlayColor")) material.SetColor("_UnderlayColor", Tint(material.GetColor("_UnderlayColor")));
            _fontMaterials.Add(original, material);
            return material;
        }

        private static float Read(Material material, string name, float fallback) => material.HasProperty(name) ? material.GetFloat(name) : fallback;
        private static float Luminance(Color color) => 0.2126f * color.r + 0.7152f * color.g + 0.0722f * color.b;
        private Color Tint(Color source)
        {
            float luma = Luminance(source);
            return Color.Lerp(source, new Color(_tint.r * luma, _tint.g * luma, _tint.b * luma, source.a), PieceTintStrength);
        }

        public void Dispose()
        {
            foreach (var entry in _renderers)
                if (entry.Key != null) entry.Key.sharedMaterials = entry.Value;
            foreach (var entry in _graphics)
            {
                if (entry.Key == null) continue;
                GraphicState state = entry.Value;
                if (entry.Key is TMPro.TMP_Text text)
                {
                    if (text.fontSharedMaterial == state.Applied) text.fontSharedMaterial = state.Original;
                    if (state.TintVertexColor && text.color == state.AppliedColor) text.color = state.OriginalColor;
                }
                else if (entry.Key.material == state.Applied) entry.Key.material = state.Original;
            }
            _renderers.Clear();
            _graphics.Clear();
            Release(_meshMaterials);
            Release(_buildingMaterials);
            Release(_tileMaterials);
            Release(_emptyTileMaterials);
            Release(_particleMaterials);
            Release(_graphicMaterials);
            Release(_fontMaterials);
        }

        private static void Release(Dictionary<Material, Material> materials)
        {
            foreach (Material material in materials.Values)
                if (Application.isPlaying) Object.Destroy(material); else Object.DestroyImmediate(material);
            materials.Clear();
        }
    }
}
