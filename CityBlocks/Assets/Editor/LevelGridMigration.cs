namespace Editor
{
    public static partial class LevelGridMigration
    {
        // Compatibility entry point for old editor callers. The obsolete text-grid menu is retired.
        public static void SyncAllLevels()
        {
            ApplyPrefabMigration();
        }
    }
}
