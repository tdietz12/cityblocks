using System.Collections.Generic;
using Data_Persistence;
using UI;
using UnityEngine;

namespace Gameplay
{
    public partial class GridController : MonoBehaviour, DataPersistenceInterface
    {
        public static GridController instance { get; private set; }
        public BoardPieceCatalog PieceCatalog { get; private set; }

        public GameController game;
        public GameObject cell;
        public BoardObstacle breakableObstaclePrefab;
        public BoardObstacle fixedObstaclePrefab;
        public BoardObstacle fallingObstaclePrefab;
        [SerializeField] private BoardEnvironmentLayout _environmentLayout;

        internal GameObject[,] grid;
        private BoardObstacle[,] obstacles;
        internal int totalColumns = 4;
        internal int totalRows = 6; // Includes the temporary spawn row.


        private Vector2 boardCenter = new Vector2(0f, 0f);

        /// <summary>World-space origin for the configured board, centered on the street backdrop.</summary>
        public Vector3 WorldOffset => transform.TransformPoint(new Vector3((5 - totalColumns) * 0.5f, 0f, 0f));
        public Vector3 PieceScale => transform.lossyScale;
        private bool[,] available;
        public List<GameObject> towersInPlay = new List<GameObject>();

        public event System.Action onMergeStarted;
        public event System.Action onMergeCompleted;
        public event System.Action onBoardCleared;
        internal void NotifyMergeStarted() => onMergeStarted?.Invoke();
        internal void NotifyMergeCompleted() => onMergeCompleted?.Invoke();

        private TowerController _mergeOwner;
        internal bool CanAnimate(TowerController tower) => _mergeOwner == null || _mergeOwner == tower;

        internal bool TryBeginOrdinaryMerge(TowerController tower)
        {
            if (!CanAnimate(tower) || HasPendingMovement(tower)) return false;
            // Unity's tower update order must not let an end of a settled match steal its middle.
            // Only ready direct competitors can defer this request, and ties keep the old order.
            return !tower.HasLargerCompetingMerge() && TryBeginMerge(tower);
        }

        internal bool TryBeginMerge(TowerController tower)
        {
            if (_mergeOwner != null && _mergeOwner != tower) return false;
            _mergeOwner = tower;
            return true;
        }

        internal void EndMerge(TowerController tower)
        {
            if (_mergeOwner == tower) _mergeOwner = null;
        }

        internal bool HasPendingMovement(TowerController except)
        {
            if (HasDepartingObstacles) return true;
            if (grid == null) return false;
            for (int column = 0; column < totalColumns; column++)
                for (int row = 0; row < totalRows; row++)
                {
                    BoardObstacle obstacle = obstacles == null ? null : obstacles[column, row];
                    if (obstacle != null && (obstacle.IsMoving || StadiumCanFall(column, row) || ShouldFallingObstacleExit(obstacle, column, row))) return true;
                    GameObject block = grid[column, row];
                    if (block == null) continue;
                    TowerController tower = block.GetComponent<TowerController>();
                    if (tower != except && (tower.drop || tower.IsAnimating)) return true;
                }
            return false;
        }

        public Vector3 VisualEntryPosition(int column)
        {
            // The camera makes this top-of-board spawn appear below the board on screen.
            return WorldPosition(column, totalRows - 1);
        }

        public bool IsSettled() => !_fallingReplacementPending && IsBoardMotionSettled();

        private bool IsBoardMotionSettled()
        {
            if (HasDepartingObstacles || _mergeOwner != null || towersInPlay.Count > 0 || grid == null) return false;
            for (int column = 0; column < totalColumns; column++)
                for (int row = 0; row < totalRows; row++)
                {
                    BoardObstacle obstacle = obstacles == null ? null : obstacles[column, row];
                    if (obstacle != null && (obstacle.IsMoving || StadiumCanFall(column, row) || ShouldFallingObstacleExit(obstacle, column, row))) return false;
                    GameObject block = grid[column, row];
                    if (block == null) continue;
                    TowerController tower = block.GetComponent<TowerController>();
                    if (tower.drop || tower.merge || tower.IsAnimating) return false;
                }
            return true;
        }

