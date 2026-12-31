using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;

namespace Gameplay
{
    public class ScoreEvent : UnityEvent<int> { }

    public class TowerController : MonoBehaviour
    {
        internal enum TowerState { queue, grid }
        internal TowerState state;

        public TextMeshProUGUI levelText;
        internal QueueController queue;
        public int level;
        private int currentLevel;
        internal GridController grid;
        public int col;
        public int row;
        internal bool drop;
        internal bool merge;
        internal GameObject currentTowerPrefab;
        internal bool sharedQueuePresentation;
        public string CurrentPrefabId { get; private set; }
        public float QueueAdvanceDuration => _queueAdvanceDuration;
        public GameObject levelUpEffectPrefab;
        public GameObject fallingTowerPrefab;

        public delegate void TowerLevelUpEvent(int towerLevel);
        public event TowerLevelUpEvent onTowerLevelUpEvent;

        private const float DefaultSlideDuration = 0.14f;
        [Header("Motion")]
        [SerializeField, Min(0f)] private float _slideDuration = DefaultSlideDuration;
        internal static float SlideDurationFor(TowerController tower, float distance) =>
            (tower != null ? tower._slideDuration : DefaultSlideDuration) * Mathf.Clamp(distance, 0.8f, 1.2f);
        internal static float SlideEase(float t) => t * t * (3f - 2f * t);
        [SerializeField, Min(0f)] private float _absorptionDuration = 0.12f;
        [Tooltip("Pause before triggering any merge.")]
        [SerializeField, Min(0f)] private float _preMergeDelay = 0.1f;
        [Tooltip("Pause before another merge when a horizontal-only batch leaves this tower stationary and no gravity animation is pending.")]
        [SerializeField, Min(0f)] private float _horizontalChainDelay = 0.15f;
        [Tooltip("Visual space below a full-column top tower while it slides into the incoming survivor.")]
        [SerializeField, Range(0.1f, 0.8f)] private float _topMergeContactOffset = 0.45f;
        [Tooltip("Time for a queued tower to slide/grow into the next queue slot when the queue advances.")]
        [SerializeField, Min(0f)] private float _queueAdvanceDuration = 0.2f;
        /// <summary>Set by GameController for the tower spawned when the queue advances, so it grows upward into its slot.</summary>
        internal bool growOnQueueEntry;
        private int _queueSlot = -1;
        private float _queueMoveElapsed;
        private Vector3 _queueMoveFromPosition;
        private Vector3 _queueMoveFromScale;
        private bool _isAnimating;
        private bool _reservedForAbsorption;
        internal bool IsAnimating => _isAnimating || _reservedForAbsorption;

        [Header("Level Badge")]
        [SerializeField] private UnityEngine.UI.Image _levelColorPanel;
        public enum LevelTextColor { White, Black }

        [System.Serializable]
        private struct LevelDigitColor
        {
            [Tooltip("Badge panel color for this digit.")]
            public Color panelColor;
            [Tooltip("Color of the level number drawn on the panel.")]
            public LevelTextColor textColor;

            public LevelDigitColor(Color32 panel, LevelTextColor text = LevelTextColor.White)
            {
                panelColor = panel;
                textColor = text;
            }
        }

        [Tooltip("Panel and number colors indexed by the level's ones digit (0–9).")]
        [SerializeField] private LevelDigitColor[] _levelDigitColors =
        {
            new LevelDigitColor(new Color32(55, 68, 84, 255)),
            new LevelDigitColor(new Color32(117, 87, 22, 255)),
            new LevelDigitColor(new Color32(139, 51, 47, 255)),
            new LevelDigitColor(new Color32(137, 69, 22, 255)),
            new LevelDigitColor(new Color32(76, 98, 31, 255)),
            new LevelDigitColor(new Color32(25, 101, 70, 255)),
            new LevelDigitColor(new Color32(23, 97, 110, 255)),
            new LevelDigitColor(new Color32(38, 73, 132, 255)),
            new LevelDigitColor(new Color32(91, 56, 133, 255)),
            new LevelDigitColor(new Color32(127, 45, 96, 255))
        };

