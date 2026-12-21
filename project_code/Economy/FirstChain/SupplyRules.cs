using System;

namespace WarAndEconomy.Economy.FirstChain {
    /// <summary>The persisted lifecycle phase of the single test shipment.</summary>
    /// <remarks>
    /// The enum is persisted by member names (R6 §3); the definer registers it on the
    /// project's reserved base. A shipment never reuses a phase after a terminal outcome.
    /// </remarks>
    public enum SupplyPhase {
        /// <summary>No shipment exists; the assignment may wait for the next native loading.</summary>
        NoShipment,

        /// <summary>A real native loading reserved the quota on a still-waiting carrier.</summary>
        Loaded,

        /// <summary>The carrier provably left its home village with the reserved pair.</summary>
        InTransit,

        /// <summary>The reserved pair reached the smithy input stock before the native sale.</summary>
        Delivered,

        /// <summary>A proven event took the reserved pair away (battle loot or destruction).</summary>
        Lost,

        /// <summary>The outcome cannot be proven; no compensation and no new shipment until resolved.</summary>
        Uncertain
    }

    /// <summary>The outcome of the pure loading reservation calculation.</summary>
    internal enum SupplyReservationOutcome {
        /// <summary>The native call moved nothing; keep waiting for the next send.</summary>
        Wait,

        /// <summary>The native call moved at least the quota; reserve it from the real result.</summary>
        Reserve,

        /// <summary>The deltas disagree; the transfer is uncertain and must be shown, never retried.</summary>
        Uncertain
    }

    /// <summary>Pure rules of the single-test-shipment reservation, delivery guard, and losses.</summary>
    /// <remarks>
    /// Plan §14.2 to §14.6: the reservation comes only from the real before/after pair counts
    /// of one native loading call; the delivery guard runs before the native sale and never
    /// moves the reserve into an invisible storage; losses follow proven events only.
    /// </remarks>
    internal static class SupplyRules {
        /// <summary>Computes the reservation outcome of one native loading call.</summary>
        /// <param name="villageIronBefore">The exact-pair count at the village before the call.</param>
        /// <param name="villageIronAfter">The exact-pair count at the village after the call.</param>
        /// <param name="carrierIronBefore">The exact-pair count at the carrier before the call.</param>
        /// <param name="carrierIronAfter">The exact-pair count at the carrier after the call.</param>
        /// <param name="quota">The positive assignment quota of one trip.</param>
        /// <param name="reservedCount">The reserved count on Reserve; zero otherwise.</param>
        /// <returns>The outcome category.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown for a non-positive quota.</exception>
        internal static SupplyReservationOutcome ComputeReservation(int villageIronBefore, int villageIronAfter,
            int carrierIronBefore, int carrierIronAfter, int quota, out int reservedCount) {
            if (quota <= 0) {
                throw new ArgumentOutOfRangeException(nameof(quota));
            }
            reservedCount = 0;
            int fromVillage = villageIronBefore - villageIronAfter;
            int toCarrier = carrierIronAfter - carrierIronBefore;
            if (fromVillage == 0 && toCarrier == 0) {
                return SupplyReservationOutcome.Wait;
            }
            if (fromVillage != toCarrier || fromVillage < 0 || toCarrier < 0) {
                return SupplyReservationOutcome.Uncertain;
            }
            if (toCarrier < quota) {
                // The native loading covered less than the quota; the rest stays ordinary cargo.
                return SupplyReservationOutcome.Wait;
            }
            reservedCount = quota;
            return SupplyReservationOutcome.Reserve;
        }

        /// <summary>The delivery guard decision categories.</summary>
        internal enum DeliveryDecision {
            /// <summary>Not our carrier; the native sale runs unchanged.</summary>
            NotOurs,

            /// <summary>Proceed: transfer the reserve to the smithy stock, then run the native sale.</summary>
            Proceed,

            /// <summary>Block the whole sale of this party with a recorded reason.</summary>
            Block
        }

        /// <summary>Decides the delivery outcome at the native sale boundary.</summary>
        /// <param name="isOwnCarrier">Whether the party is the reserved carrier of the active shipment.</param>
        /// <param name="isInTransit">Whether the shipment is provably in transit.</param>
        /// <param name="settlementIsReceiver">Whether the settlement is the assigned receiver.</param>
        /// <param name="receiverAvailable">Whether the receiver town is accessible (not sieged or blocked).</param>
        /// <param name="smithyActive">Whether the receiver town holds the active healthy smithy.</param>
        /// <param name="reservePresent">Whether the reserved pair is physically present on the carrier.</param>
        /// <param name="decision">The decision; Block carries the reason through the flag.</param>
        /// <returns>The guard decision.</returns>
        internal static DeliveryDecision DecideDelivery(bool isOwnCarrier, bool isInTransit,
            bool settlementIsReceiver, bool receiverAvailable, bool smithyActive, bool reservePresent) {
            if (!isOwnCarrier) {
                return DeliveryDecision.NotOurs;
            }
            if (!isInTransit) {
                // A Loaded arrival without the proven departure blocks this party's sale only.
                return DeliveryDecision.Block;
            }
            if (!settlementIsReceiver || !receiverAvailable || !smithyActive || !reservePresent) {
                return DeliveryDecision.Block;
            }
            return DeliveryDecision.Proceed;
        }

        /// <summary>The loss outcome categories of one proven event.</summary>
        internal enum LossOutcome {
            /// <summary>The reserved pair is still covered by the remaining cargo; keep the trip.</summary>
            Keep,

            /// <summary>A proven event took the last reserved instance; the trip is Lost.</summary>
            Lost,

            /// <summary>The event does not prove what happened to the reserve; do not guess.</summary>
            Uncertain
        }

        /// <summary>Resolves one looting event against the reserved pair.</summary>
        /// <param name="reservedCount">The positive reserved count of the active trip.</param>
        /// <param name="takenCount">The proven count taken from the carrier by the event.</param>
        /// <param name="remainingAfter">The exact-pair count remaining on the carrier afterwards.</param>
        /// <returns>The loss outcome; never invents compensation or a return.</returns>
        internal static LossOutcome ResolveLoss(int reservedCount, int takenCount, int remainingAfter) {
            if (reservedCount <= 0) {
                throw new ArgumentOutOfRangeException(nameof(reservedCount));
            }
            if (takenCount < 0 || remainingAfter < 0) {
                return LossOutcome.Uncertain;
            }
            if (takenCount == 0) {
                return LossOutcome.Keep;
            }
            if (remainingAfter >= reservedCount) {
                // The remaining cargo still covers the reserve; the taken items were ordinary cargo.
                return LossOutcome.Keep;
            }
            return LossOutcome.Lost;
        }

        /// <summary>Decides what happens to a shipment when its assignment is disabled.</summary>
        /// <param name="phase">The current shipment phase.</param>
        /// <returns>True when disabling releases the shipment metadata (Loaded only).</returns>
        /// <remarks>
        /// Plan §14.5: disabled before loading creates no reserve; disabled while Loaded frees
        /// the metadata but the physical cargo stays with the villagers; disabled in transit
        /// keeps the sent trip's address; an active trip never redirects.
        /// </remarks>
        internal static bool DisableReleases(SupplyPhase phase) {
            return phase == SupplyPhase.Loaded;
        }
    }
}