        private void Awake()
        {
            if (instance != null && instance != this)
                Debug.LogError("Found more than one GridController in the scene.");
            instance = this;
        }

        public void Configure(LevelDefinition definition)
        {
            PieceCatalog = definition.UsesPrefabDefinition ? definition.PieceCatalog : null;
            totalColumns = Mathf.Clamp(definition.columns, 3, 7);
            totalRows = Mathf.Clamp(definition.rows, 3, 7) + 1;
            available = new bool[totalColumns, totalRows - 1];
            for (int column = 0; column < totalColumns; column++)
                for (int row = 0; row < totalRows - 1; row++)
                    available[column, row] = definition.IsAvailable(column, row);
            ResetRezone(definition);
            if (_environmentLayout != null) _environmentLayout.Fit();
        }

        public bool IsAvailable(int column, int row)
        {
            return column >= 0 && column < totalColumns && row >= 0 && row < totalRows - 1 &&
                   (available == null || available[column, row]);
        }

        public int TopPlayableRow(int column)
        {
            for (int row = totalRows - 2; row >= 0; row--)
                if (IsAvailable(column, row)) return IsRezoneLocked(column, row) ? -1 : row;
            return -1;
        }

        public int FindLandingRow(int column, int fromRow)
        {
            if (IsRezoneLocked(column, fromRow)) return fromRow;
            int landingRow = fromRow;
            for (int row = fromRow - 1; row >= 0; row--)
            {
                if (IsRezoneLocked(column, row)) break;
                if (!IsAvailable(column, row)) continue;
                if (IsOccupied(column, row)) break;
                landingRow = row;
            }
            return landingRow;
        }

        public bool IsOccupied(int column, int row)
        {
            return grid[column, row] != null ||
                   (obstacles != null && obstacles[column, row] != null);
        }

        public bool HasObstacle(int column, int row)
        {
            return obstacles != null && obstacles[column, row] != null;
        }

        private List<ObstacleSaveData> _lastIntactObstacleState = new List<ObstacleSaveData>();

        public List<ObstacleSaveData> CaptureObstacles()
        {
            if (isTearingDown || obstacles == null)
                return new List<ObstacleSaveData>(_lastIntactObstacleState);
            List<ObstacleSaveData> state = new List<ObstacleSaveData>();
            for (int column = 0; column < totalColumns; column++)
                for (int row = 0; row < totalRows - 1; row++)
                {
                    BoardObstacle obstacle = obstacles[column, row];
                    // Removed gameplay pieces are cleared from the array before Destroy.
                    // A destroyed object still referenced here means the scene is unloading.
                    if (!ReferenceEquals(obstacle, null) && obstacle == null)
                        return new List<ObstacleSaveData>(_lastIntactObstacleState);
                    if (obstacle == null) continue;
                    state.Add(new ObstacleSaveData
                    {
                        type = obstacle.Type,
                        column = column,
                        row = row,
                        durability = obstacle.Durability,
                        prefabId = obstacle.PrefabId,
                        requiredPieceId = obstacle.RequiredPieceId
                    });
                }
            _lastIntactObstacleState = new List<ObstacleSaveData>(state);
            return state;
        }

        public void LoadObstacles(List<ObstacleSaveData> state)
        {
            obstacles = new BoardObstacle[totalColumns, totalRows];
            if (state == null) return;
            foreach (ObstacleSaveData entry in state)
            {
                if (!IsAvailable(entry.column, entry.row) ||
                    IsOccupied(entry.column, entry.row))
                {
                    Debug.LogWarning("Skipped invalid saved obstacle position.");
                    continue;
                }
                BoardObstacle prefab = entry.type switch
                {
                    BoardObstacleType.Breakable => breakableObstaclePrefab,
                    BoardObstacleType.FixedUnbreakable => fixedObstaclePrefab,
                    BoardObstacleType.FallingUnbreakable => fallingObstaclePrefab,
                    _ => null
                };
                if (prefab == null)
                {
                    Debug.LogError("Missing obstacle prefab for " + entry.type);
                    continue;
                }
                BoardObstacle obstacle = Instantiate(prefab, WorldPosition(entry.column, entry.row),
                    Quaternion.identity);
                obstacle.transform.localScale = Vector3.Scale(obstacle.transform.localScale, PieceScale);
                obstacle.Initialize(entry.type, entry.column, entry.row, entry.durability,
                    WorldPosition(entry.column, entry.row));
                obstacles[entry.column, entry.row] = obstacle;
            }
            CaptureObstacles();
        }

