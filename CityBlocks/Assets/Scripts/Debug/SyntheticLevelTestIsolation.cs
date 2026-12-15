#if UNITY_EDITOR
using System;
using System.Globalization;

namespace CityBlocks.Testing
{
    // Not a gameplay option or define. Armed only by the isolated synthetic parity harness.
    public static class SyntheticLevelTestIsolation
    {
        public const string StateKey = "CityBlocks.LevelParity.State";
        public const string DeadlineKey = "CityBlocks.LevelParity.Deadline";
        public static bool IsActive
        {
            get
            {
                if (!UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) return false;
                string state = UnityEditor.SessionState.GetString(StateKey, "Idle");
                if (state != "Armed" && state != "Running") return false;
                return double.TryParse(UnityEditor.SessionState.GetString(DeadlineKey, ""), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double deadline) && UnityEditor.EditorApplication.timeSinceStartup < deadline;
            }
        }
    }
}
#endif
