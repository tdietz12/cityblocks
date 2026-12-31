using System.Collections.Generic;
using Gameplay;
using UnityEngine;

namespace UI
{
    [RequireComponent(typeof(RectTransform))]
    internal sealed class RezoneOverlayUI : MonoBehaviour
    {
        private sealed class Zone
        {
            internal RezoneDefinition Definition;
            internal readonly List<Vector2Int> Cells = new List<Vector2Int>();
            internal List<Vector2Int> AnchorCells;
            internal RezonePieceTint Tint;
            internal RectTransform Card;
            internal TMPro.TextMeshProUGUI Progress;
            internal int Current = -1;
            internal int Target = -1;
        }

        private static readonly Vector2Int[] Neighbours = { Vector2Int.left, Vector2Int.right, Vector2Int.down, Vector2Int.up };
        private const float RefreshChildrenInterval = 0.20f;
        private const float SafeEdgePadding = 6f;
        private readonly List<Zone> _zones = new List<Zone>();
        private readonly List<Rect> _placedCards = new List<Rect>();
        private RectTransform _rect;
        private RezoneFootprintGraphic _footprint;
        private LevelSession _session;
        private GameController _game;
        private GridController _grid;
        private Canvas _canvas;
        private Camera _boardCamera;
        private UnityEngine.UI.Image _cardSkin;
        private const float CompactCardWidth = 84f;
        private const float CompactCardHeight = 30f;
        private float _nextScan;
        private bool _needsLayout;
        private Rect _lastSafe, _lastRect, _lastCameraRect;
        private Matrix4x4 _lastCameraMatrix, _lastGridMatrix, _lastCanvasMatrix;

        internal void SetCardSkin(UnityEngine.UI.Image skin) => _cardSkin = skin;

        internal void Bind(LevelSession session, GameController game, Canvas canvas, Camera camera,
            TMPro.TMP_FontAsset font, Sprite tower, Sprite score, Sprite breakable, Sprite falling)
        {
            _session = session;
            _game = game;
            _grid = game.grid;
            _canvas = canvas.rootCanvas;
            _boardCamera = camera;
            _rect = (RectTransform)transform;
            Stretch(_rect);
            Shader perimeterShader = Resources.Load<Shader>("RezonePerimeter");
            if (perimeterShader != null && perimeterShader.isSupported)
            {
                var perimeter = new GameObject("Rezone Perimeter");
                perimeter.transform.SetParent(_grid.transform, false);
                _footprint = perimeter.AddComponent<RezoneFootprintGraphic>();
                _footprint.Initialize(perimeterShader);
            }

            // Kept in Resources so Shader.Find stripping cannot remove these variants in player builds.
            Shader meshShader = Resources.Load<Shader>("RezoneMeshTint");
            Shader graphicShader = Resources.Load<Shader>("RezoneGraphicTint");
            if (meshShader == null || !meshShader.isSupported || graphicShader == null || !graphicShader.isSupported)
                Debug.LogWarning("Rezone tint shaders are unavailable. District locks and objective cards still work.", this);

            LevelDefinition definition = session.Definition;
            var tiles = new Dictionary<Vector2Int, GameObject>();
            foreach (GameObject tile in _grid.InstantiatedCells)
                if (tile != null && tile.TryGetComponent(out Cell cell)) tiles[new Vector2Int(cell.col, cell.row)] = tile;
            foreach (RezoneDefinition authored in definition.Rezones)
            {
                var zone = new Zone { Definition = authored };
                for (int row = 0; row < definition.rows; row++)
                    for (int col = 0; col < definition.columns; col++)
                        if (definition.RezoneKeyAt(col, row) == authored.Key && _grid.IsRezoneLocked(col, row))
                            zone.Cells.Add(new Vector2Int(col, row));
                if (zone.Cells.Count == 0) continue;
                zone.AnchorCells = LargestComponent(zone.Cells);
                zone.Tint = new RezonePieceTint(authored.Color, meshShader, graphicShader);
                foreach (Vector2Int coordinate in zone.Cells)
                    if (tiles.TryGetValue(coordinate, out GameObject tile))
                        zone.Tint.ApplyTile(tile, _grid.RezonePieceAt(coordinate.x, coordinate.y) == null);
                Sprite icon;
                switch (authored.Objective.type)
                {
                    case LevelObjectiveType.ReachTowerLevel: icon = tower; break;
                    case LevelObjectiveType.ReachScore: icon = score; break;
                    case LevelObjectiveType.RemoveAllBreakables: icon = breakable; break;
                    default: icon = falling; break;
                }
                BuildCard(zone, font, icon);
                _zones.Add(zone);
            }
            _grid.RezoneChanged += OnZonesChanged;
            _grid.onBoardCleared += OnBoardCleared;
            _needsLayout = true;
            RebuildPerimeter();
            ScanPieces();
            Refresh();
            Layout();
        }

