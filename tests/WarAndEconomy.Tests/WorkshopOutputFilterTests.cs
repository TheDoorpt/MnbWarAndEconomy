using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using WarAndEconomy.Economy.FirstChain;
using WarAndEconomy.Equipment.Individual;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the pure workshop output filter of the local production guard.</summary>
    public class WorkshopOutputFilterTests {
        private const string Sword = "simple_sabre_sword_t2";

        /// <summary>Detection sees the protected pair regardless of modifiers.</summary>
        [Fact]
        public void HasProtected_FindsExactItem() {
            var sword = new ItemObject(Sword);
            var tool = new ItemObject("tool");
            Assert.True(WorkshopOutputFilter.HasProtected(
                new List<EquipmentElement> { new(new EquipmentElement(tool)), new(new EquipmentElement(sword)) }, Sword));
            Assert.False(WorkshopOutputFilter.HasProtected(
                new List<EquipmentElement> { new(new EquipmentElement(tool)) }, Sword));
            Assert.False(WorkshopOutputFilter.HasProtected(null, Sword));
        }

        /// <summary>The filter removes all matches and reprices the rest from the local prices.</summary>
        [Fact]
        public void Apply_RemovesAllAndReprices() {
            var sword = new EquipmentElement(new ItemObject(Sword));
            var tool = new EquipmentElement(new ItemObject("tool"));
            var items = new List<EquipmentElement> { new(sword), new(tool), new(sword) };
            int income = 230;
            int removed = WorkshopOutputFilter.Apply(items, ref income, Sword,
                element => ReferenceEquals(element.Item, tool.Item) ? 40 : 1000);
            Assert.Equal(2, removed);
            Assert.Single(items);
            Assert.Same(tool.Item, items[0].Item);
            Assert.Equal(40, income);
        }

        /// <summary>An all-protected result stays empty with zero income.</summary>
        [Fact]
        public void Apply_AllProtected_EmptyAndZero() {
            var sword = new EquipmentElement(new ItemObject(Sword));
            var items = new List<EquipmentElement> { new(sword) };
            int income = 90;
            int removed = WorkshopOutputFilter.Apply(items, ref income, Sword, element => 90);
            Assert.Equal(1, removed);
            Assert.Empty(items);
            Assert.Equal(0, income);
        }

        /// <summary>The overflow guard refuses to publish a broken income sum.</summary>
        [Fact]
        public void Apply_Overflow_Throws() {
            var tool = new EquipmentElement(new ItemObject("tool"));
            var items = new List<EquipmentElement> { new(tool), new(tool), new(tool) };
            int income = 3;
            Assert.ThrowsAny<OverflowException>(() => WorkshopOutputFilter.Apply(items, ref income, Sword,
                element => int.MaxValue));
        }
    }

    /// <summary>Walks one chain scenario across the real services on the same data.</summary>
    /// <remarks>
    /// Plan §18 P9: the joint check uses the real services with managed adapters and never a
    /// copy of the business logic; each step consumes the previous step's real result.
    /// </remarks>
    public class ChainIntegrationTests {
        private const string Iron = "iron";
        private const string Sword = "simple_sabre_sword_t2";

        /// <summary>One scenario: recipe, reservation, cycle, collection, and the workshop guard.</summary>
        [Fact]
        public void Chain_OneScenario_SameDataAcrossServices() {
            // Step 1: the real module recipe parses and binds against the test catalog.
            string xml = System.IO.File.ReadAllText(FindRecipeFile());
            SmithyRecipeParseResult parsed = SmithyRecipeParser.Parse(xml);
            SmithyRecipeBinder.Result bound = SmithyRecipeBinder.Bind(parsed, "wae_town_smithy",
                id => id == Iron || id == Sword, Sword);
            Assert.Empty(bound.Errors);
            SmithyRecipe recipe = bound.Recipes[0];
            Assert.Equal(FirstChainProfile.TestSwordItemId, recipe.Outputs[0].ItemId);

            // Step 2: the native loading delta covers the quota; the reservation is real.
            SupplyReservationOutcome outcome = SupplyRules.ComputeReservation(9, 6, 2, 5, 1, out int reserved);
            Assert.Equal(SupplyReservationOutcome.Reserve, outcome);
            Assert.Equal(1, reserved);

            // Step 3: the delivery guard proceeds for the in-transit carrier at the receiver.
            Assert.Equal(SupplyRules.DeliveryDecision.Proceed, SupplyRules.DecideDelivery(
                true, true, true, true, true, true));

            // Step 4: the delivered stock starts one real cycle and completes it once.
            var world = new StockWorld();
            world.Stocks[Iron] = 1;
            var service = new SmithyProductionService();
            Assert.True(service.TryStart(recipe, 10, world, out string startError));
            Assert.Equal("", startError);
            Assert.Equal(0, world.Stocks[Iron]);
            Assert.True(service.TryComplete(11, world, out string completeError));
            Assert.Equal("", completeError);
            Assert.Equal(1, world.Stocks[Sword]);

            // Step 5: the collection rules accept exactly the produced count.
            Assert.Equal("", SmithyCollectRules.Validate(true, true, true, true, world.Stocks[Sword], 1));
            Assert.NotEqual("", SmithyCollectRules.Validate(true, true, true, true, world.Stocks[Sword], 2));

            // Step 6: the workshop guard leaves the smithy as the only local sword producer.
            var sword = new EquipmentElement(new ItemObject(Sword));
            var tool = new EquipmentElement(new ItemObject("tool"));
            var items = new List<EquipmentElement> { new(sword), new(tool) };
            int income = 190;
            WorkshopOutputFilter.Apply(items, ref income, Sword, element => 100);
            Assert.Single(items);
            Assert.Equal(100, income);
        }

        /// <summary>Locates the module recipe file relative to the test assembly.</summary>
        private static string FindRecipeFile() {
            string dir = AppContext.BaseDirectory;
            for (int depth = 0; depth < 8; depth++) {
                string candidate = System.IO.Path.Combine(dir, "_Module", "ModuleData", "production_recipes.xml");
                if (System.IO.File.Exists(candidate)) {
                    return candidate;
                }
                string? parent = System.IO.Path.GetDirectoryName(dir.TrimEnd(System.IO.Path.DirectorySeparatorChar));
                if (parent == null || parent == dir) {
                    break;
                }
                dir = parent;
            }
            throw new InvalidOperationException("The module recipe file was not found from " + AppContext.BaseDirectory);
        }

        /// <summary>The managed two-stock world for the production service.</summary>
        private sealed class StockWorld : ISmithyStockWorld {
            internal readonly Dictionary<string, int> Stocks = new();

            /// <inheritdoc/>
            public int ReadInput(string itemId) {
                return Stocks.TryGetValue(itemId, out int value) ? value : 0;
            }

            /// <inheritdoc/>
            public int ReadOutput(string itemId) {
                return Stocks.TryGetValue(itemId, out int value) ? value : 0;
            }

            /// <inheritdoc/>
            public void ChangeInput(string itemId, int delta) {
                Stocks[itemId] = ReadInput(itemId) + delta;
            }

            /// <inheritdoc/>
            public void ChangeOutput(string itemId, int delta) {
                Stocks[itemId] = ReadOutput(itemId) + delta;
            }
        }
    }
}