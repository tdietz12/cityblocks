using CloudServices;
using TMPro;
using UnityEngine;

namespace UI
{
    /// <summary>Displays the cloud wallet balance; presentation sizing never modifies wallet or progress.</summary>
    public class CoinChipUI : MonoBehaviour
    {
        [Tooltip("Text that displays the balance.")]
        [SerializeField] private TMP_Text balanceLabel;
        [Tooltip("Shown before any balance is known.")]
        [SerializeField] private string unknownText = "–";
        [Tooltip("Nearest control to the right. The coin chip must not grow into it.")]
        [SerializeField] private RectTransform widthBoundary;
        [SerializeField] private float boundarySpacing = 8f;

        private RectTransform chipRect;
        private float baseWidth;
        private float baseFontSize;
        private float labelInsets;
        private bool fitting;
        private readonly Vector3[] boundaryCorners = new Vector3[4];

        private void Awake()
        {
            chipRect = transform as RectTransform;
            if (chipRect == null || balanceLabel == null) return;
            baseWidth = chipRect.rect.width;
            baseFontSize = balanceLabel.fontSize;
            labelInsets = baseWidth - balanceLabel.rectTransform.rect.width;
            balanceLabel.enableAutoSizing = false;
            balanceLabel.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
        }

        private void OnEnable()
        {
            PlayerWallet.Changed += Refresh;
            AccountService.KindChanged += OnAccountChanged;
            Refresh();
        }

        private void OnDisable()
        {
            PlayerWallet.Changed -= Refresh;
            AccountService.KindChanged -= OnAccountChanged;
        }

        private void OnAccountChanged(string kind) => Refresh();

        private void Refresh()
        {
            RenderBalance(PlayerWallet.HasValue ? PlayerWallet.Coins.ToString("N0") : unknownText);
        }

        private void RenderBalance(string value)
        {
            if (balanceLabel == null) return;
            balanceLabel.text = value;
            FitBalance();
        }

        private void OnRectTransformDimensionsChange()
        {
            if (!fitting && baseFontSize > 0) FitBalance();
        }

        private void FitBalance()
        {
            if (fitting || chipRect == null || balanceLabel == null || baseFontSize <= 0) return;
            fitting = true;
            try
            {
                balanceLabel.fontSize = baseFontSize;
                Vector2 preferred = balanceLabel.GetPreferredValues(balanceLabel.text, Mathf.Infinity, Mathf.Infinity);
                float maxWidth = baseWidth;
                var parent = chipRect.parent as RectTransform;
                if (parent != null)
                {
                    Vector3 chipLeft = parent.InverseTransformPoint(chipRect.TransformPoint(new Vector3(chipRect.rect.xMin, 0)));
                    float rightEdge = parent.rect.xMax;
                    if (widthBoundary != null)
                    {
                        widthBoundary.GetWorldCorners(boundaryCorners);
                        rightEdge = parent.InverseTransformPoint(boundaryCorners[0]).x;
                    }
                    maxWidth = Mathf.Max(1f, rightEdge - chipLeft.x - boundarySpacing);
                }
                float desiredWidth = Mathf.Max(baseWidth, Mathf.Ceil(preferred.x) + labelInsets + 1f);
                chipRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, Mathf.Min(desiredWidth, maxWidth));
                float textWidth = Mathf.Max(1f, chipRect.rect.width - labelInsets - balanceLabel.margin.x - balanceLabel.margin.z - 1f);
                float textHeight = Mathf.Max(1f, balanceLabel.rectTransform.rect.height - balanceLabel.margin.y - balanceLabel.margin.w);
                float scale = Mathf.Min(1f, Mathf.Min(textWidth / Mathf.Max(1f, preferred.x), textHeight / Mathf.Max(1f, preferred.y)));
                balanceLabel.fontSize = baseFontSize * scale;
            }
            finally { fitting = false; }
        }
    }
}
