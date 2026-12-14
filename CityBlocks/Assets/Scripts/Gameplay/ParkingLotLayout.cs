using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    [DisallowMultipleComponent]
    public sealed class ParkingLotLayout : MonoBehaviour
    {
        [Tooltip("Child markers at the painted parking bays. Position sets the car origin and height; rotation sets its facing.")]
        [SerializeField] private Transform[] _parkingSpots;

        public Transform[] GetValidSpots()
        {
            var spots = new List<Transform>();
            if (_parkingSpots != null)
                foreach (Transform spot in _parkingSpots)
                    if (spot != null && spot != transform && spot.IsChildOf(transform) && !spots.Contains(spot))
                        spots.Add(spot);
            return spots.ToArray();
        }

        public bool IsValid(out string error)
        {
            if (_parkingSpots == null || _parkingSpots.Length == 0)
            {
                error = "Add child parking spot markers at the painted bays and assign them to Parking Spots.";
                return false;
            }
            if (GetValidSpots().Length != _parkingSpots.Length)
            {
                error = "Parking Spots contains missing, duplicate, root or external markers. Only unique child markers can be occupied.";
                return false;
            }
            error = null;
            return true;
        }
    }
}