        private float _badgeMaximumFontSize;

        public void FitLevelNumberToBox()
        {
            if (levelText == null) return;
            if (_badgeMaximumFontSize <= 0f) _badgeMaximumFontSize = levelText.fontSize;
            levelText.enableAutoSizing = false;
            levelText.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            levelText.fontSize = _badgeMaximumFontSize;
            Vector2 preferred = levelText.GetPreferredValues(levelText.text, float.PositiveInfinity, float.PositiveInfinity);
            Rect box = levelText.rectTransform.rect;
            Vector4 margin = levelText.margin;
            float width = (box.width - margin.x - margin.z) * 0.95f;
            float height = (box.height - margin.y - margin.w) * 0.95f;
            if (width <= 0f || height <= 0f || preferred.x <= 0f || preferred.y <= 0f) return;
            float fit = Mathf.Min(1f, Mathf.Min(width / preferred.x, height / preferred.y));
            levelText.fontSize = _badgeMaximumFontSize * fit;
        }

        private void Awake()
        {
            RefreshLevelBadge(level);
        }

        private void RefreshLevelBadge(int towerLevel)
        {
            int digit = Mathf.Abs(towerLevel % 10);
            bool hasDigitColor = _levelDigitColors != null && digit < _levelDigitColors.Length;
            if (levelText != null)
            {
                levelText.text = towerLevel.ToString();
                levelText.color = hasDigitColor && _levelDigitColors[digit].textColor == LevelTextColor.Black
                    ? Color.black
                    : Color.white;
                FitLevelNumberToBox();
            }
            if (_levelColorPanel != null && hasDigitColor)
                _levelColorPanel.color = _levelDigitColors[digit].panelColor;
        }

        private void Update()
        {
            if (currentLevel != level) DisplayTowerForCurrentLevel(level);

            if (state == TowerState.queue)
            {
                if (!sharedQueuePresentation) UpdateQueuePresentation();
                return;
            }

            if (IsAnimating || grid == null || !grid.CanAnimate(this)) return;
            if (_placementPending && grid.TryBeginMerge(this)) StartCoroutine(RunMotion(PlaceAtFullColumn()));
            else if (drop) StartCoroutine(RunMotion(Drop()));
            else if (merge && grid.TryBeginOrdinaryMerge(this))
                StartCoroutine(RunMotion(Merge()));
            else if (!merge) transform.position = grid.WorldPosition(col, row);
        }

        private void UpdateQueuePresentation()
        {
            int index = queue.towerQueue.IndexOf(gameObject);
            Vector3 targetScale = queue.transform.lossyScale * (index > 0 ? 0.5f : 1f);
            if (index >= queue.visibleCount)
            {
                _queueSlot = -1;
                transform.localScale = targetScale;
                transform.position = new Vector3(0, -1000, 0);
                return;
            }

            Vector3 targetPosition = queue.PositionForSlot(index);
            if (index != _queueSlot)
            {
                // Queue advance: visible towers slide to their new slot; the tower revealed into the last visible
                // slot grows upward from its base (building pivots sit at y = 0). Other reveals (level start, load) snap in.
                bool wasVisible = _queueSlot >= 0;
                bool grow = !wasVisible && growOnQueueEntry;
                growOnQueueEntry = false;
                _queueSlot = index;
                if (wasVisible)
                {
                    _queueMoveFromPosition = transform.position;
                    _queueMoveFromScale = transform.localScale;
                    _queueMoveElapsed = 0f;
                }
                else if (grow)
                {
                    _queueMoveFromPosition = targetPosition;
                    _queueMoveFromScale = new Vector3(targetScale.x, 0f, targetScale.z);
                    _queueMoveElapsed = 0f;
                }
                else
                {
                    _queueMoveElapsed = _queueAdvanceDuration;
                }
            }

            if (_queueMoveElapsed < _queueAdvanceDuration)
            {
                _queueMoveElapsed += Time.deltaTime;
                float t = Mathf.Clamp01(_queueMoveElapsed / _queueAdvanceDuration);
                float eased = t * t * (3f - 2f * t);
                transform.position = Vector3.LerpUnclamped(_queueMoveFromPosition, targetPosition, eased);
                transform.localScale = Vector3.LerpUnclamped(_queueMoveFromScale, targetScale, eased);
                return;
            }

            transform.position = targetPosition;
            transform.localScale = targetScale;
        }

