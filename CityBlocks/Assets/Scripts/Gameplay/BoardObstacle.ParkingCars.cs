using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    public partial class BoardObstacle
    {
        [Header("Parking Cars")]
        [Tooltip("Decorative car prefabs allowed for random selection. Repeats are allowed; empty entries are ignored. Use art-only prefabs without gameplay scripts.")]
        [SerializeField] private GameObject[] _carPrefabs;
        [Tooltip("Local XYZ size multiplier for cars. Lot scale also applies. Parking spot markers control car position and facing.")]
        [SerializeField] private Vector3 _carScale = Vector3.one;

        [Header("Parking Structure")]
        [Tooltip("Vertical distance between the three parking lot decks in local units.")]
        [SerializeField, Min(0.01f)] private float _parkingDeckSpacing = 0.2f;
        private Transform _parkingDecks;
        private readonly GameObject[][] _structureCars = new GameObject[3][];

        private void CreateParkingStructureDecks()
        {
            if (_parkingDecks != null || _parkingLotTiles == null) return;
            var lots = new List<ParkingLotLayout>();
            foreach (GameObject tile in _parkingLotTiles)
                if (tile != null && tile.TryGetComponent(out ParkingLotLayout layout) && !lots.Contains(layout)) lots.Add(layout);
            if (lots.Count == 0) return;

            var cars = new List<GameObject>();
            if (_carPrefabs != null)
                foreach (GameObject car in _carPrefabs)
                    if (car != null) cars.Add(car);

            // Lot order, rotations, car models and occupied bays are cosmetic only.
            var random = new System.Random(System.Guid.NewGuid().GetHashCode());
            for (int i = lots.Count - 1; i > 0; i--)
            {
                int other = random.Next(i + 1);
                (lots[i], lots[other]) = (lots[other], lots[i]);
            }

            var stack = new GameObject("Parking Decks");
            stack.SetActive(false);
            _parkingDecks = stack.transform;
            _parkingDecks.SetParent(transform, false);
            for (int floor = 0; floor < 3; floor++)
            {
                ParkingLotLayout source = lots[floor % lots.Count];
                ParkingLotLayout deck = Instantiate(source, _parkingDecks, false);
                deck.transform.localPosition = _parkingLotTilePosition + Vector3.up * (floor * _parkingDeckSpacing);
                deck.transform.localRotation = Quaternion.Euler(0f, 90f * random.Next(4), 0f) * source.transform.localRotation;
                deck.transform.localScale = Vector3.Scale(source.transform.localScale, _parkingLotTileScale);
                Transform[] spots = deck.GetValidSpots();
                if (spots.Length == 0 || cars.Count == 0) continue;
                int count = ParkingCarCount(Durability, spots.Length);
                var parked = _structureCars[floor] = new GameObject[spots.Length];
                for (int i = 0; i < count; i++)
                {
                    int other = random.Next(i, spots.Length);
                    (spots[i], spots[other]) = (spots[other], spots[i]);
                    parked[i] = SpawnDecorativeCar(cars[random.Next(cars.Count)], spots[i]);
                }
            }
            foreach (Collider collider in stack.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (Collider2D collider in stack.GetComponentsInChildren<Collider2D>(true)) collider.enabled = false;
            stack.SetActive(true);
        }

        private Transform[] _carSpots;
        private GameObject[] _parkedCars;
        private GameObject[] _validCarPrefabs;
        private System.Random _carRandom;
        private bool _carLayoutResolved;
        private int _previewedParkingHits;

        internal void PreviewParkingHit(float duration)
        {
            if (Type != BoardObstacleType.Breakable || _parkedCars == null || Durability <= _previewedParkingHits) return;
            _previewedParkingHits++;
            RemoveParkingCars(Durability - _previewedParkingHits, Application.isPlaying ? duration : 0f);
        }

        internal void CancelParkingHitPreviews()
        {
            if (_previewedParkingHits == 0) return;
            _previewedParkingHits = 0;
            RefreshParkingCars(Durability);
        }

        private void ApplyParkingHit()
        {
            if (_previewedParkingHits > 0)
            {
                _previewedParkingHits--;
                return;
            }
            RemoveParkingCars(Durability, Application.isPlaying ? 0.18f : 0f);
        }

        private void RemoveParkingCars(int remainingDurability, float duration)
        {
            if (_parkedCars != null) RemoveParkingCars(_parkedCars, _parkingLotTileInstance.transform, remainingDurability, duration);
        }

        private void RemoveStructureCars()
        {
            if (_parkingDecks == null) return;
            float duration = Application.isPlaying ? 0.18f : 0f;
            for (int floor = 0; floor < _structureCars.Length; floor++)
                if (_structureCars[floor] != null) RemoveParkingCars(_structureCars[floor], _parkingDecks.GetChild(floor), Durability, duration);
        }

        private static void RemoveParkingCars(GameObject[] parked, Transform deck, int remainingDurability, float duration)
        {
            int targetCount = ParkingCarCount(remainingDurability, parked.Length);
            for (int index = targetCount; index < parked.Length; index++)
            {
                GameObject car = parked[index];
                parked[index] = null;
                if (car == null) continue;
                if (duration > 0f && car.activeInHierarchy)
                {
                    Vector3 center = deck.position;
                    center.y = car.transform.position.y;
                    Vector3 forward = car.transform.parent.forward;
                    // The animation owns the car now, so destroying the lot cannot cut the drive short.
                    car.transform.SetParent(null, true);
                    car.AddComponent<ParkingCarDeparture>().Begin(center, forward, duration);
                }
                else
                {
                    car.SetActive(false);
                    if (Application.isPlaying) Destroy(car);
                    else DestroyImmediate(car);
                }
            }
        }

        public static int ParkingCarCount(int remainingDurability, int spotCount)
        {
            if (remainingDurability <= 0 || spotCount <= 0) return 0;
            if (remainingDurability >= 3) return spotCount;
            float fraction = remainingDurability == 2 ? 0.6f : 0.25f;
            return Mathf.Clamp(Mathf.RoundToInt(spotCount * fraction), 1, spotCount);
        }

        private void RefreshParkingCars(int remainingDurability)
        {
            if (_parkingLotTileInstance == null) return;
            if (!_carLayoutResolved)
            {
                // The car list is authored before spawning. Empty lists intentionally produce no cars.
                var cars = new List<GameObject>();
                if (_carPrefabs != null)
                    foreach (GameObject car in _carPrefabs)
                        if (car != null) cars.Add(car);
                if (cars.Count == 0) return;
                _carLayoutResolved = true;
                ParkingLotLayout layout = _parkingLotTileInstance.GetComponent<ParkingLotLayout>();
                if (layout == null)
                {
                    Debug.LogWarning("Parking lot has no ParkingLotLayout; add child spot markers to its project-owned prefab variant.", this);
                    return;
                }
                if (!layout.IsValid(out string error)) Debug.LogWarning(error, layout);
                _carSpots = layout.GetValidSpots();
                _validCarPrefabs = cars.ToArray();
                _parkedCars = new GameObject[_carSpots.Length];
                // Independent cosmetic RNG: never advance UnityEngine.Random for car choices or spots.
                _carRandom = new System.Random(System.Guid.NewGuid().GetHashCode());
                for (int index = _carSpots.Length - 1; index > 0; index--)
                {
                    int other = _carRandom.Next(index + 1);
                    Transform swap = _carSpots[index];
                    _carSpots[index] = _carSpots[other];
                    _carSpots[other] = swap;
                }
            }
            if (_parkedCars == null) return;
            int targetCount = ParkingCarCount(remainingDurability, _carSpots.Length);
            RemoveParkingCars(remainingDurability, 0f);
            for (int index = 0; index < targetCount; index++)
            {
                if (_parkedCars[index] != null || _carSpots[index] == null) continue;
                GameObject prefab = _validCarPrefabs[_carRandom.Next(_validCarPrefabs.Length)];
                _parkedCars[index] = SpawnDecorativeCar(prefab, _carSpots[index]);
            }
        }

        private GameObject SpawnDecorativeCar(GameObject prefab, Transform spot)
        {
            // Configure while inactive, before any authored scripts/physics can run.
            bool markerActive = spot.gameObject.activeSelf;
            spot.gameObject.SetActive(false);
            GameObject car = Instantiate(prefab, spot, false);
            car.transform.localPosition = Vector3.zero;
            car.transform.localRotation = prefab.transform.localRotation;
            car.transform.localScale = Vector3.Scale(prefab.transform.localScale, _carScale);
            foreach (MonoBehaviour behaviour in car.GetComponentsInChildren<MonoBehaviour>(true)) behaviour.enabled = false;
            foreach (Collider collider in car.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (Collider2D collider in car.GetComponentsInChildren<Collider2D>(true)) collider.enabled = false;
            foreach (Rigidbody body in car.GetComponentsInChildren<Rigidbody>(true))
            {
                body.isKinematic = true;
                body.useGravity = false;
                body.detectCollisions = false;
            }
            foreach (Rigidbody2D body in car.GetComponentsInChildren<Rigidbody2D>(true)) body.simulated = false;
            car.SetActive(true);
            spot.gameObject.SetActive(markerActive);
            return car;
        }
    }
}
