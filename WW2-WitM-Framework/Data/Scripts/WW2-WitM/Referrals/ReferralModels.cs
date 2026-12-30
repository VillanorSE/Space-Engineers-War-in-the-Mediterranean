using System.Collections.Generic;
using System.Xml.Serialization;

namespace WW2WitM.Referrals
{
    [XmlRoot("ReferralConfig")]
    public class ReferralConfig
    {
        public bool Enabled = true;
        public long RewardCredits = 10000000;
        public bool BlockMutualReferral = true;
    }

    [XmlRoot("ReferralData")]
    public class ReferralData
    {
        [XmlArray("Claims")]
        [XmlArrayItem("Claim")]
        public List<ReferralClaim> Claims = new List<ReferralClaim>();

        [XmlArray("PendingNotices")]
        [XmlArrayItem("Notice")]
        public List<PendingReferralNotice> PendingNotices = new List<PendingReferralNotice>();
    }

    public class ReferralClaim
    {
        public ulong ClaimantSteamId;
        public string ClaimantName = "";
        public ulong ReferrerSteamId;
        public string ReferrerName = "";
        public string UtcTimestamp = "";
    }

    public class PendingReferralNotice
    {
        public ulong TargetSteamId;
        public string Message = "";
    }
}