        private IEnumerator RunMotion(IEnumerator motion)
        {
            _isAnimating = true;
            if (!grid.towersInPlay.Contains(gameObject)) grid.towersInPlay.Add(gameObject);
            yield return motion;
            grid.EndMerge(this);
            _isAnimating = false;
            if (!drop && !merge) grid.towersInPlay.Remove(gameObject);
        }

        private IEnumerator SlideTo(Vector3 target)
        {
            Vector3 start = transform.position;
            float duration = SlideDurationFor(this, Vector3.Distance(start, target));
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                transform.position = Vector3.LerpUnclamped(start, target, SlideEase(t));
                yield return null;
            }
            transform.position = target;
        }

        private void OnDisable()
        {
            StopAllCoroutines();
            if (transform.parent != null && transform.parent.GetComponent<FallingTowerController>() != null)
            {
                transform.SetParent(null, true);
            }
            foreach (FallingTowerController motion in _absorptions)
            {
                if (motion == null) continue;
                TowerController absorbed = motion.GetComponentInChildren<TowerController>(true);
                if (absorbed != null && absorbed != this && grid != null && grid.grid != null &&
                    grid.grid[absorbed.col, absorbed.row] == absorbed.gameObject)
                    grid.grid[absorbed.col, absorbed.row] = null;
                Destroy(motion.gameObject);
            }
            _absorptions.Clear();
            if (grid != null)
                foreach (List<Vector2Int> cells in _pendingMergeDamage)
                    grid.CancelAdjacentParkingHitPreviews(cells);
            _pendingMergeDamage.Clear();
            _placementPending = false;
            _forcedTopMatch = null;
            drop = false;
            merge = false;
            _isAnimating = false;
            _reservedForAbsorption = false;
            if (grid != null)
            {
                grid.EndMerge(this);
                grid.towersInPlay.Remove(gameObject);
            }
        }

        public void InitializePrefabArt(GameObject prefab)
        {
            if (!BoardPieceDefinition.TryGet(prefab, out BoardPieceDefinition piece, out string error) || piece.Kind != BoardPieceKind.Tower)
                throw new System.InvalidOperationException(error ?? "A numbered tower prefab is required.");
            level = piece.TowerLevel;
            DisplayPrefabArt(prefab, level);
        }

        private void DisplayPrefabArt(GameObject prefab, int towerLevel)
        {
            if (currentTowerPrefab != null) Destroy(currentTowerPrefab);
            currentTowerPrefab = Instantiate(prefab, transform.position, Quaternion.identity, transform);
            CurrentPrefabId = prefab.GetComponent<BoardPieceDefinition>() != null ? prefab.GetComponent<BoardPieceDefinition>().SaveId : null;
            RefreshLevelBadge(towerLevel);
            currentLevel = towerLevel;
        }

        internal void DisplayTowerForCurrentLevel(int towerLevel)
        {
            GameObject prefab = grid != null && grid.PieceCatalog != null ? grid.PieceCatalog.FindTower(towerLevel) : Resources.Load<GameObject>(towerLevel.ToString());
            if (prefab == null)
            {
                if (currentTowerPrefab != null) Destroy(currentTowerPrefab);
                CurrentPrefabId = null;
                Debug.LogError("No tower prefab for level " + towerLevel);
                currentLevel = towerLevel;
                return;
            }
            DisplayPrefabArt(prefab, towerLevel);
        }

        private readonly List<FallingTowerController> _absorptions = new List<FallingTowerController>();
        private bool _placementPending;
        private TowerController _forcedTopMatch;

