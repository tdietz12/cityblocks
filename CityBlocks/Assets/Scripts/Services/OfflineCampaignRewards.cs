using System;
using System.Collections.Generic;
using System.IO;
using Gameplay;
using UnityEngine;

namespace CloudServices
{
    internal static class OfflineCampaignRewards
    {
        internal const string FileName = "offline-campaign-rewards.json";
        private const string OwnerPrefix = "cityblocks_offline_reward_owner_";
        private const string SignedOut = "!signed-out";
        private static Ledger ledger;
        private static string Environment => CloudBootstrap.EnvironmentName;
        internal static Ledger Current => ledger ??= new Ledger(Path.Combine(Application.persistentDataPath, FileName));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => ledger = null;

        internal static bool TryGetOwner(out string owner)
        {
            owner = AccountService.PlayerId;
            if (!AccountDeletionService.CanMutate) return false;
            if (!string.IsNullOrEmpty(owner)) return !AccountDeletionService.WasOwnerLocallyClosed(owner, Environment);
            owner = PlayerPrefs.GetString(OwnerPrefix + Environment,
                PlayerPrefs.GetString("cityblocks_progress_owner_" + Environment, ""));
            return owner != SignedOut && !AccountDeletionService.HasManualRequestReceipt &&
                (!string.IsNullOrEmpty(owner) ? !AccountDeletionService.WasOwnerLocallyClosed(owner, Environment)
                    : !AccountDeletionService.HasClosedReceiptHistory);
        }

        internal static AwardResult Record(int level, string attempt, RewardAmounts gross)
        {
            if (!TryGetOwner(out string owner)) return AwardResult.Failed;
            var result = Current.Award(Environment, owner, level, attempt, gross);
            if (result == AwardResult.Recorded && !PlayerPrefs.HasKey(OwnerPrefix + Environment))
            {
                PlayerPrefs.SetString(OwnerPrefix + Environment, owner);
                PlayerPrefs.Save();
            }
            return result;
        }

        internal static bool RecoverSpend() => Current.RecoverSpend(LevelProgressStore.HasOfflineRewardOperation);

        internal static bool CanSpendLocally => !CloudBootstrap.IsSignedIn || !ConnectivityService.IsOnline;

        internal static bool HasWinRoute(string attempt) => Current.HasAttempt(Environment, attempt);

        internal static Reward GetWin(string attempt) => TryGetOwner(out string owner)
            ? Current.Find(Environment, owner, attempt) : null;

        internal static long Available(Currency currency) => CanSpendLocally && TryGetOwner(out string owner)
            ? Current.Available(Environment, owner, currency) : 0;

        // The callback must save the supplied run, including the effect and the operation marker,
        // in the same LevelProgressStore write. Do not let the run advance on an unsuccessful save.
        internal static bool TrySpend(LevelRunData run, string operation, Currency currency, int cost, Func<bool> saveEffect)
        {
            if (!CanSpendLocally || run == null || run.offlineRewardOperationId == operation || saveEffect == null ||
                !TryGetOwner(out string owner) || !RecoverSpend() ||
                !Current.ReserveSpend(Environment, owner, run.attemptId, operation, currency, cost)) return false;
            string prior = run.offlineRewardOperationId;
            run.offlineRewardOperationId = operation;
            bool saved = false;
            try
            {
                saved = saveEffect();
                return saved;
            }
            finally
            {
                if (!saved) run.offlineRewardOperationId = prior;
                // If the callback threw after saving, the marker still protects the debit.
                if (saved) Current.FinishSpend(operation, true);
                else RecoverSpend();
            }
        }

        internal static bool ForgetAfterLocalClosure(string owner, string environment) =>
            !CloudBootstrap.IsSignedIn && environment == Environment && Current.ForgetOwner(environment, owner);

        internal static void ObserveSession(string owner)
        {
            string key = OwnerPrefix + Environment;
            string previous = PlayerPrefs.GetString(key, PlayerPrefs.GetString("cityblocks_progress_owner_" + Environment, ""));
            if (!string.IsNullOrEmpty(owner) && !AccountDeletionService.CanMutate) return;
            if (!string.IsNullOrEmpty(owner) && AccountDeletionService.WasOwnerLocallyClosed(owner, Environment)) return;
            if (!string.IsNullOrEmpty(owner) && string.IsNullOrEmpty(previous) && !AccountDeletionService.HasClosedReceiptHistory &&
                !Current.BindFirstOwner(Environment, owner)) return;
            string value = string.IsNullOrEmpty(owner) ? SignedOut : owner;
            if (value == previous && PlayerPrefs.HasKey(key)) return;
            PlayerPrefs.SetString(key, value);
            PlayerPrefs.Save();
        }

