using System.Collections.Generic;
using Gameplay;
using UnityEngine;
using UnityEngine.UI;

namespace UI
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class TutorialPlacementSpotlight : Graphic
    {
        internal enum HudFocus { None, Score, LevelUp, Delete, LookAhead }

        [SerializeField, Min(0f)] private float _padding = 8f;
        [SerializeField] private HudFocus _hudFocus;
        [SerializeField] private RectTransform _adaptiveCard;

        internal HudFocus Focus => _hudFocus;
        private RectTransform _scoreTarget;
        private float _authoredCardY;
        private RectTransform _hudTarget;
        private readonly Vector3[] _hudCorners = new Vector3[4];
        private Rect _hudWindow;

        private readonly List<Renderer> _boardRenderers = new List<Renderer>();
        private readonly List<Renderer> _queueRenderers = new List<Renderer>();
        private readonly List<Rect> _pieces = new List<Rect>(16);
        private readonly List<Rect> _remaining = new List<Rect>(16);
        private Camera _gameplayCamera;
        private Rect _boardWindow;
        private Rect _queueWindow;

        internal void Bind(GameController game)
        {
            _gameplayCamera = game.GameplayCamera;
            var grid = game.grid;
            if (grid == null || game.queue == null || game.queue.towerQueue.Count == 0) return;

            foreach (var cell in grid.InstantiatedCells)
                AddRenderers(cell, _boardRenderers);
            if (grid.grid != null)
                foreach (var tower in grid.grid)
                    AddRenderers(tower, _boardRenderers);
            AddRenderers(game.queue.towerQueue[0], _queueRenderers);
            LateUpdate();
        }

        private static void AddRenderers(GameObject target, List<Renderer> renderers)
        {
            if (target != null) renderers.AddRange(target.GetComponentsInChildren<Renderer>());
        }

        internal void SetHudTarget(RectTransform target) => _hudTarget = target;

        internal void SetScoreTarget(RectTransform target)
        {
            if (_adaptiveCard == null) return;
            _scoreTarget = target;
            _authoredCardY = _adaptiveCard.anchoredPosition.y;
        }

        private void LateUpdate()
        {
            Rect board = Project(_boardRenderers);
            Rect queue = Project(_queueRenderers);
            Rect hud = ProjectHud(_hudTarget);
            if (_adaptiveCard != null && _scoreTarget != null && board.width > 0f)
                FitCard(board, ProjectHud(_scoreTarget));
            if (board == _boardWindow && queue == _queueWindow && hud == _hudWindow) return;
            _boardWindow = board;
            _queueWindow = queue;
            _hudWindow = hud;
            SetVerticesDirty();
        }

        private void FitCard(Rect board, Rect score)
        {
            const float gap = 4f;
            const float minimumScale = .72f;
            float upper = rectTransform.rect.yMax - gap;
            var uiCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform,
                new Vector2(Screen.safeArea.center.x, Screen.safeArea.yMax), uiCamera, out Vector2 safeTop))
                upper = Mathf.Min(upper, safeTop.y - gap);

            float lower = board.yMax + gap;
            float laneBottom = lower;
            float laneTop = score.height > 0f ? Mathf.Min(upper, score.yMin - gap) : upper;
            float aboveScore = score.yMax + gap;
            float height = _adaptiveCard.rect.height;
            if (score.height > 0f && laneTop - laneBottom < height &&
                upper - Mathf.Max(lower, aboveScore) > laneTop - laneBottom)
            {
                laneBottom = Mathf.Max(lower, aboveScore);
                laneTop = upper;
            }
            float scale = Mathf.Clamp((laneTop - laneBottom) / height, minimumScale, 1f);
            float half = height * scale * .5f;
            if (laneTop - laneBottom < 2f * half)
            {
                // A very short viewport may not have a full lane. Keep the board clear first.
                laneBottom = lower;
                laneTop = upper;
            }
            var position = _adaptiveCard.anchoredPosition;
            position.y = Mathf.Min(Mathf.Max(_authoredCardY, laneBottom + half), laneTop - half);
            _adaptiveCard.anchoredPosition = position;
            _adaptiveCard.localScale = new Vector3(scale, scale, 1f);
        }

        private Rect ProjectHud(RectTransform target)
        {
            if (target == null || !target.gameObject.activeInHierarchy || canvas == null) return default;
            var uiCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            target.GetWorldCorners(_hudCorners);
            Vector2 min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var corner in _hudCorners)
            {
                Vector2 screen = RectTransformUtility.WorldToScreenPoint(uiCamera, corner);
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screen, uiCamera, out Vector2 local)) return default;
                min = Vector2.Min(min, local);
                max = Vector2.Max(max, local);
            }
            if (min.x >= max.x || min.y >= max.y) return default;
            return Rect.MinMaxRect(min.x - _padding, min.y - _padding, max.x + _padding, max.y + _padding);
        }

        private Rect Project(List<Renderer> renderers)
        {
            if (_gameplayCamera == null || canvas == null) return default;
            var uiCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Vector2 min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var renderer in renderers)
            {
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                Bounds bounds = renderer.bounds;
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 screen = _gameplayCamera.WorldToScreenPoint(new Vector3(
                        (corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                        (corner & 2) == 0 ? bounds.min.y : bounds.max.y,
                        (corner & 4) == 0 ? bounds.min.z : bounds.max.z));
                    if (screen.z <= 0f || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                            rectTransform, screen, uiCamera, out Vector2 local)) continue;
                    min = Vector2.Min(min, local);
                    max = Vector2.Max(max, local);
                }
            }

            if (min.x >= max.x || min.y >= max.y) return default;
            return Rect.MinMaxRect(min.x - _padding, min.y - _padding, max.x + _padding, max.y + _padding);
        }

        protected override void OnPopulateMesh(VertexHelper vertices)
        {
            vertices.Clear();
            // Do not dim the screen until both gameplay targets are ready.
            if (_boardWindow.width <= 0f || _queueWindow.width <= 0f) return;

            _pieces.Clear();
            _pieces.Add(rectTransform.rect);
            Subtract(_boardWindow);
            Subtract(_queueWindow);
            if (_hudWindow.width > 0f) Subtract(_hudWindow);

            Color32 tint = color;
            foreach (var rect in _pieces)
            {
                int first = vertices.currentVertCount;
                vertices.AddVert(new Vector3(rect.xMin, rect.yMin), tint, Vector2.zero);
                vertices.AddVert(new Vector3(rect.xMin, rect.yMax), tint, Vector2.zero);
                vertices.AddVert(new Vector3(rect.xMax, rect.yMax), tint, Vector2.zero);
                vertices.AddVert(new Vector3(rect.xMax, rect.yMin), tint, Vector2.zero);
                vertices.AddTriangle(first, first + 1, first + 2);
                vertices.AddTriangle(first + 2, first + 3, first);
            }
        }

        private void Subtract(Rect window)
        {
            _remaining.Clear();
            foreach (var rect in _pieces)
            {
                if (!rect.Overlaps(window))
                {
                    _remaining.Add(rect);
                    continue;
                }

                float left = Mathf.Max(rect.xMin, window.xMin);
                float right = Mathf.Min(rect.xMax, window.xMax);
                float bottom = Mathf.Max(rect.yMin, window.yMin);
                float top = Mathf.Min(rect.yMax, window.yMax);
                AddPiece(rect.xMin, rect.yMin, rect.xMax, bottom);
                AddPiece(rect.xMin, top, rect.xMax, rect.yMax);
                AddPiece(rect.xMin, bottom, left, top);
                AddPiece(right, bottom, rect.xMax, top);
            }
            _pieces.Clear();
            _pieces.AddRange(_remaining);
        }

        private void AddPiece(float left, float bottom, float right, float top)
        {
            if (right > left && top > bottom)
                _remaining.Add(Rect.MinMaxRect(left, bottom, right, top));
        }
    }
}
