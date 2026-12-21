using System;
using System.Collections.Generic;
using WarAndEconomy.Equipment.Individual;
using WarAndEconomy.Items;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the upgrade commit order, compensation, and recovery rules with a fake world.</summary>
    /// <remarks>
    /// The fake implements <see cref="ITroopUpgradeWorld"/> with managed dictionaries only; the
    /// tests verify the real orchestrator, including every failure injection point of plan В§11.3.
    /// </remarks>
    public class TroopUpgradeCommitTests {
        /// <summary>A zero-price full kit commits items, roster, registry, and the notification once.</summary>
        [Fact]
        public void Apply_FullKitZeroPrice_CommitsWithoutPayment() {
            FakeWorld world = FakeWorld.Default();
            TroopUpgradePreview preview = Preview(1, 0);
            Assert.Equal(TroopUpgradeCommitResult.Success,
                TroopUpgradeCommit.Apply(preview, 10, world, out string error));
            Assert.Equal("", error);
            Assert.Equal(5, world.Items[Key("sword")]);
            Assert.Equal(4, world.SourceTotal);
            Assert.Equal(1, world.TargetTotal);
            Assert.Equal(1, world.NotifyCount);
            Assert.Equal(0, world.PayCalls);
            Assert.Contains(10, world.AppliedOperations);
        }

        /// <summary>A positive price is charged exactly once for the whole batch.</summary>
        [Fact]
        public void Apply_PositivePrice_PaysBatchOnce() {
            FakeWorld world = FakeWorld.Default();
            world.Gold = 1000;
            TroopUpgradePreview preview = Preview(2, 15);
            Assert.Equal(TroopUpgradeCommitResult.Success,
                TroopUpgradeCommit.Apply(preview, 11, world, out string error));
            Assert.Equal(1, world.PayCalls);
            Assert.Equal(970, world.Gold);
            // The notification is one group event for the whole batch, not one per soldier.
            Assert.Equal(1, world.NotifyCount);
        }

        /// <summary>An already applied operation ID never transfers or charges again.</summary>
        [Fact]
        public void Apply_AlreadyApplied_RejectsWithoutChanges() {
            FakeWorld world = FakeWorld.Default();
            world.AppliedOperations.Add(10);
            TroopUpgradePreview preview = Preview(1, 0);
            Assert.Equal(TroopUpgradeCommitResult.Rejected,
                TroopUpgradeCommit.Apply(preview, 10, world, out string error));
            Assert.Contains("AlreadyApplied", error);
            Assert.Equal(6, world.Items[Key("sword")]);
            Assert.Equal(5, world.SourceTotal);
            Assert.Equal(0, world.PayCalls);
        }

        /// <summary>An item sold after the preview makes the plan stale before any write.</summary>
        [Fact]
        public void Apply_ItemSoldAfterPreview_RejectsAsStale() {
            FakeWorld world = FakeWorld.Default();
            world.Items[Key("sword")] = 5;
            TroopUpgradePreview preview = Preview(1, 0);
            Assert.Equal(TroopUpgradeCommitResult.Rejected,
                TroopUpgradeCommit.Apply(preview, 10, world, out string error));
            Assert.Contains("StalePlan:InventoryStack", error);
            Assert.Equal(5, world.Items[Key("sword")]);
            Assert.Equal(5, world.SourceTotal);
        }

        /// <summary>A gold change after the preview makes the plan stale.</summary>
        [Fact]
        public void Apply_GoldChangedAfterPreview_RejectsAsStale() {
            FakeWorld world = FakeWorld.Default();
            world.SnapshotGold = 999;
            TroopUpgradePreview preview = Preview(1, 0);
            Assert.Equal(TroopUpgradeCommitResult.Rejected,
                TroopUpgradeCommit.Apply(preview, 10, world, out string error));
            Assert.Contains("StalePlan:HeroGold", error);
        }

        /// <summary>A registry revision change after the preview makes the plan stale.</summary>
        [Fact]
        public void Apply_RegistryChangedAfterPreview_RejectsAsStale() {
            FakeWorld world = FakeWorld.Default();
            world.SnapshotRevision = 5;
            TroopUpgradePreview preview = Preview(1, 0);
            Assert.Equal(TroopUpgradeCommitResult.Rejected,
                TroopUpgradeCommit.Apply(preview, 10, world, out string error));
            Assert.Contains("StalePlan:RegistryRevision", error);
        }

        /// <summary>An exception during the takes restores every item and leaves the roster untouched.</summary>
        [Fact]
        public void Apply_TakeFailsMidCommit_RollsBackItems() {
            FakeWorld world = FakeWorld.Default();
            world.FailAdjustAt = 3;
            TroopUpgradePreview preview = Preview(1, 0);
            Assert.Equal(TroopUpgradeCommitResult.RolledBack,
                TroopUpgradeCommit.Apply(preview, 10, world, out string error));
            Assert.Contains("TakeFailed", error);
            Assert.Equal(6, world.Items[Key("sword")]);
            Assert.Equal(5, world.SourceTotal);
            Assert.Equal(0, world.TargetTotal);
            Assert.Equal(0, world.PayCalls);
        }

        /// <summary>A failed roster swap reverses the roster and returns every taken item.</summary>
        [Fact]
        public void Apply_RosterSwapFails_RestoresRosterAndItems() {
            FakeWorld world = FakeWorld.Default();
            world.FailAddTarget = true;
            TroopUpgradePreview preview = Preview(1, 0);
            Assert.Equal(TroopUpgradeCommitResult.RolledBack,
                TroopUpgradeCommit.Apply(preview, 10, world, out string error));
            Assert.Contains("RosterSwapFailed", error);
            Assert.Equal(5, world.SourceTotal);
            Assert.Equal(0, world.TargetTotal);
            Assert.Equal(6, world.Items[Key("sword")]);
            Assert.Equal(0, world.PayCalls);
        }

        /// <summary>A failed roster reverse becomes RecoveryRequired without pretending success.</summary>
        [Fact]
        public void Apply_RosterReverseFails_RecoveryRequired() {
            FakeWorld world = FakeWorld.Default();
            world.FailAddTarget = true;
            world.FailAddSource = true;
            TroopUpgradePreview preview = Preview(1, 0);
            Assert.Equal(TroopUpgradeCommitResult.RecoveryRequired,
                TroopUpgradeCommit.Apply(preview, 10, world, out string error));
            Assert.Contains("reverse failed", error);
        }

        /// <summary>A roster swap that does not change the roster fails verification.</summary>
        [Fact]
        public void Apply_RosterUnchanged_RecoveryRequired() {
            FakeWorld world = FakeWorld.Default();
            world.SilentRoster = true;
            TroopUpgradePreview preview = Preview(1, 0);
            Assert.Equal(TroopUpgradeCommitResult.RecoveryRequired,
                TroopUpgradeCommit.Apply(preview, 10, world, out string error));
            Assert.Contains("RosterSwapUnverified", error);
            Assert.Equal(0, world.PayCalls);
        }

        /// <summary>A registry failure after the roster swap blocks retries and the payment.</summary>
        [Fact]
        public void Apply_RegistryFails_RecoveryRequiredWithoutPayment() {
            FakeWorld world = FakeWorld.Default();
            world.FailRegistry = true;
            TroopUpgradePreview preview = Preview(1, 15);
            Assert.Equal(TroopUpgradeCommitResult.RecoveryRequired,
                TroopUpgradeCommit.Apply(preview, 10, world, out string error));
            Assert.Contains("RegistryApplyFailed", error);
            Assert.Equal(0, world.PayCalls);
        }

        /// <summary>A failed payment never repeats and leaves the finalized data uncertain.</summary>
        [Fact]
        public void Apply_PaymentFails_RecoveryRequiredWithoutRetry() {
            FakeWorld world = FakeWorld.Default();
            world.FailPay = true;
            TroopUpgradePreview preview = Preview(1, 15);
            Assert.Equal(TroopUpgradeCommitResult.RecoveryRequired,
                TroopUpgradeCommit.Apply(preview, 10, world, out string error));
            Assert.Contains("PaymentFailed", error);
            Assert.Equal(1, world.PayCalls);
            Assert.Equal(0, world.NotifyCount);
        }

        /// <summary>A payment that does not decrease the gold exactly fails verification.</summary>
        [Fact]
        public void Apply_PaymentUnverified_RecoveryRequired() {
            FakeWorld world = FakeWorld.Default();
            world.SilentPay = true;
            TroopUpgradePreview preview = Preview(1, 15);
            Assert.Equal(TroopUpgradeCommitResult.RecoveryRequired,
                TroopUpgradeCommit.Apply(preview, 10, world, out string error));
            Assert.Contains("PaymentUnverified", error);
        }

        /// <summary>A failed notification leaves the finalized operation in RecoveryRequired.</summary>
        [Fact]
        public void Apply_NotifyFails_FinalizedButRecoveryRequired() {
            FakeWorld world = FakeWorld.Default();
            world.FailNotify = true;
            TroopUpgradePreview preview = Preview(1, 0);
            Assert.Equal(TroopUpgradeCommitResult.RecoveryRequired,
                TroopUpgradeCommit.Apply(preview, 10, world, out string error));
            Assert.Contains("NotifyFailed", error);
            Assert.Equal(4, world.SourceTotal);
            Assert.Equal(1, world.TargetTotal);
            Assert.Contains(10, world.AppliedOperations);
        }

        /// <summary>An invalid operation ID is refused before any read or write.</summary>
        [Fact]
        public void Apply_InvalidOperationId_Rejects() {
            FakeWorld world = FakeWorld.Default();
            Assert.Equal(TroopUpgradeCommitResult.Rejected,
                TroopUpgradeCommit.Apply(Preview(1, 0), 0, world, out string error));
            Assert.Contains("InvalidOperationId", error);
            Assert.Equal(0, world.SnapshotReads);
        }

        /// <summary>A negative game price is refused instead of being clamped or replaced.</summary>
        [Fact]
        public void CheckPrice_NegativeUnitPrice_Rejects() {
            Assert.Equal(TroopUpgradeRejection.NegativePrice,
                TroopUpgradeCalculation.CheckPrice(-5, 2, 1000, out long total));
            Assert.Equal(0, total);
        }

        /// <summary>An overflowing batch price is refused before any change.</summary>
        [Fact]
        public void CheckPrice_Overflow_Rejects() {
            Assert.Equal(TroopUpgradeRejection.PriceOverflow,
                TroopUpgradeCalculation.CheckPrice(long.MaxValue / 2 + 1, 4, long.MaxValue, out _));
        }

        /// <summary>Insufficient gold refuses a positive batch while a zero price always passes.</summary>
        [Fact]
        public void CheckPrice_InsufficientGold_RejectsButZeroPasses() {
            Assert.Equal(TroopUpgradeRejection.InsufficientGold,
                TroopUpgradeCalculation.CheckPrice(100, 2, 150, out _));
            Assert.Equal(TroopUpgradeRejection.None,
                TroopUpgradeCalculation.CheckPrice(0, int.MaxValue, 0, out long total));
            Assert.Equal(0, total);
        }

        /// <summary>The last-stack XP limit caps the count or refuses when one recruit would remain.</summary>
        [Fact]
        public void CheckLastStackXp_PositiveRemainder_CapsOrRefuses() {
            // A request below the cap stays unchanged; the cap only limits an over-large request.
            Assert.Equal(TroopUpgradeRejection.None,
                TroopUpgradeCalculation.CheckLastStackXp(3, 5, true, out int capped));
            Assert.Equal(3, capped);
            Assert.Equal(TroopUpgradeRejection.None,
                TroopUpgradeCalculation.CheckLastStackXp(5, 5, true, out capped));
            Assert.Equal(4, capped);
            Assert.Equal(TroopUpgradeRejection.None,
                TroopUpgradeCalculation.CheckLastStackXp(5, 5, false, out capped));
            Assert.Equal(5, capped);
            Assert.Equal(TroopUpgradeRejection.LastStackXpUnresolved,
                TroopUpgradeCalculation.CheckLastStackXp(1, 1, true, out _));
        }

        /// <summary>Each differing snapshot field produces its own staleness reason.</summary>
        [Fact]
        public void MatchesSnapshot_EveryFieldHasAReason() {
            TroopUpgradeSnapshot expected = FakeWorld.DefaultSnapshot();
            Assert.True(TroopUpgradeCalculation.MatchesSnapshot(expected, expected, out _));
            AssertStale(expected, expected with { VariantSignature = "other" }, "VariantSignature");
            AssertStale(expected, expected with { SourceTotal = 6 }, "SourceRoster");
            AssertStale(expected, expected with { SourceWounded = 1 }, "SourceRoster");
            AssertStale(expected, expected with { TargetTotal = 1 }, "TargetRoster");
            AssertStale(expected, expected with { HeroGold = 999 }, "HeroGold");
            AssertStale(expected, expected with { RegistryRevision = 9 }, "RegistryRevision");
        }

        /// <summary>Asserts one stale comparison and its reason.</summary>
        private static void AssertStale(TroopUpgradeSnapshot expected, TroopUpgradeSnapshot actual, string reason) {
            Assert.False(TroopUpgradeCalculation.MatchesSnapshot(expected, actual, out string found));
            Assert.Contains(reason, found);
        }

        /// <summary>Builds the exact key of an unmodified test item.</summary>
        private static ItemStackKey Key(string itemId) {
            return ItemStackKey.Create(itemId, null);
        }

        /// <summary>Builds a one- or two-soldier preview over the standard six-slot kit.</summary>
        private static TroopUpgradePreview Preview(int count, long unitPrice) {
            var plans = new List<SoldierAllocationPlan>();
            for (int soldier = 1; soldier <= count; soldier++) {
                var take = new List<SlotAssignment> {
                    new SlotAssignment(0, ItemStackKey.Create("sword", null)),
                    new SlotAssignment(1, ItemStackKey.Create("shield", null)),
                    new SlotAssignment(5, ItemStackKey.Create("head", null)),
                    new SlotAssignment(6, ItemStackKey.Create("body", null)),
                    new SlotAssignment(7, ItemStackKey.Create("legs", null)),
                    new SlotAssignment(8, ItemStackKey.Create("gloves", null)),
                };
                plans.Add(new SoldierAllocationPlan(soldier,
                    Array.Empty<SlotAssignment>(), take, Array.Empty<ItemStackKey>(), 600));
            }
            return new TroopUpgradePreview(FirstChainProfile.TargetTroopId, count, plans, unitPrice,
                FakeWorld.DefaultSnapshot());
        }

        /// <summary>A managed fake world with dictionary state and injection points.</summary>
        private sealed class FakeWorld : ITroopUpgradeWorld {
            /// <summary>The item counts by key; the sword stack holds the whole kit supply.</summary>
            internal readonly Dictionary<ItemStackKey, int> Items = new() {
                [ItemStackKey.Create("sword", null)] = 6,
                [ItemStackKey.Create("shield", null)] = 6,
                [ItemStackKey.Create("head", null)] = 6,
                [ItemStackKey.Create("body", null)] = 6,
                [ItemStackKey.Create("legs", null)] = 6,
                [ItemStackKey.Create("gloves", null)] = 6,
            };

            /// <summary>The current hero gold.</summary>
            internal long Gold = 500;

            /// <summary>The snapshot gold used by the staleness read.</summary>
            internal long SnapshotGold = 500;

            /// <summary>The snapshot registry revision used by the staleness read.</summary>
            internal long SnapshotRevision = 1;

            /// <summary>The current source roster state.</summary>
            internal int SourceTotal = 5;

            /// <summary>The current source wounded count.</summary>
            internal int SourceWounded = 0;

            /// <summary>The current target roster state.</summary>
            internal int TargetTotal = 0;

            /// <summary>The current target wounded count.</summary>
            internal int TargetWounded = 0;

            /// <summary>The applied operation IDs recorded by the registry step.</summary>
            internal readonly HashSet<long> AppliedOperations = new();

            /// <summary>The number of payment calls.</summary>
            internal int PayCalls;

            /// <summary>The number of notification calls.</summary>
            internal int NotifyCount;

            /// <summary>The number of snapshot reads.</summary>
            internal int SnapshotReads;

            /// <summary>Throws at the Nth adjust call; null never throws.</summary>
            internal int? FailAdjustAt;

            /// <summary>Throws when adding target troops.</summary>
            internal bool FailAddTarget;

            /// <summary>Throws when adding source troops back.</summary>
            internal bool FailAddSource;

            /// <summary>Makes the roster mutations no-ops to fail verification.</summary>
            internal bool SilentRoster;

            /// <summary>Throws when applying the registry changes.</summary>
            internal bool FailRegistry;

            /// <summary>Throws when paying the batch.</summary>
            internal bool FailPay;

            /// <summary>Makes the payment a no-op to fail verification.</summary>
            internal bool SilentPay;

            /// <summary>Throws when notifying the upgraded group.</summary>
            internal bool FailNotify;

            private int _adjustCalls;

            /// <summary>Builds the default world state.</summary>
            internal static FakeWorld Default() {
                return new FakeWorld();
            }

            /// <summary>Builds the default snapshot matching the default world.</summary>
            internal static TroopUpgradeSnapshot DefaultSnapshot() {
                return new TroopUpgradeSnapshot("imperial_infantryman#0",
                    new List<KeyValuePair<ItemStackKey, int>> {
                        new(ItemStackKey.Create("sword", null), 6),
                        new(ItemStackKey.Create("shield", null), 6),
                        new(ItemStackKey.Create("head", null), 6),
                        new(ItemStackKey.Create("body", null), 6),
                        new(ItemStackKey.Create("legs", null), 6),
                        new(ItemStackKey.Create("gloves", null), 6),
                    },
                    5, 0, 0, 500, 1);
            }

            /// <inheritdoc/>
            public TroopUpgradeSnapshot ReadSnapshot(string variantSignature) {
                SnapshotReads++;
                TroopUpgradeSnapshot snapshot = DefaultSnapshot();
                var counts = new List<KeyValuePair<ItemStackKey, int>>(snapshot.InventoryCounts);
                counts[0] = new(ItemStackKey.Create("sword", null), Items[ItemStackKey.Create("sword", null)]);
                return snapshot with {
                    InventoryCounts = counts,
                    HeroGold = SnapshotGold,
                    RegistryRevision = SnapshotRevision,
                };
            }

            /// <inheritdoc/>
            public bool IsOperationApplied(long operationId) {
                return AppliedOperations.Contains(operationId);
            }

            /// <inheritdoc/>
            public int CountItem(ItemStackKey key) {
                return Items.TryGetValue(key, out int value) ? value : 0;
            }

            /// <inheritdoc/>
            public void AdjustItem(ItemStackKey key, int delta) {
                _adjustCalls++;
                if (FailAdjustAt.HasValue && _adjustCalls == FailAdjustAt.Value) {
                    throw new InvalidOperationException("Injected adjust failure.");
                }
                Items[key] = CountItem(key) + delta;
            }

            /// <inheritdoc/>
            public void RemoveSourceTroops(int count) {
                if (!SilentRoster) {
                    SourceTotal -= count;
                }
            }

            /// <inheritdoc/>
            public void AddSourceTroops(int count) {
                if (FailAddSource) {
                    throw new InvalidOperationException("Injected source restore failure.");
                }
                SourceTotal += count;
            }

            /// <inheritdoc/>
            public void AddTargetTroops(int count) {
                if (FailAddTarget) {
                    throw new InvalidOperationException("Injected target add failure.");
                }
                if (!SilentRoster) {
                    TargetTotal += count;
                }
            }

            /// <inheritdoc/>
            public void RemoveTargetTroops(int count) {
                TargetTotal -= count;
            }

            /// <inheritdoc/>
            public (int SourceTotal, int SourceWounded, int TargetTotal, int TargetWounded) ReadRosters() {
                return (SourceTotal, SourceWounded, TargetTotal, TargetWounded);
            }

            /// <inheritdoc/>
            public long ReadGold() {
                return Gold;
            }

            /// <inheritdoc/>
            public void PayGold(long amount) {
                PayCalls++;
                if (FailPay) {
                    throw new InvalidOperationException("Injected payment failure.");
                }
                if (!SilentPay) {
                    Gold -= amount;
                }
            }

            /// <inheritdoc/>
            public void NotifyUpgraded(int count) {
                NotifyCount++;
                if (FailNotify) {
                    throw new InvalidOperationException("Injected notification failure.");
                }
            }

            /// <inheritdoc/>
            public void ApplyRegistryChanges(IReadOnlyList<SoldierAllocationPlan> plans, long operationId) {
                if (FailRegistry) {
                    throw new InvalidOperationException("Injected registry failure.");
                }
                AppliedOperations.Add(operationId);
            }
        }
    }
}
