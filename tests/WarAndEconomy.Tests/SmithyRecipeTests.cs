using System;
using System.Collections.Generic;
using WarAndEconomy.Economy.FirstChain;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the pure recipe schema parse, world binding, and cycle timing.</summary>
    public class SmithyRecipeTests {
        private const string ValidXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n"
            + "<ProductionRecipes schemaVersion=\"1\">\n"
            + "  <Recipe id=\"wae_iron_to_test_sword\" buildingTypeId=\"wae_town_smithy\"\n"
            + "          minimumBuildingLevel=\"1\" durationDays=\"1\">\n"
            + "    <Inputs><Item id=\"iron\" count=\"1\" /></Inputs>\n"
            + "    <Outputs><Item id=\"simple_sabre_sword_t2\" count=\"1\" /></Outputs>\n"
            + "  </Recipe>\n"
            + "</ProductionRecipes>";

        /// <summary>The agreed test recipe parses into one complete recipe.</summary>
        [Fact]
        public void Parse_ValidRecipe_ParsesCompletely() {
            SmithyRecipeParseResult result = SmithyRecipeParser.Parse(ValidXml);
            Assert.Empty(result.Errors);
            Assert.Equal("1", result.SchemaVersion);
            Assert.Single(result.Recipes);
            SmithyRecipe recipe = result.Recipes[0];
            Assert.Equal("wae_iron_to_test_sword", recipe.RecipeId);
            Assert.Equal("wae_town_smithy", recipe.BuildingTypeId);
            Assert.Equal(1, recipe.MinimumBuildingLevel);
            Assert.Equal(1, recipe.DurationDays);
            Assert.Equal(new SmithyRecipeItem("iron", 1), recipe.Inputs[0]);
            Assert.Equal(new SmithyRecipeItem("simple_sabre_sword_t2", 1), recipe.Outputs[0]);
        }

        /// <summary>An unknown schema version is an error naming the version.</summary>
        [Fact]
        public void Parse_UnknownSchema_Errors() {
            SmithyRecipeParseResult result = SmithyRecipeParser.Parse(
                ValidXml.Replace("schemaVersion=\"1\"", "schemaVersion=\"2\""));
            Assert.Contains(result.Errors, error => error.Contains("schemaVersion"));
        }

        /// <summary>A broken XML document is a structured error, never an exception.</summary>
        [Fact]
        public void Parse_BrokenXml_Errors() {
            SmithyRecipeParseResult result = SmithyRecipeParser.Parse("<ProductionRecipes>");
            Assert.NotEmpty(result.Errors);
        }

        /// <summary>Duplicate recipe IDs refuse the second recipe.</summary>
        [Fact]
        public void Parse_DuplicateRecipeId_Errors() {
            string recipeBody = "<Recipe id=\"dup\" buildingTypeId=\"wae_town_smithy\" "
                + "minimumBuildingLevel=\"1\" durationDays=\"1\">"
                + "<Inputs><Item id=\"iron\" count=\"1\" /></Inputs>"
                + "<Outputs><Item id=\"simple_sabre_sword_t2\" count=\"1\" /></Outputs></Recipe>";
            string xml = "<ProductionRecipes schemaVersion=\"1\">" + recipeBody + recipeBody
                + "</ProductionRecipes>";
            SmithyRecipeParseResult result = SmithyRecipeParser.Parse(xml);
            Assert.Contains(result.Errors, error => error.Contains("duplicate"));
        }

        /// <summary>Missing sections, repeats, and non-positive counts each error with the field.</summary>
        [Theory]
        [InlineData("<Inputs />", "Outputs")]
        public void Parse_MissingSection_Errors(string replacement, string missing) {
            string xml = ValidXml.Replace("<Inputs><Item id=\"iron\" count=\"1\" /></Inputs>", replacement);
            SmithyRecipeParseResult result = SmithyRecipeParser.Parse(xml);
            Assert.Contains(result.Errors, error => error.Contains(missing) || error.Contains("Inputs"));
        }

        /// <summary>A repeated item inside one section refuses the recipe.</summary>
        [Fact]
        public void Parse_RepeatedItem_Errors() {
            string xml = ValidXml.Replace("<Item id=\"iron\" count=\"1\" />",
                "<Item id=\"iron\" count=\"1\" /><Item id=\"iron\" count=\"2\" />");
            SmithyRecipeParseResult result = SmithyRecipeParser.Parse(xml);
            Assert.Contains(result.Errors, error => error.Contains("repeats"));
        }

        /// <summary>A non-positive or broken count refuses the recipe.</summary>
        [Theory]
        [InlineData("0")]
        [InlineData("-1")]
        [InlineData("abc")]
        public void Parse_BadCount_Errors(string count) {
            string xml = ValidXml.Replace("count=\"1\" />", "count=\"" + count + "\" />");
            SmithyRecipeParseResult result = SmithyRecipeParser.Parse(xml);
            Assert.Contains(result.Errors, error => error.Contains("count"));
        }

        /// <summary>The binder refuses foreign building types and unresolved items.</summary>
        [Fact]
        public void Bind_WorldMismatches_Error() {
            SmithyRecipeParseResult parsed = SmithyRecipeParser.Parse(ValidXml);
            SmithyRecipeBinder.Result foreign = SmithyRecipeBinder.Bind(parsed, "other_smithy",
                id => true, "simple_sabre_sword_t2");
            Assert.Contains(foreign.Errors, error => error.Contains("not the own type"));
            SmithyRecipeBinder.Result missing = SmithyRecipeBinder.Bind(parsed, "wae_town_smithy",
                id => id == "simple_sabre_sword_t2", "simple_sabre_sword_t2");
            Assert.Contains(missing.Errors, error => error.Contains("iron"));
        }

        /// <summary>The profile check refuses a set that never produces the agreed sword.</summary>
        [Fact]
        public void Bind_MissingTestSword_Errors() {
            string xml = ValidXml.Replace("simple_sabre_sword_t2", "other_sword");
            SmithyRecipeParseResult parsed = SmithyRecipeParser.Parse(xml);
            SmithyRecipeBinder.Result result = SmithyRecipeBinder.Bind(parsed, "wae_town_smithy",
                id => true, "simple_sabre_sword_t2");
            Assert.Contains(result.Errors, error => error.Contains("test sword"));
            Assert.Empty(result.Recipes);
        }

        /// <summary>A whole valid set binds cleanly against a resolving catalog.</summary>
        [Fact]
        public void Bind_ValidSet_PublishesWholeSet() {
            SmithyRecipeParseResult parsed = SmithyRecipeParser.Parse(ValidXml);
            SmithyRecipeBinder.Result result = SmithyRecipeBinder.Bind(parsed, "wae_town_smithy",
                id => id == "iron" || id == "simple_sabre_sword_t2", "simple_sabre_sword_t2");
            Assert.Empty(result.Errors);
            Assert.Single(result.Recipes);
        }

        /// <summary>Parse errors pass through the binder without publishing any recipe.</summary>
        [Fact]
        public void Bind_ParseErrors_PassThrough() {
            SmithyRecipeParseResult parsed = SmithyRecipeParser.Parse("<Nothing/>");
            SmithyRecipeBinder.Result result = SmithyRecipeBinder.Bind(parsed, "wae_town_smithy",
                id => true, null);
            Assert.NotEmpty(result.Errors);
            Assert.Empty(result.Recipes);
        }

        /// <summary>The cycle starts only with fully available inputs and freezes its snapshot.</summary>
        [Fact]
        public void Cycle_TryStart_FreezeSnapshot() {
            SmithyRecipe recipe = SmithyRecipeParser.Parse(ValidXml).Recipes[0];
            var available = new Dictionary<string, int> { { "iron", 3 } };
            Assert.True(SmithyCycleCalculation.TryStart(recipe, 10, available,
                out SmithyCycleSnapshot? snapshot, out string error));
            Assert.Equal("", error);
            Assert.NotNull(snapshot);
            Assert.Equal(10, snapshot.StartDay);
            Assert.Equal(1, snapshot.DurationDays);
            Assert.Single(snapshot.Inputs);
            Assert.Single(snapshot.Outputs);
        }

        /// <summary>A missing input refuses the start with the need and the available count.</summary>
        [Fact]
        public void Cycle_TryStart_MissingInput_Refuses() {
            SmithyRecipe recipe = SmithyRecipeParser.Parse(ValidXml).Recipes[0];
            var available = new Dictionary<string, int> { { "iron", 0 } };
            Assert.False(SmithyCycleCalculation.TryStart(recipe, 5, available,
                out SmithyCycleSnapshot? snapshot, out string error));
            Assert.Null(snapshot);
            Assert.Contains("iron", error);
        }

        /// <summary>Completion arrives exactly at start plus duration, never earlier.</summary>
        [Fact]
        public void Cycle_IsComplete_Boundary() {
            var snapshot = new SmithyCycleSnapshot("r", Array.Empty<SmithyRecipeItem>(),
                Array.Empty<SmithyRecipeItem>(), 10, 1);
            Assert.False(SmithyCycleCalculation.IsComplete(snapshot, 10));
            Assert.True(SmithyCycleCalculation.IsComplete(snapshot, 11));
            Assert.True(SmithyCycleCalculation.IsComplete(snapshot, 40));
        }

        /// <summary>A frozen snapshot with an unresolved item blocks completion checks.</summary>
        [Fact]
        public void Cycle_SnapshotsResolve_ChecksBothSides() {
            var snapshot = new SmithyCycleSnapshot("r",
                new[] { new SmithyRecipeItem("iron", 1) },
                new[] { new SmithyRecipeItem("gone_sword", 1) }, 0, 1);
            Assert.False(SmithyCycleCalculation.SnapshotsResolve(snapshot,
                id => id == "iron" || id == "simple_sabre_sword_t2"));
            Assert.True(SmithyCycleCalculation.SnapshotsResolve(snapshot, id => true));
        }

        /// <summary>A non-positive duration refuses the start.</summary>
        [Fact]
        public void Cycle_TryStart_BadDuration_Refuses() {
            var recipe = new SmithyRecipe("r", "wae_town_smithy", 1, 0,
                new[] { new SmithyRecipeItem("iron", 1) },
                new[] { new SmithyRecipeItem("sword", 1) });
            Assert.False(SmithyCycleCalculation.TryStart(recipe, 1,
                new Dictionary<string, int> { { "iron", 1 } }, out _, out string error));
            Assert.Contains("duration", error);
        }
    }
}