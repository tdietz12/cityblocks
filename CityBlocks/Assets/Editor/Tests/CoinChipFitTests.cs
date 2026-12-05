using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class CoinChipFitTests
    {
        [MenuItem("Tools/City Blocks/Tests/Coin Chip Fit Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run in Edit Mode.");
            SessionState.SetBool("CoinChipFitTests.Passed", false);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var scene = EditorSceneManager.GetActiveScene();
            var source = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<global::UI.CoinChipUI>(true)).Single();
            var fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(fixture);
            int checks = 0;
            void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
            try
            {
                var top = new GameObject("Detached TopBar", typeof(RectTransform), typeof(Canvas)); top.SetActive(false);
                top.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
                var parent = (RectTransform)top.transform; parent.sizeDelta = new Vector2(393, 120);
                var copy = UnityEngine.Object.Instantiate(source.gameObject, parent, false);
                var chip = copy.GetComponent<global::UI.CoinChipUI>(); chip.enabled = false;
                var chipRect = (RectTransform)copy.transform;
                var label = (TMPro.TMP_Text)typeof(global::UI.CoinChipUI).GetField("balanceLabel", flags).GetValue(chip);
                var neighbor = new GameObject("OfflineIndicator", typeof(RectTransform)); neighbor.transform.SetParent(parent, false);
                var boundary = (RectTransform)neighbor.transform;
                boundary.anchorMin = boundary.anchorMax = new Vector2(.5f, 1);
                boundary.pivot = new Vector2(.5f, 1); boundary.sizeDelta = new Vector2(104, 32); boundary.anchoredPosition = new Vector2(0, -64);
                typeof(global::UI.CoinChipUI).GetField("widthBoundary", flags).SetValue(chip, boundary);
                float originalHeight = chipRect.rect.height, originalFont = label.fontSize;
                Vector2 iconSize = ((RectTransform)copy.transform.GetChild(0)).sizeDelta;
                typeof(global::UI.CoinChipUI).GetMethod("Awake", flags).Invoke(chip, null);
                top.SetActive(true);
                var render = typeof(global::UI.CoinChipUI).GetMethod("RenderBalance", flags);
                foreach (float width in new[] { 320f, 393f, 430f })
                {
                    parent.sizeDelta = new Vector2(width, 120);
                    foreach (string balance in new[] { "–", "0", "999", "26,040", "61,040", "999,999", "9,223,372,036,854,775,807" })
                    {
                        render.Invoke(chip, new object[] { balance });
                        label.ForceMeshUpdate(true);
                        Check(label.text == balance, "Balance was abbreviated or changed.");
                        Check(label.textInfo.lineCount == 1, "Coin balance wrapped: " + balance);
                        Check(label.preferredWidth <= label.rectTransform.rect.width + 1, "Balance does not fit: " + balance + " at " + width);
                        Check(label.preferredHeight <= label.rectTransform.rect.height + 1, "Balance too tall.");
                        Check(label.fontSize > 0 && label.fontSize <= originalFont, "Font enlarged beyond original style.");
                        Check(!label.enableAutoSizing, "Continuous TMP auto-sizing enabled.");
                        var chipCorners = new Vector3[4]; var edgeCorners = new Vector3[4];
                        chipRect.GetWorldCorners(chipCorners); boundary.GetWorldCorners(edgeCorners);
                        Check(chipCorners[2].x <= edgeCorners[0].x - 7.9f, "Coin chip overlaps neighboring control.");
                        Check(chipRect.rect.height == originalHeight && ((RectTransform)copy.transform.GetChild(0)).sizeDelta == iconSize, "Chip height or icon changed.");
                    }
                }
                parent.sizeDelta = new Vector2(393, 120);
                render.Invoke(chip, new object[] { "26,040" });
                Check(chipRect.rect.width > 84 && Mathf.Approximately(label.fontSize, originalFont), "Normal five-digit balance should grow chip without shrinking font.");
                render.Invoke(chip, new object[] { "0" });
                Check(Mathf.Approximately(chipRect.rect.width, 84) && Mathf.Approximately(label.fontSize, originalFont), "Small balance did not restore original appearance.");
            }
            finally
            {
                EditorSceneManager.SetActiveScene(scene); EditorSceneManager.CloseScene(fixture, true);
            }
            SessionState.SetBool("CoinChipFitTests.Passed", true);
            Debug.Log("[Coin Chip Fit] " + checks + " checks passed; wallet/progress untouched.");
        }
    }
}
