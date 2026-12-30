using System.Linq;
using Gameplay;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace CityBlocks.EditorTools
{
    public sealed class LevelPrefabBuildValidation : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;
        public void OnPreprocessBuild(BuildReport report)
        {
            ValidateAll();
            try { RewardConfigurationExport.ValidateCampaignRewards(); }
            catch (System.Exception error) { throw new BuildFailedException(error.Message); }
        }

        public static void ValidateAll()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:LevelDefinition", new[] { "Assets/Resources/Levels" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                LevelDefinition level = AssetDatabase.LoadAssetAtPath<LevelDefinition>(path);
                if (!level.IsValid(out string error)) throw new BuildFailedException(path + ": " + error);
                if (!level.UsesPrefabDefinition) continue;
                foreach (GameObject prefab in level.PrefabGrid.SelectMany(row => row.cells).Where(prefab => prefab != null)
                    .Concat(level.OrderedQueue.Select(entry => entry.prefab)).Concat(level.WeightedQueue.Select(entry => entry.prefab)))
                    if (!EditorUtility.IsPersistent(prefab) || !PrefabUtility.IsPartOfPrefabAsset(prefab) || prefab.transform.parent != null)
                        throw new BuildFailedException(path + ": '" + prefab.name + "' must be a prefab asset root, not a scene object or child.");
                foreach (GameObject step in level.OrderedQueue.SelectMany(entry => entry.tutorialSteps))
                    if (!EditorUtility.IsPersistent(step) || !PrefabUtility.IsPartOfPrefabAsset(step))
                        throw new BuildFailedException(path + ": tutorial step '" + step.name + "' must be a prefab asset.");
            }
        }
    }
}