        internal void BeginPlacement(TowerController topMatch)
        {
            transform.localScale = grid.PieceScale;
            transform.position = grid.VisualEntryPosition(col);
            _forcedTopMatch = topMatch;
            _placementPending = topMatch != null;
            drop = topMatch == null;
            merge = false;
            if (!grid.towersInPlay.Contains(gameObject)) grid.towersInPlay.Add(gameObject);
        }

        private IEnumerator PlaceAtFullColumn()
        {
            _placementPending = false;
            TowerController top = _forcedTopMatch;
            _forcedTopMatch = null;
            if (top == null) { drop = true; yield break; }
            int topRow = top.row;
            Vector3 targetPosition = grid.WorldPosition(col, topRow);
            // Slide to contact just above the top tower, pause 0.1s, then merge down into it while shrinking the top tower.
            yield return SlideTo(targetPosition - Vector3.forward * _topMergeContactOffset);
            if (_preMergeDelay > 0f && _slideDuration > 0f)
            {
                yield return new WaitForSeconds(_preMergeDelay);
            }
            QueueMergeDamage(new List<Vector2Int> { new Vector2Int(col, topRow) });
            yield return Absorb(new List<TowerController> { top }, slideSelfDownToTarget: true, selfSlideDestination: targetPosition, shrinkTargetDuringSelfSlide: top);
            grid.grid[col, row] = null;
            row = topRow;
            grid.grid[col, row] = gameObject;
            transform.position = targetPosition;
            level++;
            DisplayTowerForCurrentLevel(level);
            grid.game.AwardMergeScore(level, transform.position);
            onTowerLevelUpEvent?.Invoke(level);
            PlayMergeFeedback();
            yield return Merge();
        }

        private IEnumerator Drop()
        {
            drop = false;
            int landingRow = grid.FindLandingRow(col, row);
            if (landingRow != row)
            {
                int oldRow = row;
                grid.grid[col, row] = null;
                row = landingRow;
                grid.grid[col, row] = gameObject;
                for (int higherRow = oldRow + 1; higherRow < grid.totalRows; higherRow++)
                    if (grid.grid[col, higherRow] != null)
                        grid.grid[col, higherRow].GetComponent<TowerController>().drop = true;
            }
            yield return SlideTo(grid.WorldPosition(col, row));
            merge = true;
        }

        private readonly List<List<Vector2Int>> _pendingMergeDamage= new List<List<Vector2Int>>();

        private void QueueMergeDamage(List<Vector2Int> cells)
        {
            _pendingMergeDamage.Add(cells);
            grid.PreviewAdjacentParkingHits(cells, _absorptionDuration);
        }

        private IEnumerator Merge()
        {
            while (true)
            {
                int batchesBefore = _pendingMergeDamage.Count;
                int rowBefore = row;
                yield return MergeBatch();
                if (_pendingMergeDamage.Count == batchesBefore) break;
                // Drop unsupported pieces before selecting another batch from a stale board layout.
                if (grid.HasGravityAfterMerge(_pendingMergeDamage[batchesBefore])) break;
                if (row == rowBefore && _horizontalChainDelay > 0f && _absorptionDuration > 0f)
                    yield return new WaitForSeconds(_horizontalChainDelay);
            }

            if (_pendingMergeDamage.Count == 0) yield break;
            HashSet<int> gravityColumns = new HashSet<int> { col };
            foreach (List<Vector2Int> cells in _pendingMergeDamage)
            {
                foreach (Vector2Int cell in cells) gravityColumns.Add(cell.x);
                foreach (int affectedColumn in grid.DamageAdjacentBreakables(cells, false, false))
                    gravityColumns.Add(affectedColumn);
            }
            _pendingMergeDamage.Clear();
            foreach (int affectedColumn in gravityColumns) grid.ResolveGravity(affectedColumn);
            // A drop (including a zero-distance drop) schedules a fresh merge check after settling.
            drop = true;
        }

