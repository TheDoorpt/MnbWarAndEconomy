using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace WarAndEconomy.Economy.FirstChain {
    /// <summary>One input or output line of a production recipe.</summary>
    /// <param name="ItemId">The stable item string ID.</param>
    /// <param name="Count">The positive item count per cycle.</param>
    internal sealed record SmithyRecipeItem(string ItemId, int Count);

    /// <summary>One parsed and bound production recipe of the mod schema.</summary>
    internal sealed class SmithyRecipe {
        /// <summary>Creates one recipe.</summary>
        /// <param name="recipeId">The unique recipe ID.</param>
        /// <param name="buildingTypeId">The owning building type ID.</param>
        /// <param name="minimumBuildingLevel">The minimum building level, at least one.</param>
        /// <param name="durationDays">The positive cycle duration in whole days.</param>
        /// <param name="inputs">The non-empty input lines.</param>
        /// <param name="outputs">The non-empty output lines.</param>
        internal SmithyRecipe(string recipeId, string buildingTypeId, int minimumBuildingLevel,
            int durationDays, IReadOnlyList<SmithyRecipeItem> inputs, IReadOnlyList<SmithyRecipeItem> outputs) {
            RecipeId = recipeId;
            BuildingTypeId = buildingTypeId;
            MinimumBuildingLevel = minimumBuildingLevel;
            DurationDays = durationDays;
            Inputs = inputs;
            Outputs = outputs;
        }

        /// <summary>The unique recipe ID.</summary>
        internal string RecipeId { get; }

        /// <summary>The owning building type ID.</summary>
        internal string BuildingTypeId { get; }

        /// <summary>The minimum building level.</summary>
        internal int MinimumBuildingLevel { get; }

        /// <summary>The positive cycle duration in whole days.</summary>
        internal int DurationDays { get; }

        /// <summary>The non-empty input lines.</summary>
        internal IReadOnlyList<SmithyRecipeItem> Inputs { get; }

        /// <summary>The non-empty output lines.</summary>
        internal IReadOnlyList<SmithyRecipeItem> Outputs { get; }
    }

    /// <summary>The result of the schema parse step, before any world binding.</summary>
    internal sealed class SmithyRecipeParseResult {
        /// <summary>Creates one parse result.</summary>
        /// <param name="schemaVersion">The declared schema version string.</param>
        /// <param name="recipes">The parsed recipes in file order.</param>
        /// <param name="errors">The structured parse errors with recipe IDs and fields.</param>
        internal SmithyRecipeParseResult(string schemaVersion, IReadOnlyList<SmithyRecipe> recipes,
            IReadOnlyList<string> errors) {
            SchemaVersion = schemaVersion;
            Recipes = recipes;
            Errors = errors;
        }

        /// <summary>The declared schema version string.</summary>
        internal string SchemaVersion { get; }

        /// <summary>The parsed recipes in file order.</summary>
        internal IReadOnlyList<SmithyRecipe> Recipes { get; }

        /// <summary>The structured parse errors with recipe IDs and fields.</summary>
        internal IReadOnlyList<string> Errors { get; }
    }

    /// <summary>Pure parse of the mod production-recipe XML schema (plan §13.2).</summary>
    /// <remarks>
    /// The first loader step reads the schema only: numbers parse with the invariant culture,
    /// every error names the recipe ID and the field, and no world data is consulted here.
    /// </remarks>
    internal static class SmithyRecipeParser {
        /// <summary>The only supported schema version.</summary>
        internal const string CurrentSchema = "1";

        /// <summary>Parses the recipe XML text without touching the world.</summary>
        /// <param name="xml">The full XML document text.</param>
        /// <returns>The parse result with recipes and structured errors.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the text is missing.</exception>
        internal static SmithyRecipeParseResult Parse(string? xml) {
            if (xml == null) {
                throw new ArgumentNullException(nameof(xml));
            }
            var errors = new List<string>();
            var recipes = new List<SmithyRecipe>();
            XDocument document;
            try {
                document = XDocument.Parse(xml, LoadOptions.None);
            }
            catch (XmlException exception) {
                errors.Add("XML: " + exception.Message);
                return new SmithyRecipeParseResult("", recipes, errors);
            }
            XElement? root = document.Root;
            if (root == null || root.Name != "ProductionRecipes") {
                errors.Add("Root: expected <ProductionRecipes>.");
                return new SmithyRecipeParseResult("", recipes, errors);
            }
            string schema = root.Attribute("schemaVersion")?.Value ?? "";
            if (schema != CurrentSchema) {
                errors.Add("schemaVersion: unknown version '" + schema + "'; expected '" + CurrentSchema + "'.");
            }
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (XElement element in root.Elements("Recipe")) {
                string recipeId = element.Attribute("id")?.Value ?? "";
                if (recipeId.Length == 0) {
                    errors.Add("Recipe: missing id.");
                    continue;
                }
                if (!seenIds.Add(recipeId)) {
                    errors.Add(recipeId + ": duplicate recipe id.");
                    continue;
                }
                string buildingTypeId = element.Attribute("buildingTypeId")?.Value ?? "";
                if (buildingTypeId.Length == 0) {
                    errors.Add(recipeId + ": missing buildingTypeId.");
                }
                if (!TryInt(element.Attribute("minimumBuildingLevel"), out int minimumLevel)) {
                    errors.Add(recipeId + ": minimumBuildingLevel is not an integer.");
                    continue;
                }
                if (!TryInt(element.Attribute("durationDays"), out int durationDays)) {
                    errors.Add(recipeId + ": durationDays is not an integer.");
                    continue;
                }
                XElement? inputsNode = element.Element("Inputs");
                XElement? outputsNode = element.Element("Outputs");
                if (inputsNode == null || outputsNode == null) {
                    errors.Add(recipeId + ": missing Inputs or Outputs section.");
                    continue;
                }
                if (!TryItems(errors, recipeId, "Inputs", inputsNode, out IReadOnlyList<SmithyRecipeItem> inputs)) {
                    continue;
                }
                if (!TryItems(errors, recipeId, "Outputs", outputsNode, out IReadOnlyList<SmithyRecipeItem> outputs)) {
                    continue;
                }
                recipes.Add(new SmithyRecipe(recipeId, buildingTypeId, minimumLevel, durationDays, inputs, outputs));
            }
            return new SmithyRecipeParseResult(schema, recipes, errors);
        }

        /// <summary>Pars one integer attribute with the invariant culture.</summary>
        private static bool TryInt(XAttribute? attribute, out int value) {
            value = 0;
            if (attribute == null) {
                return false;
            }
            return int.TryParse(attribute.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>Parses one Item list section with unique IDs and positive counts.</summary>
        private static bool TryItems(List<string> errors, string recipeId, string section, XElement node,
            out IReadOnlyList<SmithyRecipeItem> items) {
            items = Array.Empty<SmithyRecipeItem>();
            var parsed = new List<SmithyRecipeItem>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (XElement element in node.Elements("Item")) {
                string itemId = element.Attribute("id")?.Value ?? "";
                if (itemId.Length == 0) {
                    errors.Add(recipeId + ": " + section + " contains an Item without an id.");
                    return false;
                }
                if (!seen.Add(itemId)) {
                    errors.Add(recipeId + ": " + section + " repeats the item '" + itemId + "'.");
                    return false;
                }
                if (!TryInt(element.Attribute("count"), out int count) || count <= 0) {
                    errors.Add(recipeId + ": " + section + " count of '" + itemId + "' is not a positive integer.");
                    return false;
                }
                parsed.Add(new SmithyRecipeItem(itemId, count));
            }
            if (parsed.Count == 0) {
                errors.Add(recipeId + ": " + section + " is empty; a free recipe is not allowed.");
                return false;
            }
            items = parsed;
            return true;
        }
    }

    /// <summary>Binds parsed recipes to the loaded world catalog (plan §13.3 step two).</summary>
    /// <remarks>
    /// The second loader step resolves every item reference against the loaded item catalog,
    /// checks the recipe against the test profile, and publishes only the whole validated set.
    /// </remarks>
    internal static class SmithyRecipeBinder {
        /// <summary>The validated recipe set or the structured binding errors.</summary>
        /// <param name="Recipes">The whole validated set; empty when any error exists.</param>
        /// <param name="Errors">The binding errors with recipe IDs; empty on success.</param>
        internal sealed record Result(IReadOnlyList<SmithyRecipe> Recipes, IReadOnlyList<string> Errors);

        /// <summary>Binds a parse result to the world catalog and the test profile.</summary>
        /// <param name="parsed">The parse step result.</param>
        /// <param name="expectedBuildingTypeId">The own building type every recipe must target.</param>
        /// <param name="itemExists">Resolves one item ID against the loaded catalog.</param>
        /// <param name="expectedOutputItemId">The test-branch sword the test recipe must produce; may be null.</param>
        /// <returns>The validated set or the errors; never a partial set.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the parse result is missing.</exception>
        internal static Result Bind(SmithyRecipeParseResult? parsed, string expectedBuildingTypeId,
            Func<string, bool> itemExists, string? expectedOutputItemId = null) {
            if (parsed == null) {
                throw new ArgumentNullException(nameof(parsed));
            }
            var errors = new List<string>(parsed.Errors);
            foreach (SmithyRecipe recipe in parsed.Recipes) {
                if (recipe.BuildingTypeId != expectedBuildingTypeId) {
                    errors.Add(recipe.RecipeId + ": buildingTypeId '" + recipe.BuildingTypeId
                        + "' is not the own type '" + expectedBuildingTypeId + "'.");
                }
                if (recipe.MinimumBuildingLevel < 1) {
                    errors.Add(recipe.RecipeId + ": minimumBuildingLevel must be positive.");
                }
                if (recipe.DurationDays <= 0) {
                    errors.Add(recipe.RecipeId + ": durationDays must be positive.");
                }
                foreach (SmithyRecipeItem item in recipe.Inputs.Concat(recipe.Outputs)) {
                    if (!itemExists(item.ItemId)) {
                        errors.Add(recipe.RecipeId + ": the item '" + item.ItemId + "' is not loaded.");
                    }
                }
            }
            if (expectedOutputItemId != null) {
                bool producesSword = parsed.Recipes.Any(recipe =>
                    recipe.Outputs.Any(output => output.ItemId == expectedOutputItemId));
                if (!producesSword) {
                    errors.Add("profile: no recipe produces the agreed test sword '" + expectedOutputItemId + "'.");
                }
            }
            if (errors.Count > 0) {
                return new Result(Array.Empty<SmithyRecipe>(), errors);
            }
            return new Result(parsed.Recipes, Array.Empty<string>());
        }
    }
}