        public List<int> DamageAdjacentBreakables(int column, int row, bool dropTowers = true)
        {
            return DamageAdjacentBreakables(new List<Vector2Int> { new Vector2Int(column, row) }, dropTowers);
        }

        /// <summary>
        /// A level-up may merge several blocks. Check the cells occupied by all of them,
        /// but damage any single neighboring obstacle only once for this level-up.
        /// </summary>
        public List<int> DamageAdjacentBreakables(IList<Vector2Int> levelUpCells, bool dropTowers = true, bool resolveGravity = true)
        {
            HashSet<int> affectedColumns = new HashSet<int>();
            foreach (Vector2Int position in AdjacentObstacleCells(levelUpCells))
            {
                BoardObstacle obstacle = obstacles[position.x, position.y];
                if (obstacle == null || !obstacle.Damage()) continue;
                obstacles[position.x, position.y] = null;
                RecordObstacleRemoval(obstacle);
                if (Application.isPlaying) Destroy(obstacle.gameObject);
                else DestroyImmediate(obstacle.gameObject);
                affectedColumns.Add(position.x);
            }
            if (resolveGravity)
                foreach (int affectedColumn in affectedColumns)
                    ResolveGravity(affectedColumn, dropTowers);
            return new List<int>(affectedColumns);
        }

        internal void PreviewAdjacentParkingHits(IList<Vector2Int> levelUpCells, float duration)
        {
            foreach (Vector2Int position in AdjacentObstacleCells(levelUpCells))
                if (obstacles[position.x, position.y] != null)
                    obstacles[position.x, position.y].PreviewParkingHit(duration);
        }

        internal void CancelAdjacentParkingHitPreviews(IList<Vector2Int> levelUpCells)
        {
            if (isTearingDown) return;
            foreach (Vector2Int position in AdjacentObstacleCells(levelUpCells))
                if (obstacles[position.x, position.y] != null)
                    obstacles[position.x, position.y].CancelParkingHitPreviews();
        }

        private static readonly Vector2Int[] AdjacentOffsets =
        {
            Vector2Int.left, Vector2Int.right, Vector2Int.down, Vector2Int.up
        };

        private IEnumerable<Vector2Int> AdjacentObstacleCells(IList<Vector2Int> levelUpCells)
        {
            if (obstacles == null || levelUpCells == null) yield break;
            HashSet<Vector2Int> visited = new HashSet<Vector2Int>();
            foreach (Vector2Int cell in levelUpCells)
            {
                if (IsRezoneLocked(cell.x, cell.y)) continue;
                foreach (Vector2Int offset in AdjacentOffsets)
                {
                    Vector2Int position = cell + offset;
                    if (IsAvailable(position.x, position.y) && !IsRezoneLocked(position.x, position.y) && visited.Add(position)) yield return position;
                }
            }
        }

        internal bool HasGravityAfterMerge(IList<Vector2Int> footprint)
        {
            foreach (Vector2Int cell in footprint)
                for (int row = 0; row < totalRows - 1; row++)
                {
                    if (grid[cell.x, row] != null && FindLandingRow(cell.x, row) != row) return true;
                    BoardObstacle obstacle = obstacles == null ? null : obstacles[cell.x, row];
                    if (obstacle == null) continue;
                    if (StadiumCanFall(cell.x, row)) return true;
                    if (obstacle.Type == BoardObstacleType.FallingUnbreakable &&
                        (FindLandingRow(cell.x, row) != row || ShouldFallingObstacleExit(obstacle, cell.x, row))) return true;
                }
            return false;
        }

