using System.Collections.Generic;

namespace CloudServices
{
    public class LevelWinRewardResult
    {
        public string Status;
        public int LevelNumber;
        internal string AttemptId { get; set; }
        public string ServerTimeUtc;
        public string WelcomeOfferExpiresUtc;
        public Dictionary<string, long> Granted = new Dictionary<string, long>();
        public Dictionary<string, long> BalancesAfter = new Dictionary<string, long>();
    }
}