        internal enum Currency { Coins, Delete, LevelUp, LookAhead, ExtraTurns }
        internal enum AwardResult { Failed, Recorded, AlreadyRecorded }
        internal enum PaymentState { Available, Frozen, Confirmed, Settled }

        [Serializable]
        internal sealed class Reward
        {
            public RewardAmounts gross;
            public RewardAmounts spent = new RewardAmounts();
            public string owner;
            public string environment;
            public string attempt;
            public int level;
            public PaymentState state;
            public string Contract => FormattableString.Invariant($"v1:{gross.coins}:{gross.deleteUses}:{gross.levelUpUses}:{gross.lookAheadUses}:{gross.extraTurnsUses}");
        }

        [Serializable] private sealed class Allocation { public string attempt; public int amount; }
        [Serializable] private sealed class Debit
        {
            public string id;
            public string run;
            public string owner;
            public string environment;
            public Currency currency;
            public List<Allocation> allocations = new List<Allocation>();
        }
        [Serializable] private sealed class Journal
        {
            public List<Reward> wins = new List<Reward>();
            [SerializeReference] public Debit debit;
        }

        // A single file replace persists the entire transaction. The only in-flight local debit owns a
        // write-ahead record until its operation ID is present in the independently atomic run save.
        internal sealed class Ledger
        {
            private readonly string path;
            private Journal data;
            private bool unreadable;
            internal Ledger(string path)
            {
                this.path = path;
                try
                {
                    data = File.Exists(path) ? JsonUtility.FromJson<Journal>(File.ReadAllText(path)) : new Journal();
                    unreadable = data?.wins == null;
                }
                catch (Exception error) { unreadable = true; Debug.LogError("Cannot read offline campaign rewards: " + error.Message); }
            }

            private bool Commit(Func<Journal, bool> change)
            {
                if (unreadable) return false;
                try
                {
                    var next = JsonUtility.FromJson<Journal>(JsonUtility.ToJson(data));
                    if (!change(next)) return false;
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    string temp = path + ".tmp";
                    File.WriteAllText(temp, JsonUtility.ToJson(next));
                    if (File.Exists(path)) File.Replace(temp, path, null);
                    else File.Move(temp, path);
                    data = next;
                    return true;
                }
                catch (Exception error) { Debug.LogError("Cannot save offline campaign rewards: " + error.Message); return false; }
            }

            internal bool ForgetOwner(string environment, string owner)
            {
                if (unreadable || string.IsNullOrEmpty(owner)) return false;
                if (!data.wins.Exists(w => w.environment == environment && w.owner == owner) &&
                    (data.debit == null || data.debit.environment != environment || data.debit.owner != owner)) return true;
                return Commit(next =>
                {
                    next.wins.RemoveAll(w => w.environment == environment && w.owner == owner);
                    if (next.debit?.environment == environment && next.debit.owner == owner) next.debit = null;
                    return true;
                });
            }

            internal bool BindFirstOwner(string environment, string owner)
            {
                if (unreadable || string.IsNullOrEmpty(owner)) return false;
                if (!data.wins.Exists(win => win.environment == environment && string.IsNullOrEmpty(win.owner))) return true;
                return Commit(next =>
                {
                    foreach (var win in next.wins)
                        if (win.environment == environment && string.IsNullOrEmpty(win.owner)) win.owner = owner;
                    if (next.debit != null && next.debit.environment == environment && string.IsNullOrEmpty(next.debit.owner))
                        next.debit.owner = owner;
                    return true;
                });
            }

            internal bool HasAttempt(string environment, string attempt) => !unreadable &&
                data.wins.Exists(win => win.environment == environment && win.attempt == attempt);

            internal Reward Find(string environment, string owner, string attempt) => unreadable ? null :
                data.wins.Find(win => win.environment == environment && win.owner == owner && win.attempt == attempt);

