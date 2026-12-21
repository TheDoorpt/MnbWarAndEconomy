using TaleWorlds.SaveSystem;

namespace WarAndEconomy.Economy.FirstChain {
    /// <summary>The flat persisted record of the single test supply assignment.</summary>
    /// <remarks>
    /// Plan §14: one assignment with one shipment at a time; the record stores the address,
    /// the quota, the phase, and the T04 production observation. The behavior stores it
    /// through <c>SyncData</c> and the definer registers it on the reserved base.
    /// </remarks>
    public struct SupplyStateRecord {
        /// <summary>The save schema version; only <c>1</c> is supported.</summary>
        [SaveableField(1)]
        public int Schema;

        /// <summary>The source village string ID; empty when no assignment exists.</summary>
        [SaveableField(2)]
        public string VillageId;

        /// <summary>The receiver town string ID; empty when no assignment exists.</summary>
        [SaveableField(3)]
        public string ReceiverTownId;

        /// <summary>The reserved item string ID (the test chain reserves iron).</summary>
        [SaveableField(4)]
        public string ItemId;

        /// <summary>The positive per-trip quota of one assignment.</summary>
        [SaveableField(5)]
        public int Quota;

        /// <summary>Whether the assignment accepts new reservations.</summary>
        [SaveableField(6)]
        public bool Enabled;

        /// <summary>The persisted shipment phase.</summary>
        [SaveableField(7)]
        public SupplyPhase Phase;

        /// <summary>The persistent shipment ID; zero until the first real loading.</summary>
        [SaveableField(8)]
        public long ShipmentId;

        /// <summary>The string ID of the reserved carrier party; empty until loading.</summary>
        [SaveableField(9)]
        public string CarrierPartyId;

        /// <summary>The campaign day of the proven native loading; zero until then.</summary>
        [SaveableField(10)]
        public int LoadedDay;

        /// <summary>The campaign day of the proven departure; zero until then.</summary>
        [SaveableField(11)]
        public int DepartedDay;

        /// <summary>The first blocking fault; empty while healthy.</summary>
        [SaveableField(12)]
        public string Fault;

        /// <summary>The campaign day of the last observed iron production; zero when none.</summary>
        [SaveableField(13)]
        public int ProducedDay;

        /// <summary>The produced amount of the last observed production.</summary>
        [SaveableField(14)]
        public int ProducedAmount;

        /// <summary>The village remainder after the last observed production.</summary>
        [SaveableField(15)]
        public int ProducedRemainder;
    }
}