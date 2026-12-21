using System;
using System.Collections.Generic;
using WarAndEconomy.Economy.FirstChain;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the single-shot production steps with a managed stock fake.</summary>
    public class SmithyProductionServiceTests {
        private const string Iron = "iron";
        private const string Sword = "simple_sabre_sword_t2";

        /// <summary>The start consumes every input once and freezes the snapshot.</summary>
        [Fact]
        public void TryStart_ConsumesOnceAndFreezes() {
            var world = new FakeWorld();
            world.Inputs[Iron] = 3;
            var service = new SmithyProductionService();
            Assert.True(service.TryStart(Recipe(1, 1), 10, world, out string error));
            Assert.Equal("", error);
            Assert.Equal(2, world.Inputs[Iron]);
            Assert.True(service.IsRunning);
            Assert.Equal(1, service.CycleId);
            Assert.NotNull(service.Snapshot);
            Assert.Equal(10, service.Snapshot.StartDay);
        }

        /// <summary>A missing second material consumes nothing at all.</summary>
        [Fact]
        public void TryStart_MissingSecondInput_ConsumesNothing() {
            var world = new FakeWorld();
            world.Inputs[Iron] = 1;
            world.Inputs["leather"] = 0;
            var service = new SmithyProductionService();
            SmithyRecipe recipe = new("two", "wae_town_smithy", 1, 1,
                new[] { new SmithyRecipeItem(Iron, 1), new SmithyRecipeItem("leather", 1) },
                new[] { new SmithyRecipeItem(Sword, 1) });
            Assert.False(service.TryStart(recipe, 5, world, out string error));
            Assert.Contains("MissingInput", error);
            Assert.Equal(1, world.Inputs[Iron]);
            Assert.False(service.IsRunning);
        }

        /// <summary>A running cycle refuses a second start without touching the stocks.</summary>
        [Fact]
        public void TryStart_AlreadyRunning_Refuses() {
            var world = new FakeWorld();
            world.Inputs[Iron] = 5;
            var service = new SmithyProductionService();
            Assert.True(service.TryStart(Recipe(1, 1), 1, world, out _));
            Assert.False(service.TryStart(Recipe(1, 1), 1, world, out string error));
            Assert.Contains("CycleAlreadyRunning", error);
            Assert.Equal(4, world.Inputs[Iron]);
        }

        /// <summary>Completion pays the frozen outputs exactly once at the due day.</summary>
        [Fact]
        public void TryComplete_DueDay_PaysOnce() {
            var world = new FakeWorld();
            world.Inputs[Iron] = 1;
            var service = new SmithyProductionService();
            Assert.True(service.TryStart(Recipe(1, 1), 10, world, out _));
            Assert.False(service.TryComplete(10, world, out string notDue));
            Assert.Contains("NotDue", notDue);
            Assert.Equal(0, world.Outputs.TryGetValue(Sword, out int value) ? value : 0);
            Assert.True(service.TryComplete(11, world, out string error));
            Assert.Equal("", error);
            Assert.Equal(1, world.Outputs[Sword]);
            Assert.False(service.IsRunning);
        }

        /// <summary>A repeated tick at the same day never doubles the output.</summary>
        [Fact]
        public void TryComplete_RepeatedTick_NoDoubling() {
            var world = new FakeWorld();
            world.Inputs[Iron] = 2;
            var service = new SmithyProductionService();
            Assert.True(service.TryStart(Recipe(1, 1), 1, world, out _));
            Assert.True(service.TryComplete(5, world, out _));
            Assert.False(service.TryComplete(5, world, out string idle));
            Assert.Contains("Idle", idle);
            Assert.Equal(1, world.Outputs[Sword]);
        }

        /// <summary>A late tick after ten days completes one cycle, never a backlog.</summary>
        [Fact]
        public void TryComplete_LateTick_NoBacklog() {
            var world = new FakeWorld();
            world.Inputs[Iron] = 1;
            var service = new SmithyProductionService();
            Assert.True(service.TryStart(Recipe(1, 1), 1, world, out _));
            Assert.True(service.TryComplete(11, world, out _));
            Assert.Equal(1, world.Outputs[Sword]);
            // The next start needs a new full input set; there is none.
            Assert.False(service.TryStart(Recipe(1, 1), 11, world, out string error));
            Assert.Contains("MissingInput", error);
        }

        /// <summary>Two sequential cycles get different IDs and both pay out.</summary>
        [Fact]
        public void TryStart_TwoSequentialCycles_DistinctIds() {
            var world = new FakeWorld();
            world.Inputs[Iron] = 2;
            var service = new SmithyProductionService();
            Assert.True(service.TryStart(Recipe(1, 1), 1, world, out _));
            long first = service.CycleId;
            Assert.True(service.TryComplete(2, world, out _));
            Assert.True(service.TryStart(Recipe(1, 1), 2, world, out _));
            long second = service.CycleId;
            Assert.NotEqual(first, second);
            Assert.True(service.TryComplete(3, world, out _));
            Assert.Equal(2, world.Outputs[Sword]);
        }

        /// <summary>A negative day is a state error and never completes.</summary>
        [Fact]
        public void TryComplete_NegativeDay_StateError() {
            var world = new FakeWorld();
            world.Inputs[Iron] = 1;
            var service = new SmithyProductionService();
            Assert.True(service.TryStart(Recipe(1, 1), 1, world, out _));
            Assert.False(service.TryComplete(-1, world, out string error));
            Assert.Contains("StateError", error);
            Assert.True(service.IsRecoveryRequired);
            Assert.False(service.TryComplete(5, world, out string blocked));
            Assert.Contains("RecoveryRequired", blocked);
        }

        /// <summary>A failed stock mutation rolls the start back exactly.</summary>
        [Fact]
        public void TryStart_StockFailure_RollsBack() {
            var world = new FakeWorld { FailOnInputChange = true };
            world.Inputs[Iron] = 3;
            var service = new SmithyProductionService();
            Assert.False(service.TryStart(Recipe(1, 1), 1, world, out string error));
            Assert.Contains("StartFailed", error);
            Assert.Equal(3, world.Inputs[Iron]);
            Assert.False(service.IsRunning);
            Assert.False(service.IsRecoveryRequired);
        }

        /// <summary>An unrollbackable completion failure demands recovery, never a retry.</summary>
        [Fact]
        public void TryComplete_UnrollbackableFailure_RecoveryRequired() {
            var world = new FakeWorld { FailOnOutputChange = true, FailAfterSuccesses = 1, FailOnOutputRollback = true };
            world.Inputs[Iron] = 1;
            var service = new SmithyProductionService();
            SmithyRecipe recipe = new("two_outputs", "wae_town_smithy", 1, 1,
                new[] { new SmithyRecipeItem(Iron, 1) },
                new[] { new SmithyRecipeItem(Sword, 1), new SmithyRecipeItem("scrap", 1) });
            Assert.True(service.TryStart(recipe, 1, world, out _));
            Assert.False(service.TryComplete(5, world, out string error));
            Assert.True(service.IsRecoveryRequired);
            Assert.Contains("CompletionUncertain", error);
        }

        /// <summary>The restore rebuilds the running state and the next ID from the save.</summary>
        [Fact]
        public void Restore_RunningCycle_KeepsIdSequence() {
            var service = new SmithyProductionService();
            var snapshot = new SmithyCycleSnapshot("r",
                new[] { new SmithyRecipeItem(Iron, 1) },
                new[] { new SmithyRecipeItem(Sword, 1) }, 3, 2);
            service.Restore(snapshot, 7);
            Assert.True(service.IsRunning);
            Assert.Equal(7, service.CycleId);
            var world = new FakeWorld();
            Assert.False(service.TryComplete(4, world, out _));
            Assert.True(service.TryComplete(5, world, out _));
            Assert.Equal(1, world.Outputs[Sword]);
        }

        /// <summary>An inconsistent restored snapshot is refused.</summary>
        [Fact]
        public void Restore_BadSnapshot_Throws() {
            var service = new SmithyProductionService();
            var bad = new SmithyCycleSnapshot("r", Array.Empty<SmithyRecipeItem>(),
                Array.Empty<SmithyRecipeItem>(), 0, 0);
            Assert.ThrowsAny<ArgumentException>(() => service.Restore(bad, 1));
        }

        /// <summary>Builds the test recipe with the agreed shapes.</summary>
        private static SmithyRecipe Recipe(int count, int durationDays) {
            return new SmithyRecipe("wae_iron_to_test_sword", "wae_town_smithy", 1, durationDays,
                new[] { new SmithyRecipeItem(Iron, count) },
                new[] { new SmithyRecipeItem(Sword, 1) });
        }

        /// <summary>The managed stock fake with optional mutation failures.</summary>
        private sealed class FakeWorld : ISmithyStockWorld {
            internal readonly Dictionary<string, int> Inputs = new();
            internal readonly Dictionary<string, int> Outputs = new();
            internal bool FailOnInputChange;
            internal bool FailOnOutputChange;
            internal int FailAfterSuccesses = int.MaxValue;
            internal bool FailOnOutputRollback;
            private int _outputSuccesses;

            /// <inheritdoc/>
            public int ReadInput(string itemId) {
                return Inputs.TryGetValue(itemId, out int value) ? value : 0;
            }

            /// <inheritdoc/>
            public int ReadOutput(string itemId) {
                return Outputs.TryGetValue(itemId, out int value) ? value : 0;
            }

            /// <inheritdoc/>
            public void ChangeInput(string itemId, int delta) {
                if (FailOnInputChange) {
                    throw new InvalidOperationException("input change blocked");
                }
                Inputs[itemId] = ReadInput(itemId) + delta;
            }

            /// <inheritdoc/>
            public void ChangeOutput(string itemId, int delta) {
                if (delta > 0) {
                    if (FailOnOutputChange && _outputSuccesses >= FailAfterSuccesses) {
                        throw new InvalidOperationException("output change blocked");
                    }
                    _outputSuccesses++;
                }
                else if (delta < 0 && FailOnOutputRollback) {
                    throw new InvalidOperationException("output rollback blocked");
                }
                Outputs[itemId] = ReadOutput(itemId) + delta;
            }
        }
    }
}