            internal AwardResult Award(string environment, string owner, int level, string attempt, RewardAmounts gross)
            {
                if (unreadable || level < 1 || gross == null || !gross.IsValid ||
                    !Guid.TryParseExact(attempt, "N", out var id) || id == Guid.Empty) return AwardResult.Failed;
                attempt = id.ToString("N");
                var existing = data.wins.Find(win => win.environment == environment && win.attempt == attempt);
                if (existing != null) return existing.owner == owner && existing.level == level ? AwardResult.AlreadyRecorded : AwardResult.Failed;
                return Commit(next =>
                {
                    next.wins.Add(new Reward { environment = environment, owner = owner, level = level, attempt = attempt,
                        gross = JsonUtility.FromJson<RewardAmounts>(JsonUtility.ToJson(gross)) });
                    return true;
                }) ? AwardResult.Recorded : AwardResult.Failed;
            }

            internal long Available(string environment, string owner, Currency currency)
            {
                if (unreadable || data.debit != null) return 0;
                long available = 0;
                foreach (var win in data.wins)
                    if (win.environment == environment && win.owner == owner && win.state == PaymentState.Available)
                        available += Get(win.gross, currency) - Get(win.spent, currency);
                return available;
            }

            internal bool ReserveSpend(string environment, string owner, string run, string operation, Currency currency, int cost)
            {
                if (cost <= 0 || string.IsNullOrEmpty(run) || string.IsNullOrEmpty(operation) ||
                    Available(environment, owner, currency) < cost) return false;
                return Commit(next =>
                {
                    var debit = new Debit { id = operation, run = run, environment = environment, owner = owner, currency = currency };
                    foreach (var win in next.wins)
                    {
                        if (win.environment != environment || win.owner != owner || win.state != PaymentState.Available) continue;
                        int take = Math.Min(cost, Get(win.gross, currency) - Get(win.spent, currency));
                        if (take <= 0) continue;
                        Set(win.spent, currency, Get(win.spent, currency) + take);
                        debit.allocations.Add(new Allocation { attempt = win.attempt, amount = take });
                        cost -= take;
                        if (cost == 0) break;
                    }
                    if (cost != 0) return false;
                    next.debit = debit;
                    return true;
                });
            }

            internal bool RecoverSpend(Func<string, string, bool?> hasRunProof)
            {
                if (unreadable) return false;
                if (data.debit == null) return true;
                bool? persisted = hasRunProof(data.debit.run, data.debit.id);
                if (persisted == null) return false; // unreadable save, do not guess or settle
                return FinishSpend(data.debit.id, persisted.Value);
            }

            internal bool FinishSpend(string operation, bool effectSaved)
            {
                if (unreadable || data.debit?.id != operation) return false;
                return Commit(next =>
                {
                    var debit = next.debit;
                    if (!effectSaved)
                    {
                        foreach (var allocation in debit.allocations)
                        {
                            var win = next.wins.Find(w => w.environment == debit.environment && w.owner == debit.owner && w.attempt == allocation.attempt);
                            if (win == null || win.state != PaymentState.Available || Get(win.spent, debit.currency) < allocation.amount) return false;
                            Set(win.spent, debit.currency, Get(win.spent, debit.currency) - allocation.amount);
                        }
                    }
                    next.debit = null;
                    return true;
                });
            }

            internal Reward NextToSettle(string environment, string owner, Predicate<Reward> eligible) => unreadable || data.debit != null ? null :
                data.wins.Find(w => w.environment == environment && w.owner == owner && w.state != PaymentState.Settled && eligible(w));

            internal bool Transition(string environment, string owner, string attempt, PaymentState from, PaymentState to)
            {
                if (unreadable || data.debit != null || (int)to != (int)from + 1) return false;
                return Commit(next =>
                {
                    var win = next.wins.Find(w => w.environment == environment && w.owner == owner && w.attempt == attempt);
                    if (win == null || win.state != from) return false;
                    win.state = to;
                    return true;
                });
            }
        }

        private static int Get(RewardAmounts amounts, Currency currency) => currency switch
        {
            Currency.Coins => amounts.coins,
            Currency.Delete => amounts.deleteUses,
            Currency.LevelUp => amounts.levelUpUses,
            Currency.LookAhead => amounts.lookAheadUses,
            Currency.ExtraTurns => amounts.extraTurnsUses,
            _ => throw new ArgumentOutOfRangeException(nameof(currency))
        };

        private static void Set(RewardAmounts amounts, Currency currency, int value)
        {
            switch (currency)
            {
                case Currency.Coins: amounts.coins = value; break;
                case Currency.Delete: amounts.deleteUses = value; break;
                case Currency.LevelUp: amounts.levelUpUses = value; break;
                case Currency.LookAhead: amounts.lookAheadUses = value; break;
                case Currency.ExtraTurns: amounts.extraTurnsUses = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(currency));
            }
        }
    }
}
