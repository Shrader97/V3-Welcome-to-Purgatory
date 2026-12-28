// Cooking action skill: XP when a dish is finished, faster cooking, and a chance of a double batch.
// The game has no XML event for finished crafting, so XML alone can't do this.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace ActionSkillsConstruction
{
    public static class Cooking
    {
        public const string Perk = "perkASCooking";
        public const string XPVar = "AS_Cooking_XP";
        public const float FasterPerLevel = 0.0025f; // 0.25% per level, 50% at level 200
        public const float DoublePerLevel = 0.0025f; // 0.25% per level, 50% at level 200
        public const float Max = 0.5f;
        static readonly System.Random rand = new System.Random();

        public static float FromLevel(float level, float perLevel) { return Math.Max(0f, Math.Min(Max, level * perLevel)); }

        public static float Level(EntityPlayerLocal player)
        {
            if (player == null || player.Progression == null) return 0f;
            ProgressionValue pv = player.Progression.GetProgressionValue(Perk);
            return pv == null ? 0f : pv.GetCalculatedLevel(player);
        }

        public static bool IsCookingArea(string area)
        {
            return !string.IsNullOrEmpty(area) && (area.Equals("campfire", StringComparison.OrdinalIgnoreCase)
                || area.Equals("WorkingStove", StringComparison.OrdinalIgnoreCase) || area.Equals("microwave", StringComparison.OrdinalIgnoreCase));
        }

        // Glue, paint, medicine and so on are made at a campfire too, but are not cooking
        public static bool IsDish(string name, string area, bool edible)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (string s in new string[] { "resource", "drug", "medical", "ammo" })
                if (name.StartsWith(s, StringComparison.OrdinalIgnoreCase)) return false;
            return edible || IsCookingArea(area);
        }

        public static bool IsDish(Recipe r)
        {
            if (r == null || r.IsScrap) return false;
            ItemClass ic = ItemClass.GetForId(r.itemValueType);
            // ASFood is put on every item that gives food or water, in items.xml
            return IsDish(r.GetName(), r.craftingArea, ic != null && ic.Properties != null && ic.Properties.Values.ContainsKey("ASFood"));
        }

        public static int XPFor(int ingredients) { return 10 + 5 * Math.Max(0, Math.Min(8, ingredients - 1)); }

        public static int Batches(int items, int perBatch) { return Math.Max(1, (int)Math.Round(items / (double)Math.Max(1, perBatch))); }

        public static int RollDoubles(int batches, float chance)
        {
            int n = 0;
            for (int i = 0; i < batches && i < 10000; i++) if (rand.NextDouble() < chance) n++;
            return n;
        }

        public static void Finished(EntityPlayerLocal player, Recipe recipe, int batches, int perBatch)
        {
            if (player == null || player.Buffs == null) return;
            int kinds = recipe.ingredients == null ? 1 : recipe.ingredients.Count;
            player.Buffs.SetCustomVar(XPVar, player.Buffs.GetCustomVar(XPVar) + XPFor(kinds) * batches);
            int extra = RollDoubles(batches, FromLevel(Level(player), DoublePerLevel)) * perBatch;
            if (extra <= 0) return;
            LocalPlayerUI ui = LocalPlayerUI.GetUIForPlayer(player);
            if (ui == null || ui.xui == null || ui.xui.PlayerInventory == null) return;
            int stackMax = Math.Max(1, ItemClass.GetForId(recipe.itemValueType).Stacknumber.Value);
            while (extra > 0)
            {
                int n = Math.Min(extra, stackMax);
                extra -= n;
                ItemStack stack = new ItemStack(new ItemValue(recipe.itemValueType, false), n);
                if (!ui.xui.PlayerInventory.AddItem(stack)) ui.xui.PlayerInventory.DropItem(stack);
            }
        }

        public static int PerBatch(EntityPlayerLocal player, Recipe r)
        {
            LocalPlayerUI ui = LocalPlayerUI.GetUIForPlayer(player);
            return ui == null || ui.xui == null ? Math.Max(1, r.count) : Math.Max(1, XUiM_Recipes.GetRecipeCraftOutputCount(ui.xui, r));
        }
    }

    // Dishes finished at a campfire, stove or microwave. The game hands these over when the player next opens it
    [HarmonyPatch(typeof(EntityPlayerLocal), "GiveExp")]
    public static class CookedAtStation
    {
        static void Postfix(EntityPlayerLocal __instance, CraftCompleteData __0)
        {
            try
            {
                if (__0 == null || !string.IsNullOrEmpty(__0.ItemScrapped) || __0.CraftedItemStack == null) return;
                List<Recipe> all = CraftingManager.GetRecipes(__0.RecipeName);
                if (all == null) return;
                foreach (Recipe r in all)
                {
                    if (!Cooking.IsDish(r)) continue;
                    int per = Cooking.PerBatch(__instance, r);
                    Cooking.Finished(__instance, r, Cooking.Batches(__0.CraftedItemStack.count, per), per);
                    return;
                }
            }
            catch (Exception e) { Log.Warning("[ActionSkills] Cooking XP: " + e); }
        }
    }

    // Food made by hand in the backpack. The recipe here already holds its final amount
    [HarmonyPatch(typeof(XUiC_RecipeStack), "giveExp")]
    public static class CookedByHand
    {
        static void Postfix(XUiC_RecipeStack __instance)
        {
            try
            {
                Recipe r = __instance.recipe;
                if (Cooking.IsDish(r)) Cooking.Finished(__instance.xui.playerUI.entityPlayer, r, 1, Math.Max(1, r.count));
            }
            catch (Exception e) { Log.Warning("[ActionSkills] Cooking XP: " + e); }
        }
    }

    [HarmonyPatch(typeof(XUiM_Recipes), "GetRecipeCraftTime")]
    public static class CookFaster
    {
        static void Postfix(XUi __0, Recipe __1, ref float __result)
        {
            try
            {
                if (__result > 0f && __0 != null && Cooking.IsDish(__1)) __result *= 1f - Cooking.FromLevel(Cooking.Level(__0.playerUI.entityPlayer), Cooking.FasterPerLevel);
            }
            catch (Exception) { }
        }
    }
}
