using System.Collections.Generic;
using TaleWorlds.SaveSystem;

namespace WarAndEconomy.Economy.FirstChain {
    /// <summary>The persisted lifecycle phase of the test smithy.</summary>
    public enum SmithyPhase {
        /// <summary>No smithy setup exists in this campaign.</summary>
        Empty = 0,

        /// <summary>The smithy building is set up in its town.</summary>
        Active = 1
    }

    /// <summary>One persisted item stack line of the smithy stocks or cycle snapshot.</summary>
    public sealed class SmithyStockEntry {
        /// <summary>Creates an empty entry.</summary>
        public SmithyStockEntry() {
        }

        /// <summary>Creates one entry with its control IDs.</summary>
        /// <param name="itemId">The stable item string ID.</param>
        /// <param name="count">The positive item count.</param>
        public SmithyStockEntry(string itemId, int count) {
            ItemId = itemId;
            Count = count;
        }

        /// <summary>The stable item string ID.</summary>
        [SaveableProperty(1)]
        public string ItemId { get; set; } = "";

        /// <summary>The positive item count.</summary>
        [SaveableProperty(2)]
        public int Count { get; set; }
    }

    /// <summary>The flat persisted record of the smithy state (plan §13, P6).</summary>
    /// <remarks>
    /// This struct is the single save carrier of the smithy; the behavior stores its fields
    /// through <c>SyncData</c> and the definer registers the stock-entry container it references.
    /// The active cycle keeps its own frozen inputs, outputs, and times (plan §13.4).
    /// </remarks>
    public struct SmithyStateRecord {
        /// <summary>The save schema version; only <c>1</c> is supported.</summary>
        [SaveableField(1)]
        public int Schema;

        /// <summary>The unique ID of the running or last started production cycle.</summary>
        [SaveableField(16)]
        public long CycleId;

        /// <summary>The persisted lifecycle phase.</summary>
        [SaveableField(2)]
        public SmithyPhase Phase;

        /// <summary>The string ID of the town holding the smithy; empty when Empty.</summary>
        [SaveableField(3)]
        public string TownId;

        /// <summary>The ID of the configured recipe; empty when Empty.</summary>
        [SaveableField(4)]
        public string RecipeId;

        /// <summary>The addressable input stock of the smithy.</summary>
        [SaveableField(5)]
        public List<SmithyStockEntry>? InputStock;

        /// <summary>The collected output stock of the smithy.</summary>
        [SaveableField(6)]
        public List<SmithyStockEntry>? OutputStock;

        /// <summary>Whether a production cycle is currently running.</summary>
        [SaveableField(7)]
        public bool CycleActive;

        /// <summary>The recipe ID of the running cycle snapshot.</summary>
        [SaveableField(8)]
        public string CycleRecipeId;

        /// <summary>The campaign day the running cycle started on.</summary>
        [SaveableField(9)]
        public int CycleStartDay;

        /// <summary>The frozen positive duration of the running cycle.</summary>
        [SaveableField(10)]
        public int CycleDurationDays;

        /// <summary>The frozen input lines of the running cycle.</summary>
        [SaveableField(11)]
        public List<SmithyStockEntry>? CycleInputs;

        /// <summary>The frozen output lines of the running cycle.</summary>
        [SaveableField(12)]
        public List<SmithyStockEntry>? CycleOutputs;

        /// <summary>The first blocking fault; empty while healthy.</summary>
        [SaveableField(13)]
        public string Fault;
    }
}