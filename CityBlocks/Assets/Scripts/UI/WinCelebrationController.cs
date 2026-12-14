using UnityEngine;

namespace UI
{
    [DisallowMultipleComponent]
    public sealed class WinCelebrationController : MonoBehaviour
    {
        [Header("Presentation References")]
        [SerializeField] private ComboCelebrationController _comboCelebration;

        private UIPanelAnimator _panelAnimator;
        private Transform _originalCelebrationParent;
        private int _originalCelebrationSiblingIndex;
        private UnityEngine.UI.Image _celebrationBackdrop;
        private bool _backdropWasEnabled;
        private bool _triggered;

        public bool IsCelebrating => _triggered && _comboCelebration != null && _comboCelebration.IsCelebrating;
        public int PoolCount => _comboCelebration != null ? _comboCelebration.ActiveVfxCount : 0;
        public int ActiveRingCount => IsCelebrating ? _comboCelebration.ActiveVfxCount : 0;

        private void Awake()
        {
            _panelAnimator = GetComponent<UIPanelAnimator>();
        }

        private void OnEnable() { Trigger(); }
        private void OnDisable() { Clear(); }

        private void Update()
        {
            if (_panelAnimator != null && _panelAnimator.IsClosing) Clear();
        }

        public void Trigger()
        {
            if (_triggered || _comboCelebration == null) return;
            _triggered = true;
            if (transform.parent != null)
            {
                MergeMultiplierCounter multiplierCounter = transform.parent.GetComponentInChildren<MergeMultiplierCounter>(true);
                if (multiplierCounter != null) multiplierCounter.ResetCounter();
            }
            _comboCelebration.Bind(Gameplay.GameController.instance);
            Transform celebrationTransform = _comboCelebration.transform;
            _originalCelebrationParent = celebrationTransform.parent;
            _originalCelebrationSiblingIndex = celebrationTransform.GetSiblingIndex();
            _celebrationBackdrop = _comboCelebration.GetComponent<UnityEngine.UI.Image>();
            if (_celebrationBackdrop != null)
            {
                _backdropWasEnabled = _celebrationBackdrop.enabled;
                _celebrationBackdrop.enabled = false;
            }
            // ResultBackdrop is first; the modal card remains above the effect.
            celebrationTransform.SetParent(transform, false);
            celebrationTransform.SetSiblingIndex(1);
            _comboCelebration.TriggerCelebration(3, false);
        }

        // The shared overlay advances itself at runtime. Keep this entry point for previews.
        public void Advance(float delta)
        {
            if (IsCelebrating) _comboCelebration.Advance(delta);
        }

        public void Clear()
        {
            if (_triggered && _comboCelebration != null)
            {
                _comboCelebration.ClearImmediate();
                Transform celebrationTransform = _comboCelebration.transform;
                celebrationTransform.SetParent(_originalCelebrationParent, false);
                celebrationTransform.SetSiblingIndex(_originalCelebrationSiblingIndex);
                if (_celebrationBackdrop != null) _celebrationBackdrop.enabled = _backdropWasEnabled;
            }
            _triggered = false;
        }
    }
}