        public void ResolveGravity(int column, bool dropTowers = true)
        {
            if (column < 0 || column >= totalColumns) return;
            for (int row = 0; row < totalRows - 1; row++)
            {
                if (IsRezoneLocked(column, row)) continue;
                BoardObstacle obstacle = obstacles == null ? null : obstacles[column, row];
                if (obstacle == null || obstacle.IsMoving) continue;
                if (obstacle.Type == BoardObstacleType.Stadium)
                {
                    int stadiumLanding = FindLandingRow(column, row);
                    if (stadiumLanding == row) continue;
                    obstacles[column, row] = null;
                    obstacles[column, stadiumLanding] = obstacle;
                    MoveStadium(obstacle, column, stadiumLanding);
                    continue;
                }
                if (obstacle.Type != BoardObstacleType.FallingUnbreakable) continue;
                if (ShouldFallingObstacleExit(obstacle, column, row))
                {
                    StartObstacleExit(obstacle);
                    continue;
                }
                int landing = FindLandingRow(column, row);
                if (landing == row) continue;
                obstacles[column, row] = null;
                obstacles[column, landing] = obstacle;
                obstacle.MoveTo(landing, WorldPosition(column, landing));
            }
            if (!dropTowers || grid == null) return;
            for (int row = 0; row < totalRows; row++)
                if (grid[column, row] != null && FindLandingRow(column, row) != row)
                    grid[column, row].GetComponent<TowerController>().drop = true;
        }

        public Vector3 WorldPosition(int column, int row)
        {
            Vector3 offset = WorldOffset;
            return offset + Vector3.Scale(new Vector3(column, 0f, totalRows - 2 - row), PieceScale);
        }

        private List<GameObject> instantiatedCells = new List<GameObject>();
        internal IReadOnlyList<GameObject> InstantiatedCells => instantiatedCells;

        public void Load(GameSaveData gameSaveData, ProgressionData progressionData)
        {
            if (game == null)
            {
                game = GameController.instance ?? FindAnyObjectByType<GameController>();
            }

            GenerateNewGrid();
            if (gameSaveData != null)
            {
                bool isLevel = LevelFlow.ActiveSession != null || LevelFlow.IsLevelMode;
                bool hasSavedBoard = gameSaveData.boardState != null && gameSaveData.boardState.Count > 0;
                if (isLevel || gameSaveData.hasActiveRun || hasSavedBoard)
                {
                    LoadBoardState(gameSaveData.boardState);
                }
            }
            CaptureBoardState(); // refresh the intact snapshot with the loaded board
        }

        public void Save(ref GameSaveData gameSaveData, ref ProgressionData progressionData)
        {
            if (gameSaveData == null) gameSaveData = new GameSaveData();
            if (game != null && !game.HasActiveRun)
            {
                gameSaveData.boardState = new List<Vector3>();
                return;
            }
            gameSaveData.boardState = CaptureBoardState();
        }

        /// <summary>
        /// Clears all active towers on the grid and resets the intact board snapshot.
        /// </summary>
        public void ClearBoard()
        {
            _mergeOwner = null;
            onBoardCleared?.Invoke();
            lastIntactBoardState.Clear();
            if (grid != null)
            {
                for (int column = 0; column < totalColumns; column++)
                {
                    for (int row = 0; row < totalRows; row++)
                    {
                        if (grid[column, row] != null)
                        {
                            grid[column, row].GetComponent<TowerController>().enabled = false;
                            Destroy(grid[column, row]);
                            grid[column, row] = null;
                        }
                    }
                }
            }
            if (towersInPlay != null)
            {
                towersInPlay.Clear();
            }
        }

        // Last board snapshot captured while every tower was still alive. Used when a save is
        // requested during scene teardown (towers already destroyed) so the saved board isn't wiped.
        private List<Vector3> lastIntactBoardState = new List<Vector3>();
        private bool isTearingDown;

        private void OnDisable() { isTearingDown = true; }
        private void OnEnable() { isTearingDown = false; }