        private IEnumerator MergeBatch()
        {
            merge = false;
            List<TowerController> matches = new List<TowerController>();
            AddMatchingNeighbour(matches, col, row - 1);
            AddMatchingNeighbour(matches, col, row + 1);
            AddMatchingNeighbour(matches, col - 1, row);
            AddMatchingNeighbour(matches, col + 1, row);
            if (matches.Count == 0) yield break;

            if (_preMergeDelay > 0f && _absorptionDuration > 0f)
            {
                yield return new WaitForSeconds(_preMergeDelay);
                matches.Clear();
                AddMatchingNeighbour(matches, col, row - 1);
                AddMatchingNeighbour(matches, col, row + 1);
                AddMatchingNeighbour(matches, col - 1, row);
                AddMatchingNeighbour(matches, col + 1, row);
                if (matches.Count == 0) yield break;
            }

            TowerController lowerNeighbour = null;
            List<Vector2Int> levelUpCells = new List<Vector2Int> { new Vector2Int(col, row) };
            foreach (TowerController neighbour in matches)
            {
                if (neighbour.col == col && neighbour.row == row - 1) lowerNeighbour = neighbour;
                levelUpCells.Add(new Vector2Int(neighbour.col, neighbour.row));
            }

            QueueMergeDamage(levelUpCells);
            Vector3 mergeDestination = lowerNeighbour != null ? grid.WorldPosition(col, lowerNeighbour.row) : transform.position;
            // Vertical merge: slide the upper tower down into the lower tower while shrinking the lower tower.
            // Horizontal merge: shrink horizontal neighbours into the falling/surviving tower.
            yield return Absorb(matches, slideSelfDownToTarget: lowerNeighbour != null, selfSlideDestination: mergeDestination, shrinkTargetDuringSelfSlide: lowerNeighbour);
            if (lowerNeighbour != null)
            {
                int oldRow = row;
                int targetRow = lowerNeighbour.row;
                if (grid.grid[col, oldRow] == gameObject) grid.grid[col, oldRow] = null;
                row = targetRow;
                grid.grid[col, row] = gameObject;
                transform.position = mergeDestination;
            }
            level += matches.Count;
            DisplayTowerForCurrentLevel(level);
            grid.game.AwardMergeScore(level, transform.position);
            onTowerLevelUpEvent?.Invoke(level);
            PlayMergeFeedback();
        }

        private IEnumerator Absorb(List<TowerController> matches, bool slideSelfDownToTarget = false, Vector3 selfSlideDestination = default, TowerController shrinkTargetDuringSelfSlide = null)
        {
            grid.NotifyMergeStarted();
            Vector3 destination = slideSelfDownToTarget ? selfSlideDestination : transform.position;
            Transform originalParent = transform.parent;

            if (slideSelfDownToTarget)
            {
                GameObject selfProxy = fallingTowerPrefab != null
                    ? Instantiate(fallingTowerPrefab, transform.position, Quaternion.identity)
                    : new GameObject("Tower vertical merge");
                selfProxy.transform.position = transform.position;
                FallingTowerController selfMotion = selfProxy.GetComponent<FallingTowerController>();
                if (selfMotion == null) selfMotion = selfProxy.AddComponent<FallingTowerController>();
                transform.SetParent(selfProxy.transform, true);
                selfMotion.BeginSlide(
                    destination,
                    _absorptionDuration,
                    shrinkSelf: false,
                    shrinkTarget: shrinkTargetDuringSelfSlide != null ? shrinkTargetDuringSelfSlide.transform : null,
                    hideOnComplete: false);
                _absorptions.Add(selfMotion);
            }

            foreach (TowerController neighbour in matches)
            {
                neighbour.enabled = false;
                neighbour.drop = false;
                neighbour.merge = false;
                neighbour._reservedForAbsorption = true;

                if (slideSelfDownToTarget && neighbour == shrinkTargetDuringSelfSlide)
                {
                    // Stationary lower tower stays in place and shrinks via selfMotion while the sliding tower merges down into it.
                    continue;
                }

                bool isVerticalUpper = neighbour.col == col && neighbour.row > row;
                GameObject proxy = fallingTowerPrefab != null
                    ? Instantiate(fallingTowerPrefab, neighbour.transform.position, Quaternion.identity)
                    : new GameObject("Tower absorption");
                proxy.transform.position = neighbour.transform.position;
                FallingTowerController motion = proxy.GetComponent<FallingTowerController>();
                if (motion == null) motion = proxy.AddComponent<FallingTowerController>();
                // Move the entire root, including its number canvas, not just the building model.
                neighbour.transform.SetParent(proxy.transform, true);
                motion.BeginSlide(
                    destination,
                    _absorptionDuration,
                    shrinkSelf: !isVerticalUpper,
                    shrinkTarget: isVerticalUpper && !slideSelfDownToTarget ? transform : null,
                    hideOnComplete: true);
                _absorptions.Add(motion);
            }
            bool waiting = true;
            while (waiting)
            {
                waiting = false;
                foreach (FallingTowerController motion in _absorptions)
                    if (motion != null && !motion.IsComplete) { waiting = true; break; }
                if (waiting) yield return null;
            }
            if (transform.parent != originalParent)
            {
                transform.SetParent(originalParent, true);
            }
            transform.localScale = grid.PieceScale;
            foreach (TowerController neighbour in matches)
            {
                if (neighbour == null) continue;
                if (grid.grid[neighbour.col, neighbour.row] == neighbour.gameObject)
                    grid.grid[neighbour.col, neighbour.row] = null;
                grid.towersInPlay.Remove(neighbour.gameObject);
                Destroy(neighbour.gameObject);
            }
            foreach (FallingTowerController motion in _absorptions)
                if (motion != null) Destroy(motion.gameObject);
            _absorptions.Clear();
        }

