using UnityEngine;

namespace Gameplay
{
    public partial class BoardObstacle : MonoBehaviour
    {
        [SerializeField] private GameObject _durabilityBadge;
        [SerializeField] private GameObject[] durabilityPips;

        [Header("Damage Feedback")]
        [Tooltip("Effect played whenever a breakable parking lot loses durability.")]
        [SerializeField] private GameObject _damageEffectPrefab;

        [Header("Breakable Tile Visuals")]
        [Tooltip("Add the tile prefabs allowed for random selection. Empty entries are ignored; an empty list keeps the default visual.")]
        [SerializeField] private GameObject[] _parkingLotTiles;
        [Tooltip("Size multiplier for spawned tiles on each local axis. (1, 1, 1) preserves the tile prefab's original size.")]
        [SerializeField] private Vector3 _parkingLotTileScale = Vector3.one;
        [Tooltip("Local position of the spawned tile relative to the obstacle. Does not change its board position or durability pips.")]
        [SerializeField] private Vector3 _parkingLotTilePosition = Vector3.zero;
        [Tooltip("Existing visual to hide when a parking lot tile is spawned.")]
        [SerializeField] private GameObject _defaultTileVisual;
        private GameObject _parkingLotTileInstance;

        private void Awake()
        {
            BoardPieceDefinition piece = GetComponent<BoardPieceDefinition>();
            if (piece != null && piece.Kind == BoardPieceKind.Breakable)
            {
                CreateParkingLotTile();
                RefreshParkingCars(piece.Durability);
            }
        }

        private void CreateParkingLotTile()
        {
            if (_parkingLotTileInstance != null || _parkingLotTiles == null) return;
            int count = 0;
            foreach (GameObject tile in _parkingLotTiles)
                if (tile != null) count++;
            if (count == 0) return;

            int selected = UnityEngine.Random.Range(0, count);
            foreach (GameObject tile in _parkingLotTiles)
            {
                if (tile == null) continue;
                if (selected-- != 0) continue;
                _parkingLotTileInstance = Instantiate(tile, transform, false);
                _parkingLotTileInstance.transform.localPosition = _parkingLotTilePosition;
                _parkingLotTileInstance.transform.localScale = Vector3.Scale(
                    _parkingLotTileInstance.transform.localScale, _parkingLotTileScale);
                _parkingLotTileInstance.transform.localRotation =
                    Quaternion.Euler(0f, UnityEngine.Random.Range(0, 4) * 90f, 0f) *
                    _parkingLotTileInstance.transform.localRotation;
                if (_defaultTileVisual != null) _defaultTileVisual.SetActive(false);
                break;
            }
        }

        public BoardObstacleType Type { get; private set; }
        internal bool CountsAsBreakable => Type == BoardObstacleType.Breakable || Type == BoardObstacleType.ParkingStructure;
        public int Column { get; private set; }
        public int Row { get; private set; }
        public int Durability { get; private set; }
        public string PrefabId { get; private set; }
        public string RequiredPieceId { get; private set; }
        public bool IsMoving => _exiting || transform.position != target ||
                                (_fallingVisual != null && _fallingVisual.IsDriving);
        public bool IsExiting => _exiting;
        public event System.Action<BoardObstacle> ExitCompleted;
        [SerializeField, Min(0.01f)] private float _movementSpeed = 8f;
        private bool _exiting;
        private FallingTrafficJamVisual _fallingVisual;

        public void BeginExit(Vector3 position)
        {
            if (_exiting || Type != BoardObstacleType.FallingUnbreakable) return;
            _exiting = true;
            target = _fallingVisual != null ? _fallingVisual.BeginDrive(position, true) : position;
        }

        public void SetSaveIdentity(string prefabId, string requiredPieceId)
        {
            PrefabId = prefabId;
            RequiredPieceId = requiredPieceId;
        }

        private Vector3 target;

        public void Initialize(BoardObstacleType type, int column, int row, int durability, Vector3 position)
        {
            Type = type;
            Column = column;
            Row = row;
            Durability = durability;
            _exiting = false;
            target = position;
            transform.position = position;
            _previewedParkingHits = 0;
            if (Type == BoardObstacleType.Breakable) CreateParkingLotTile();
            if (Type == BoardObstacleType.ParkingStructure) CreateParkingStructureDecks();
            if (Type == BoardObstacleType.Stadium) CreateStadiumArt();
            if (Type == BoardObstacleType.FallingUnbreakable && TryGetComponent(out _fallingVisual))
                _fallingVisual.ResetDrive();
            RefreshParkingCars(Type == BoardObstacleType.Breakable ? Durability : 0);
            RefreshDurabilityPips();
        }

        public void MoveTo(int row, Vector3 position)
        {
            Row = row;
            target = _fallingVisual != null ? _fallingVisual.BeginDrive(position, false) : position;
        }

        public bool Damage()
        {
            if (Type != BoardObstacleType.Breakable || Durability <= 0) return false;
            Durability--;
            ApplyParkingHit();
            RefreshDurabilityPips();
            PlayDamageEffect();
            return Durability <= 0;
        }

        internal bool ApplyDirectStadiumHit()
        {
            if (Type != BoardObstacleType.ParkingStructure) return Damage();
            if (Durability <= 0) return false;
            Durability--;
            RemoveStructureCars();
            RefreshDurabilityPips();
            PlayDamageEffect();
            return Durability == 0;
        }

        internal void PlayDamageEffect()
        {
            // Keep feedback independent of the lot so it can finish after removal.
            if (Application.isPlaying && _damageEffectPrefab != null)
            {
                GameObject effect = Instantiate(_damageEffectPrefab, transform.position, Quaternion.identity);
                effect.transform.localScale = Vector3.Scale(effect.transform.localScale, transform.lossyScale);
            }
        }

        private void RefreshDurabilityPips()
        {
            bool isBreakable = CountsAsBreakable;
            if (durabilityPips != null)
            {
                for (int index = 0; index < durabilityPips.Length; index++)
                    if (durabilityPips[index] != null)
                        durabilityPips[index].SetActive(isBreakable && index < Durability);
            }

            if (_durabilityBadge != null)
                _durabilityBadge.SetActive(isBreakable && Durability > 0);
        }

        private void Update() => AdvanceMovement(Time.deltaTime);

        private void AdvanceMovement(float deltaTime)
        {
            if (_fallingVisual != null && _fallingVisual.IsDriving)
                _fallingVisual.AdvanceDrive(deltaTime);
            else if (transform.position != target)
            {
                if (Type == BoardObstacleType.Stadium) AdvanceStadiumSlide(deltaTime);
                else transform.position = Vector3.MoveTowards(transform.position, target, deltaTime * _movementSpeed);
            }

            if (_exiting && transform.position == target && (_fallingVisual == null || !_fallingVisual.IsDriving))
            {
                _exiting = false;
                ExitCompleted?.Invoke(this);
            }
        }
    }
}