        public List<Vector3> CaptureBoardState()
        {
            List<Vector3> state = new List<Vector3>();
            if (grid == null || isTearingDown) return new List<Vector3>(lastIntactBoardState);
            for (int column = 0; column < totalColumns; column++)
                for (int row = 0; row < totalRows; row++)
                {
                    GameObject cellTower = grid[column, row];
                    if (!ReferenceEquals(cellTower, null) && cellTower == null)
                    {
                        // Tower destroyed while still referenced by the grid: the scene is unloading.
                        return new List<Vector3>(lastIntactBoardState);
                    }
                    if (cellTower != null)
                    {
                        TowerController tc = cellTower.GetComponent<TowerController>();
                        if (tc != null)
                        {
                            state.Add(new Vector3(column, row, tc.level));
                        }
                    }
                }
            lastIntactBoardState = new List<Vector3>(state);
            return state;
        }

        private void GenerateNewGrid()
        {
            if (instantiatedCells != null)
            {
                for (int i = instantiatedCells.Count - 1; i >= 0; i--)
                {
                    if (instantiatedCells[i] != null)
                    {
                        Destroy(instantiatedCells[i]);
                    }
                }
                instantiatedCells.Clear();
            }

            if (grid != null)
            {
                for (int column = 0; column < totalColumns; column++)
                {
                    for (int row = 0; row < totalRows; row++)
                    {
                        if (grid[column, row] != null)
                        {
                            grid[column, row].GetComponent<TowerController>().enabled = false;
                            Destroy(grid[column, row]);
                            grid[column, row] = null;
                        }
                    }
                }
            }

            grid = new GameObject[totalColumns, totalRows];
            obstacles = new BoardObstacle[totalColumns, totalRows];
            _lastIntactObstacleState.Clear();
            for (int column = 0; column < totalColumns; column++)
            {
                for (int row = 0; row < totalRows - 1; row++)
                {
                    if (!IsAvailable(column, row)) continue;
                    GameObject newCell = Instantiate(cell, WorldPosition(column, row), Quaternion.identity);
                    newCell.transform.localScale = Vector3.Scale(newCell.transform.localScale, PieceScale);
                    Cell cellComponent = newCell.GetComponent<Cell>();
                    cellComponent.col = column;
                    cellComponent.row = row;
                    cellComponent.onCellHitEvent += GetCellHit;
                    instantiatedCells.Add(newCell);
                }
            }
        }

        private void LoadBoardState(List<Vector3> state)
        {
            if (state == null) return;
            if (game == null)
            {
                game = GameController.instance ?? FindAnyObjectByType<GameController>();
            }
            if (game == null || game.tower == null)
            {
                Debug.LogError("Cannot LoadBoardState: game or game.tower is null.");
                return;
            }

            foreach (Vector3 block in state)
            {
                int column = (int)block.x;
                int row = (int)block.y;
                bool spawnRow = row == totalRows - 1;
                if (column < 0 || column >= totalColumns || row < 0 || row >= totalRows ||
                    (!spawnRow && !IsAvailable(column, row)) || block.z < 1 || IsOccupied(column, row))
                {
                    Debug.LogWarning("Skipped invalid saved block at " + block);
                    continue;
                }

                GameObject newTower = Instantiate(game.tower, WorldPosition(column, row), Quaternion.identity);
                newTower.transform.localScale = Vector3.Scale(newTower.transform.localScale, PieceScale);
                grid[column, row] = newTower;
                TowerController tower = newTower.GetComponent<TowerController>();
                tower.state = TowerController.TowerState.grid;
                tower.queue = game.queue;
                tower.grid = this;
                tower.onTowerLevelUpEvent += IncrementLevel;
                tower.level = (int)block.z;
                tower.col = column;
                tower.row = row;
                tower.drop = spawnRow;
                tower.DisplayTowerForCurrentLevel(tower.level);
            }
        }

        public void GetCellHit(int column, int row) { game.GetCellHit(column, row); }
        public void IncrementScore(int towerLevel) { game.IncrementScore(towerLevel); }
        public void IncrementLevel(int towerLevel) { game.IncrementLevel(towerLevel); }
    }
}