        private void LateUpdate()
        {
            if (_zones.Count == 0 || _grid == null || _game == null) return;
            if (Time.unscaledTime >= _nextScan) ScanPieces();
            Refresh();
            Layout();
        }

        private void ScanPieces()
        {
            foreach (Zone zone in _zones)
                foreach (Vector2Int cell in zone.Cells)
                    zone.Tint.Apply(_grid.RezonePieceAt(cell.x, cell.y));
            _nextScan = Time.unscaledTime + RefreshChildrenInterval;
        }

        private void Refresh()
        {
            bool showCards = _game.state == GameController.GameState.play || _game.state == GameController.GameState.powerUp;
            foreach (Zone zone in _zones)
            {
                if (zone.Card.gameObject.activeSelf != showCards) zone.Card.gameObject.SetActive(showCards);
                LevelObjective objective = zone.Definition.Objective;
                int current = _session.ObjectiveCurrent(objective);
                int target = _session.ObjectiveTarget(objective);
                if (current == zone.Current && target == zone.Target) continue;
                zone.Current = current;
                zone.Target = target;
                zone.Progress.text = ObjectiveCardUI.FormatProgress(current, target);
            }
        }

        private void Layout()
        {
            if (_boardCamera == null || _rect.rect.width <= 0f || _rect.rect.height <= 0f) return;
            Rect safe = Screen.safeArea;
            Matrix4x4 cameraMatrix = _boardCamera.projectionMatrix * _boardCamera.worldToCameraMatrix;
            Matrix4x4 gridMatrix = _grid.transform.localToWorldMatrix;
            Matrix4x4 canvasMatrix = _rect.localToWorldMatrix;
            if (!_needsLayout && safe == _lastSafe && _rect.rect == _lastRect && _boardCamera.pixelRect == _lastCameraRect &&
                cameraMatrix == _lastCameraMatrix && gridMatrix == _lastGridMatrix && canvasMatrix == _lastCanvasMatrix) return;
            _needsLayout = false;
            _lastSafe = safe;
            _lastRect = _rect.rect;
            _lastCameraRect = _boardCamera.pixelRect;
            _lastCameraMatrix = cameraMatrix;
            _lastGridMatrix = gridMatrix;
            _lastCanvasMatrix = canvasMatrix;

            Camera uiCamera = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_rect, safe.min, uiCamera, out Vector2 safeMin) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(_rect, safe.max, uiCamera, out Vector2 safeMax) || safe.width <= 0f || safe.height <= 0f)
            {
                safeMin = _rect.rect.min;
                safeMax = _rect.rect.max;
            }
            Rect allowed = Rect.MinMaxRect(Mathf.Max(_rect.rect.xMin, safeMin.x) + SafeEdgePadding,
                Mathf.Max(_rect.rect.yMin, safeMin.y) + SafeEdgePadding, Mathf.Min(_rect.rect.xMax, safeMax.x) - SafeEdgePadding,
                Mathf.Min(_rect.rect.yMax, safeMax.y) - SafeEdgePadding);
            _placedCards.Clear();
            if (allowed.width <= 0f || allowed.height <= 0f) allowed = _rect.rect;
            foreach (Zone zone in _zones)
            {
                Vector2 anchor = Vector2.zero;
                int count = 0;
                foreach (Vector2Int cell in zone.AnchorCells)
                {
                    Vector3 center = _grid.WorldPosition(cell.x, cell.y);
                    if (!Project(center, uiCamera, out Vector2 p)) continue;
                    anchor += p;
                    count++;
                }
                if (count == 0) { zone.Card.localScale = Vector3.zero; continue; }
                zone.Card.localScale = Vector3.one;
                float width = _cardSkin != null && _cardSkin.rectTransform.rect.width > 0f ? _cardSkin.rectTransform.rect.width : CompactCardWidth;
                Vector2 size = new Vector2(Mathf.Min(allowed.width, width), Mathf.Min(allowed.height, CompactCardHeight));
                Vector2 centerPoint = PlaceCard(anchor / count, size, allowed, _placedCards);
                zone.Card.sizeDelta = size;
                zone.Card.anchoredPosition = centerPoint;
                _placedCards.Add(new Rect(centerPoint - size * 0.5f, size));
            }
        }

        private bool Project(Vector3 worldPosition, Camera uiCamera, out Vector2 point)
        {
            Vector3 pixel = _boardCamera.WorldToScreenPoint(worldPosition);
            point = default;
            return pixel.z > 0f && RectTransformUtility.ScreenPointToLocalPointInRectangle(_rect, pixel, uiCamera, out point);
        }

        private void RebuildPerimeter()
        {
            if (_footprint == null) return;
            _footprint.ClearGeometry();
            foreach (Zone zone in _zones)
                foreach (Vector2Int cell in zone.Cells) AddCellEdges(zone, cell);
            _footprint.ApplyGeometry();
        }

        private void AddCellEdges(Zone zone, Vector2Int cell)
        {
            Vector3 scale = _grid.PieceScale;
            Vector3 center = _grid.WorldPosition(cell.x, cell.y) + Vector3.up * (0.015f * Mathf.Abs(scale.y));
            Vector3 across = Vector3.right * (scale.x * 0.5f);
            Vector3 forward = Vector3.forward * (scale.z * 0.5f);
            Vector3 a = center - across + forward;
            Vector3 b = center + across + forward;
            Vector3 c = center + across - forward;
            Vector3 d = center - across - forward;
            Color edge = Color.Lerp(zone.Definition.Color, Color.white, 0.28f);
            float width = 0.028f * Mathf.Min(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            if (!zone.Cells.Contains(cell + Vector2Int.down)) _footprint.AddEdge(a, b, width, edge);
            if (!zone.Cells.Contains(cell + Vector2Int.right)) _footprint.AddEdge(b, c, width, edge);
            if (!zone.Cells.Contains(cell + Vector2Int.up)) _footprint.AddEdge(c, d, width, edge);
            if (!zone.Cells.Contains(cell + Vector2Int.left)) _footprint.AddEdge(d, a, width, edge);
        }

        internal static List<Vector2Int> LargestComponent(List<Vector2Int> cells)
        {
            var unvisited = new HashSet<Vector2Int>(cells);
            var largest = new List<Vector2Int>();
            foreach (Vector2Int start in cells)
            {
                if (!unvisited.Remove(start)) continue;
                var component = new List<Vector2Int> { start };
                for (int i = 0; i < component.Count; i++)
                    foreach (Vector2Int offset in Neighbours)
                    {
                        Vector2Int next = component[i] + offset;
                        if (unvisited.Remove(next)) component.Add(next);
                    }
                if (component.Count > largest.Count) largest = component;
            }
            return largest;
        }

        internal static Vector2 PlaceCard(Vector2 anchor, Vector2 size, Rect allowed, List<Rect> placed)
        {
            Vector2 half = size * 0.5f;
            Vector2 best = anchor;
            float bestCost = float.PositiveInfinity;
            for (int y = -3; y <= 3; y++)
                for (int x = -3; x <= 3; x++)
                {
                    Vector2 candidate = anchor + new Vector2(x * (size.x + 4f) * 0.5f, y * (size.y + 4f));
                    candidate.x = Mathf.Clamp(candidate.x, allowed.xMin + half.x, allowed.xMax - half.x);
                    candidate.y = Mathf.Clamp(candidate.y, allowed.yMin + half.y, allowed.yMax - half.y);
                    Rect rect = new Rect(candidate - half - Vector2.one * 2f, size + Vector2.one * 4f);
                    float overlap = 0f;
                    foreach (Rect other in placed)
                        overlap += Mathf.Max(0f, Mathf.Min(rect.xMax, other.xMax) - Mathf.Max(rect.xMin, other.xMin)) *
                                   Mathf.Max(0f, Mathf.Min(rect.yMax, other.yMax) - Mathf.Max(rect.yMin, other.yMin));
                    float cost = overlap * 1000f + (candidate - anchor).sqrMagnitude;
                    if (cost >= bestCost) continue;
                    best = candidate;
                    bestCost = cost;
                }
            return best;
        }

        private void BuildCard(Zone zone, TMPro.TMP_FontAsset font, Sprite icon)
        {
            zone.Card = Child("Rezone " + zone.Definition.Rgb.ToString("X6"), _rect);
            zone.Card.anchorMin = zone.Card.anchorMax = _rect.pivot;
            zone.Card.pivot = new Vector2(0.5f, 0.5f);
            zone.Card.sizeDelta = new Vector2(CompactCardWidth, CompactCardHeight);
            var background = Image(zone.Card, _cardSkin != null ? _cardSkin.sprite : null,
                _cardSkin != null ? _cardSkin.color : new Color32(15, 21, 28, 240));
            if (_cardSkin != null) background.type = _cardSkin.type;
            if (icon != null)
            {
                RectTransform marker = Child("Objective icon", zone.Card);
                marker.anchorMin = marker.anchorMax = new Vector2(0f, 0.5f);
                marker.sizeDelta = new Vector2(14f, 14f);
                marker.anchoredPosition = new Vector2(13f, 0f);
                Image(marker, icon, Color.white).preserveAspect = true;
            }
            float left = icon == null ? 8f : 24f;
            zone.Progress = Label(zone.Card, "Progress", font, 13f, new Vector2(left, 4f), new Vector2(-5f, -4f));
            zone.Progress.color = new Color32(245, 245, 245, 255);
        }

        private static RectTransform Child(string name, RectTransform parent)
        {
            var child = new GameObject(name, typeof(RectTransform));
            var rect = (RectTransform)child.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static UnityEngine.UI.Image Image(RectTransform rect, Sprite sprite, Color color)
        {
            var image = rect.gameObject.AddComponent<UnityEngine.UI.Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            image.pixelsPerUnitMultiplier = 8f;
            return image;
        }

        private static TMPro.TextMeshProUGUI Label(RectTransform parent, string name, TMPro.TMP_FontAsset font, float size, Vector2 min, Vector2 max)
        {
            RectTransform rect = Child(name, parent);
            Stretch(rect);
            rect.offsetMin = min;
            rect.offsetMax = max;
            var label = rect.gameObject.AddComponent<TMPro.TextMeshProUGUI>();
            if (font != null) label.font = font;
            label.raycastTarget = false;
            label.alignment = TMPro.TextAlignmentOptions.MidlineLeft;
            label.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            label.enableAutoSizing = true;
            label.fontSizeMin = 8f;
            label.fontSizeMax = size;
            label.fontSize = size;
            label.overflowMode = TMPro.TextOverflowModes.Ellipsis;
            return label;
        }

        private void OnZonesChanged()
        {
            for (int i = _zones.Count - 1; i >= 0; i--)
            {
                Zone zone = _zones[i];
                Vector2Int cell = zone.Cells[0];
                if (_grid.IsRezoneLocked(cell.x, cell.y)) continue;
                Release(zone);
                _zones.RemoveAt(i);
            }
            _needsLayout = true;
            if (_zones.Count != 0)
            {
                RebuildPerimeter();
                Layout();
            }
            else Clear();
        }

        internal void Clear()
        {
            if (_grid != null)
            {
                _grid.RezoneChanged -= OnZonesChanged;
                _grid.onBoardCleared -= OnBoardCleared;
            }
            foreach (Zone zone in _zones) Release(zone);
            _zones.Clear();
            _grid = null;
            if (_footprint != null)
            {
                GameObject perimeter = _footprint.gameObject;
                perimeter.SetActive(false);
                _footprint.Release();
                _footprint = null;
                if (Application.isPlaying) Destroy(perimeter); else DestroyImmediate(perimeter);
            }
            enabled = false;
        }

        private static void Release(Zone zone)
        {
            zone.Tint.Dispose();
            if (zone.Card == null) return;
            zone.Card.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(zone.Card.gameObject); else DestroyImmediate(zone.Card.gameObject);
        }

        private void OnBoardCleared() => Clear();
        private void OnDestroy() => Clear();
    }
}
