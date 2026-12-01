#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace CloudServices.Debugging
{
    /// <summary>Temporary Step 35 device probe. Remove after native results and pending-order cleanup.</summary>
    public sealed class StarterReceiptSpike : MonoBehaviour
    {
        private const string ProductId = "cityblocks.bundle.starter";
        private const string PurchaseId = "RMP_STARTER";
        private const string ProjectId = "59df1639-a463-491f-8463-f5c8050ff1a0";
        private const string BundleId = "com.Unity-Technologies.com.unity.template.CityBlocks";
        private const string JournalKey = "cityblocks_step35_starter_probe_v1";
        private static readonly string[] CurrencyIds = { "COINS", "PU_DELETE", "PU_LOOKAHEAD", "PU_LEVELUP", "PU_EXTRATURNS" };
        private static readonly long[] ExpectedRewards = { 1000, 2, 2, 2, 2 };

        [Serializable]
        private sealed class Journal
        {
            public string owner;
            public string accountToken;
            public string transaction;
            public long[] before;
            public long[] after;
            public bool redemptionStarted;
            public bool granted;
            public bool identityMatched;
            public bool duplicatePassed;
            public bool confirmationStarted;
            public bool confirmed;
        }

        private UnityEngine.Purchasing.StoreController _store;
        private UnityEngine.Purchasing.Product _product;
        private UnityEngine.Purchasing.PendingOrder _pending;
        private Journal _journal;
        private string _owner;
        private long _session;
        private bool _busy;
        private bool _ready;
        private bool _sandboxAcknowledged;
        private bool _visible = true;
        private bool _ownsStore;
        private string _status = "Step 35 only. Use a Sandbox tester; stay in the menu and do not claim/spend rewards during measurements.";
        private Vector2 _scroll;
        private GUIStyle _labelStyle;
        private GUIStyle _buttonStyle;

        private UnityEngine.UI.Image _inputBlocker;

        private void Awake()
        {
            var canvasObject = new GameObject("Step35InputBlocker", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;
            var blockerObject = new GameObject("OpaqueInputShield", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            blockerObject.transform.SetParent(canvasObject.transform, false);
            var rect = (RectTransform)blockerObject.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            _inputBlocker = blockerObject.GetComponent<UnityEngine.UI.Image>();
            _inputBlocker.color = new Color(0.035f, 0.045f, 0.06f, 1f);
            _inputBlocker.raycastTarget = true;
        }

        // Step 35 native checks deferred by user. Deliberately not registered for automatic startup.
        // Keep this probe and any owner-bound journal until later integrated Sandbox testing/cleanup.
        private static void Create()
        {
            if (!Application.isEditor && (Application.platform != RuntimePlatform.IPhonePlayer || !UnityEngine.Debug.isDebugBuild)) return;
            var probe = new GameObject("Step 35 Sandbox Receipt Probe");
            DontDestroyOnLoad(probe);
            probe.AddComponent<StarterReceiptSpike>();
        }

        private bool Guard()
        {
            if (Application.isEditor || Application.platform != RuntimePlatform.IPhonePlayer || !UnityEngine.Debug.isDebugBuild ||
                Application.cloudProjectId != ProjectId || Application.identifier != BundleId || !CloudBootstrap.IsSignedIn ||
                CloudBootstrap.EnvironmentName != "development" || !ConnectivityService.IsOnline || !_sandboxAcknowledged) return false;
            if (!string.IsNullOrEmpty(_owner) && (AccountService.PlayerId != _owner || AccountService.SessionRevision != _session)) return false;
            try
            {
                // Read only the SDK-issued token's routing claims; never log/store the token.
                // Authentication 3.7.4 obtains its actual environment ID from the envId: audience.
                var auth = Unity.Services.Authentication.AuthenticationService.Instance;
                string payload = auth.AccessToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
                payload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
                var claims = Newtonsoft.Json.Linq.JObject.Parse(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
                return auth.Profile == "development" && (string)claims["project_id"] == ProjectId &&
                    (claims["aud"] as Newtonsoft.Json.Linq.JArray)?.Any(a => (string)a == "envId:d2bd855b-8d2a-415c-85cc-ce00b5220dd9") == true;
            }
            catch { return false; }
        }

        private void RequireGuard()
        {
            if (!Guard()) throw new InvalidOperationException("Probe blocked: native development build, project, environment, online state, Sandbox acknowledgement or auth session changed. Pending order retained.");
            if (_journal != null && _journal.owner != _owner) throw new InvalidOperationException("Probe journal belongs to another UGS player. Do not erase it or redeem under this account.");
        }

        private void SaveJournal()
        {
            PlayerPrefs.SetString(JournalKey, JsonUtility.ToJson(_journal));
            PlayerPrefs.Save();
        }

        private void Report(string message)
        {
            _status = message;
            UnityEngine.Debug.Log("[Step35] " + message); // Never log app receipt, JWS, token, exception message or full service response.
        }

        private async void Run(Func<Task> operation)
        {
            if (_busy) return;
            _busy = true;
            try { await operation(); }
            catch (Unity.Services.Economy.EconomyAppleAppStorePurchaseFailedException ex)
            {
                Report("Economy rejected redemption: " + ex.Data?.Verification?.Status + "; code=" + ex.ErrorCode + "; reason=" + ex.Reason + ". Pending retained. Check receipt freshness/mapping/publish/policy before any fallback.");
            }
            catch (Unity.Services.Economy.EconomyException ex)
            {
                Report("Economy request failed: code=" + ex.ErrorCode + "; reason=" + ex.Reason + ". Outcome may be uncertain; pending/journal retained.");
            }
            catch (InvalidOperationException ex) { Report(ex.Message); }
            catch (Exception ex) { Report("Probe failed: " + ex.GetType().Name + ". Pending/journal retained; no automatic retry."); }
            finally { _busy = false; }
        }

        private async Task PrepareAsync()
        {
            RequireGuard();
            if (_ownsStore) throw new InvalidOperationException("Store already initialized. Relaunch to reset a changed session; do not erase the journal.");
            _owner = AccountService.PlayerId;
            _session = AccountService.SessionRevision;
            string saved = PlayerPrefs.GetString(JournalKey, "");
            if (!string.IsNullOrEmpty(saved)) _journal = JsonUtility.FromJson<Journal>(saved) ?? throw new InvalidOperationException("Unreadable probe journal; do not erase.");
            RequireGuard();
            if (!await PlayerWallet.RefreshAsync()) throw new InvalidOperationException("Wallet/bootstrap must finish successfully before measuring purchases.");
            RequireGuard();
            await Unity.Services.Economy.EconomyService.Instance.Configuration.SyncConfigurationAsync();
            RequireGuard();
            var definition = Unity.Services.Economy.EconomyService.Instance.Configuration.GetRealMoneyPurchase(PurchaseId);
            if (definition == null || definition.StoreIdentifiers?.AppleAppStore != ProductId || definition.Rewards == null || definition.Rewards.Count != CurrencyIds.Length)
                throw new InvalidOperationException("Published development Starter mapping/rewards mismatch; purchase blocked.");
            for (int i = 0; i < CurrencyIds.Length; i++)
                if (definition.Rewards.Count(r => r.Item.GetReferencedConfigurationItem().Id == CurrencyIds[i] && r.Amount == ExpectedRewards[i]) != 1)
                    throw new InvalidOperationException("Published Starter reward mismatch; purchase blocked.");

            // The existing provider returns from Awake without connecting when these IDs are empty.
            // Match its existing catalog convention and refuse to compete with any configured runtime store.
            if (Resources.LoadAll<Gameplay.StoreOfferDefinition>("StoreOffers").Any(o => o != null && !string.IsNullOrWhiteSpace(o.productId)))
                throw new InvalidOperationException("Existing provider has configured products. Isolated spike blocked to avoid two purchase handlers.");
            _store = UnityEngine.Purchasing.UnityIAPServices.StoreController();
            _ownsStore = true;
            _store.OnStoreConnected += OnStoreConnected;
            _store.OnStoreDisconnected += OnStoreDisconnected;
            _store.OnProductsFetched += OnProductsFetched;
            _store.OnProductsFetchFailed += OnProductsFetchFailed;
            _store.OnPurchasesFetched += OnPurchasesFetched;
            _store.OnPurchasesFetchFailed += OnPurchasesFetchFailed;
            _store.OnPurchasePending += OnPending;
            _store.OnPurchaseConfirmed += OnConfirmed;
            _store.OnPurchaseFailed += OnFailed;
            _store.OnPurchaseDeferred += OnDeferred;
            _store.OnAuthAccountChanged += OnStoreAccountChanged;
            await _store.Connect();
        }

        private void OnStoreConnected()
        {
            if (!Guard()) { Report("Store connected after session change; blocked."); return; }
            if (_journal != null) _store.AppleStoreExtendedService?.SetAppAccountToken(Guid.Parse(_journal.accountToken));
            _store.FetchProducts(new List<UnityEngine.Purchasing.ProductDefinition>
            {
                new UnityEngine.Purchasing.ProductDefinition(ProductId, UnityEngine.Purchasing.ProductType.Consumable)
            });
        }

        private void OnProductsFetched(List<UnityEngine.Purchasing.Product> products)
        {
            if (!Guard()) { Report("Product response discarded after session change."); return; }
            _product = products.SingleOrDefault(p => p.definition.id == ProductId && p.definition.storeSpecificId == ProductId);
            _ready = _product != null && _product.availableToPurchase && _product.metadata.isoCurrencyCode == "USD";
            Report(_ready ? "Starter fetched: " + _product.metadata.localizedPriceString + " USD. Development config matches. Fetching pending orders; no auto redemption." : "Starter unavailable or non-USD storefront. This US-price spike is blocked; no guessed cost conversion.");
            _store.FetchPurchases();
        }

        private async Task BuyAsync()
        {
            RequireGuard();
            if (!_ready || _journal != null || _pending != null) throw new InvalidOperationException("Only one Starter test purchase is allowed per probe journal. Resolve existing order; do not erase it.");
            if (_product.metadata.localizedPrice != 4.99m) throw new InvalidOperationException("Expected approved US Starter price $4.99; inspect Apple configuration before buying.");
            var before = await ReadBalancesAsync();
            RequireGuard();
            _journal = new Journal { owner = _owner, accountToken = Guid.NewGuid().ToString(), before = before };
            SaveJournal(); // Persist ownership/baseline before showing the Apple purchase sheet.
            _store.AppleStoreExtendedService.SetAppAccountToken(Guid.Parse(_journal.accountToken));
            Report("Opening Apple Sandbox purchase sheet. Cancel if it is not Sandbox. Order will stay pending until explicit test actions.");
            _store.PurchaseProduct(_product);
        }

        private void OnPending(UnityEngine.Purchasing.PendingOrder order)
        {
            if (!Guard() || _journal == null || _journal.owner != _owner) { Report("Unowned/stale-session order received; untouched and unconfirmed."); return; }
            var items = order?.CartOrdered?.Items()?.ToList();
            if (items == null || items.Count != 1 || items[0].Quantity != 1 || items[0].Product.definition.storeSpecificId != ProductId ||
                order.Info?.Apple == null || string.IsNullOrWhiteSpace(order.Info.TransactionID) ||
                order.Info.Apple.AppAccountToken?.ToString() != _journal.accountToken ||
                (!string.IsNullOrEmpty(_journal.transaction) && _journal.transaction != order.Info.TransactionID))
            { Report("Order identity/product/quantity/account-token mismatch. Untouched; do not confirm."); return; }
            _journal.transaction = order.Info.TransactionID;
            SaveJournal();
            _pending = order;
            Report("Owned pending Starter tx=" + _journal.transaction + "; raw AppReceipt present=" + !string.IsNullOrEmpty(order.Info.Apple.AppReceipt) +
                "; JWS present=" + !string.IsNullOrEmpty(order.Info.Apple.jwsRepresentation) + "; previous server grant=" + _journal.granted + ". No automatic redemption/confirmation.");
        }

        private async Task<long[]> ReadBalancesAsync()
        {
            RequireGuard();
            var result = await Unity.Services.Economy.EconomyService.Instance.PlayerBalances.GetBalancesAsync();
            RequireGuard();
            var balances = result.Balances.ToList();
            while (result.HasNext)
            {
                result = await result.GetNextAsync();
                RequireGuard();
                balances.AddRange(result.Balances);
            }
            return CurrencyIds.Select(id => balances.SingleOrDefault(b => b.CurrencyId == id)?.Balance ?? 0).ToArray();
        }

        private string _refreshedReceipt;

        private Task RefreshReceiptAsync()
        {
            RequireGuard();
            if (_store?.AppleStoreExtendedPurchaseService == null || _pending == null)
                throw new InvalidOperationException("Fetch the owned pending Apple transaction first.");
            var completion = new TaskCompletionSource<bool>();
            string transaction = _journal.transaction;
            // IAP 5.4.3 retains this obsolete-but-available app-receipt API specifically for receipt-based validation.
            // No StoreKit switch or package changes; the spike must observe native behavior.
            _store.AppleStoreExtendedPurchaseService.RefreshAppReceipt(receipt =>
            {
                if (Guard() && _journal.transaction == transaction)
                {
                    _refreshedReceipt = receipt;
                    Report("Native app-receipt refresh completed; receipt present=" + !string.IsNullOrWhiteSpace(receipt) + ". No automatic redemption.");
                }
                else Report("Receipt refresh discarded after session change; pending retained.");
                completion.TrySetResult(true);
            }, error =>
            {
                Report("Native app-receipt refresh failed. Pending retained; no credentials or receipt logged.");
                completion.TrySetResult(false);
            });
            return completion.Task;
        }

        private string Receipt()
        {
            RequireGuard();
            if (_pending == null || _journal == null || _pending.Info.TransactionID != _journal.transaction)
                throw new InvalidOperationException("No owned pending transaction. Fetch pending orders first.");
            string receipt = !string.IsNullOrWhiteSpace(_refreshedReceipt) ? _refreshedReceipt : _pending.Info.Apple.AppReceipt;
            if (string.IsNullOrWhiteSpace(receipt))
            {
                var wrapper = Newtonsoft.Json.Linq.JObject.Parse(_pending.Info.Receipt ?? "{}");
                if ((string)wrapper["Store"] != "AppleAppStore") throw new InvalidOperationException("Missing Apple AppReceipt. Not an Apple receipt wrapper.");
                receipt = (string)wrapper["Payload"];
            }
            if (string.IsNullOrWhiteSpace(receipt) || receipt.Contains(".") || receipt.TrimStart().StartsWith("{"))
                throw new InvalidOperationException("Missing/stale or wrong-format app receipt. Refresh receipt/fetch on device; do not send JWS or Unity JSON.");
            var bytes = Convert.FromBase64String(receipt);
            if (bytes.Length == 0 || bytes[0] != 0x30) throw new InvalidOperationException("App receipt is not base64 ASN.1 data; purchase retained.");
            return receipt;
        }

        private static bool Same(long[] a, long[] b) => a != null && b != null && a.SequenceEqual(b);
        private static bool ExpectedDelta(long[] before, long[] after) => before != null && after != null && before.Length == CurrencyIds.Length &&
            after.Length == CurrencyIds.Length && Enumerable.Range(0, CurrencyIds.Length).All(i => after[i] - before[i] == ExpectedRewards[i]);

        private bool ServerIdentityMatches(string data)
        {
            // Only a service-returned parsed Apple receipt can establish receipt/order correspondence here.
            // If the service returns no parsed identity, report unverified and leave the order pending.
            try
            {
                var root = Newtonsoft.Json.Linq.JObject.Parse(data ?? "{}");
                var receipt = root["receipt"] ?? root;
                var transactions = receipt["in_app"] as Newtonsoft.Json.Linq.JArray;
                return (string)receipt["bundle_id"] == BundleId && transactions != null &&
                    transactions.Count(t => (string)t["product_id"] == ProductId) == 1 && transactions.Any(t =>
                    (string)t["product_id"] == ProductId && (string)t["transaction_id"] == _journal.transaction && (string)t["quantity"] == "1");
            }
            catch { return false; }
        }

        private async Task RedeemAsync()
        {
            string receipt = Receipt();
            if (_journal.redemptionStarted) throw new InvalidOperationException("A redemption was already started. Do not blindly retry; use the explicit duplicate/recovery check for this same owned transaction.");
            if (!Same(_journal.before, await ReadBalancesAsync())) throw new InvalidOperationException("Balances changed since purchase baseline. Stop and inspect daily/welcome/spend/concurrent activity; no redemption sent.");
            RequireGuard();
            _journal.redemptionStarted = true;
            SaveJournal();
            var result = await Unity.Services.Economy.EconomyService.Instance.Purchases.RedeemAppleAppStorePurchaseAsync(
                new Unity.Services.Economy.RedeemAppleAppStorePurchaseArgs(PurchaseId, receipt, 499, "USD"));
            RequireGuard();
            var after = await ReadBalancesAsync();
            bool rewardsMatch = result.Rewards?.Currency != null && result.Rewards.Currency.Count == CurrencyIds.Length &&
                Enumerable.Range(0, CurrencyIds.Length).All(i => result.Rewards.Currency.Count(r => r.Id == CurrencyIds[i] && r.Amount == ExpectedRewards[i]) == 1) &&
                (result.Rewards.Inventory == null || result.Rewards.Inventory.Count == 0);
            _journal.after = after;
            _journal.granted = result.Verification?.Status == Unity.Services.Economy.Model.AppleVerification.StatusOptions.VALID && rewardsMatch && ExpectedDelta(_journal.before, after);
            _journal.identityMatched = ServerIdentityMatches(result.Verification?.Store?.Receipt);
            SaveJournal();
            Report("Redemption status=" + result.Verification?.Status + "; exact reward response + balance delta=" + _journal.granted +
                "; service receipt identity=" + _journal.identityMatched + "; balances=" + string.Join(",", after) + ". Order deliberately unconfirmed. Kill/relaunch now to check redelivery.");
            if (_journal.granted) await PlayerWallet.RefreshAsync();
        }

        private async Task DuplicateAsync()
        {
            string receipt = Receipt();
            if (!_journal.redemptionStarted) throw new InvalidOperationException("Redeem the owned purchase first.");
            var before = await ReadBalancesAsync();
            RequireGuard();
            Unity.Services.Economy.Model.RedeemAppleAppStorePurchaseResult result;
            try
            {
                result = await Unity.Services.Economy.EconomyService.Instance.Purchases.RedeemAppleAppStorePurchaseAsync(
                    new Unity.Services.Economy.RedeemAppleAppStorePurchaseArgs(PurchaseId, receipt, 499, "USD"));
            }
            catch (Unity.Services.Economy.EconomyAppleAppStorePurchaseFailedException ex) { result = ex.Data; }
            RequireGuard();
            var after = await ReadBalancesAsync();
            _journal.duplicatePassed = _journal.granted && Same(_journal.after, before) && Same(before, after) &&
                result?.Verification?.Status == Unity.Services.Economy.Model.AppleVerification.StatusOptions.INVALIDALREADYREDEEMED;
            _journal.identityMatched |= ServerIdentityMatches(result?.Verification?.Store?.Receipt);
            SaveJournal();
            Report("Duplicate/recovery status=" + result?.Verification?.Status + "; balances unchanged=" + Same(before, after) +
                "; duplicate proof=" + _journal.duplicatePassed + "; service identity=" + _journal.identityMatched +
                ". An uncertain first grant is NOT assumed resolved by this check; keep pending for review.");
        }

        private async Task ConfirmAsync()
        {
            RequireGuard();
            if (_pending == null || !_journal.granted || !_journal.identityMatched || !_journal.duplicatePassed ||
                !Same(_journal.after, await ReadBalancesAsync())) throw new InvalidOperationException("Confirmation blocked: exact grant, service identity, duplicate proof and unchanged balances must all pass.");
            RequireGuard();
            _journal.confirmationStarted = true;
            SaveJournal();
            _store.ConfirmPurchase(_pending);
            Report("Confirmation requested after verified server grant/identity/duplicate checks. Wait for native confirmed event.");
        }

        private void OnConfirmed(UnityEngine.Purchasing.Order order)
        {
            if (!Guard() || _journal == null || order?.Info?.TransactionID != _journal.transaction || !_journal.confirmationStarted) return;
            if (order is UnityEngine.Purchasing.ConfirmedOrder)
            { _journal.confirmed = true; SaveJournal(); _pending = null; Report("Native confirmation succeeded for tx=" + _journal.transaction + ". Keep evidence and remove harness after review; no second purchase."); }
            else Report("Native confirmation failed; journal and pending retained.");
        }

        private void OnStoreDisconnected(UnityEngine.Purchasing.StoreConnectionFailureDescription failure) { _ready = false; Report("Store disconnected; pending retained."); }
        private void OnProductsFetchFailed(UnityEngine.Purchasing.ProductFetchFailed failure) { _ready = false; Report("Product fetch failed: " + failure.FailureReason); }
        private void OnPurchasesFetched(UnityEngine.Purchasing.Orders orders) { foreach (var order in orders.PendingOrders) OnPending(order); }
        private void OnPurchasesFetchFailed(UnityEngine.Purchasing.PurchasesFetchFailureDescription failure) { Report("Pending fetch failed: " + failure.FailureReason); }
        private void OnFailed(UnityEngine.Purchasing.FailedOrder order) { Report("Purchase failed: " + order.FailureReason + ". Owner journal retained; do not clear uncertain orders."); }
        private void OnDeferred(UnityEngine.Purchasing.DeferredOrder order) { Report("Purchase deferred. No grants; wait for Apple approval."); }
        private void OnStoreAccountChanged() { _ready = false; _pending = null; Report("Native store account changed. Test blocked; relaunch with original accounts before fetching fresh products/orders."); _session = long.MinValue; }

        private void OnDestroy()
        {
            if (!_ownsStore || _store == null) return;
            _store.OnStoreConnected -= OnStoreConnected;
            _store.OnStoreDisconnected -= OnStoreDisconnected;
            _store.OnProductsFetched -= OnProductsFetched;
            _store.OnProductsFetchFailed -= OnProductsFetchFailed;
            _store.OnPurchasesFetched -= OnPurchasesFetched;
            _store.OnPurchasesFetchFailed -= OnPurchasesFetchFailed;
            _store.OnPurchasePending -= OnPending;
            _store.OnPurchaseConfirmed -= OnConfirmed;
            _store.OnPurchaseFailed -= OnFailed;
            _store.OnPurchaseDeferred -= OnDeferred;
            _store.OnAuthAccountChanged -= OnStoreAccountChanged;
        }

        private void OnGUI()
        {
            if (_inputBlocker != null) _inputBlocker.enabled = _visible;
            if (_labelStyle == null) { _labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, wordWrap = true }; _buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 16, wordWrap = true }; }
            Matrix4x4 oldMatrix = GUI.matrix;
            bool oldEnabled = GUI.enabled;
            float scale = Screen.width / 420f;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            float top = (Screen.height - Screen.safeArea.yMax) / scale;
            if (!_visible)
            { if (GUI.Button(new Rect(10, top + 10, 210, 44), "Step 35 probe", _buttonStyle)) _visible = true; GUI.matrix = oldMatrix; return; }
            GUILayout.BeginArea(new Rect(8, top + 8, 404, Mathf.Max(100, Screen.safeArea.height / scale - 16)), GUI.skin.box);
            _scroll = GUILayout.BeginScrollView(_scroll);
            GUILayout.Label("TEMPORARY • Step 35 • DEVELOPMENT", _labelStyle);
            GUILayout.Label(Application.isEditor ? "Editor: native actions blocked. Build to iPhone with Development Build enabled." : "UGS: " + CloudBootstrap.EnvironmentName + "\nPlayer: " + AccountService.PlayerId, _labelStyle);
            GUILayout.Label(_status, _labelStyle);
            _sandboxAcknowledged = GUILayout.Toggle(_sandboxAcknowledged, "I am using Apple Sandbox (US storefront).", _buttonStyle, GUILayout.MinHeight(44));
            GUI.enabled = !_busy && Guard();
            if (GUILayout.Button("1. Prepare / fetch Starter", _buttonStyle, GUILayout.MinHeight(44))) Run(PrepareAsync);
            GUI.enabled = !_busy && Guard() && _ready && _journal == null;
            if (GUILayout.Button("2. Buy Starter once ($4.99 Sandbox)", _buttonStyle, GUILayout.MinHeight(44))) Run(BuyAsync);
            GUI.enabled = !_busy && Guard() && _store != null;
            if (GUILayout.Button("Fetch pending (after relaunch/receipt refresh)", _buttonStyle, GUILayout.MinHeight(44))) _store.FetchPurchases();
            GUI.enabled = !_busy && Guard() && _pending != null;
            if (GUILayout.Button("Refresh native app receipt (may prompt sign-in)", _buttonStyle, GUILayout.MinHeight(44))) Run(RefreshReceiptAsync);
            if (GUILayout.Button("3. Redeem raw app receipt (one attempt)", _buttonStyle, GUILayout.MinHeight(44))) Run(RedeemAsync);
            if (GUILayout.Button("4. Duplicate / uncertain-outcome check", _buttonStyle, GUILayout.MinHeight(44))) Run(DuplicateAsync);
            if (GUILayout.Button("5. Confirm only after all proof passes", _buttonStyle, GUILayout.MinHeight(44))) Run(ConfirmAsync);
            GUI.enabled = !_busy;
            if (GUILayout.Button("Hide probe (do not play/claim during test)", _buttonStyle, GUILayout.MinHeight(44))) _visible = false;
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            GUI.enabled = oldEnabled;
            GUI.matrix = oldMatrix;
        }
    }
}
#endif