        private void PlayMergeFeedback()
        {
            PlayLevelUpEffect();
            grid.NotifyMergeCompleted();
        }

        internal void PlayLevelUpEffect()
        {
            if (Application.isPlaying && levelUpEffectPrefab != null)
                Instantiate(levelUpEffectPrefab, transform.position, Quaternion.identity);
        }

        private void AddMatchingNeighbour(List<TowerController> matches, int column, int targetRow)
        {
            TowerController neighbour = GetMatchingNeighbour(column, targetRow);
            if (neighbour != null) matches.Add(neighbour);
        }

        private TowerController GetMatchingNeighbour(int column, int targetRow)
        {
            if (!grid.IsAvailable(column, targetRow) || grid.IsRezoneLocked(column, targetRow)) return null;
            GameObject other = grid.grid[column, targetRow];
            if (other == null || other == gameObject) return null;
            TowerController neighbour = other.GetComponent<TowerController>();
            return neighbour.isActiveAndEnabled && !neighbour.IsAnimating && neighbour.level == level ? neighbour : null;
        }

        internal bool HasLargerCompetingMerge()
        {
            TowerController below = GetMatchingNeighbour(col, row - 1);
            TowerController above = GetMatchingNeighbour(col, row + 1);
            TowerController left = GetMatchingNeighbour(col - 1, row);
            TowerController right = GetMatchingNeighbour(col + 1, row);
            int matches = CountMatches(below, above, left, right);
            return IsLargerPendingMerge(below, matches) || IsLargerPendingMerge(above, matches) ||
                   IsLargerPendingMerge(left, matches) || IsLargerPendingMerge(right, matches);
        }

        private static bool IsLargerPendingMerge(TowerController candidate, int ownMatches)
        {
            if (candidate == null || !candidate.merge || candidate.drop || candidate._placementPending) return false;
            int c = candidate.col;
            int r = candidate.row;
            return CountMatches(candidate.GetMatchingNeighbour(c, r - 1), candidate.GetMatchingNeighbour(c, r + 1),
                candidate.GetMatchingNeighbour(c - 1, r), candidate.GetMatchingNeighbour(c + 1, r)) > ownMatches;
        }

        private static int CountMatches(TowerController below, TowerController above, TowerController left, TowerController right)
        {
            return (below != null ? 1 : 0) + (above != null ? 1 : 0) +
                   (left != null ? 1 : 0) + (right != null ? 1 : 0);
        }
}
}