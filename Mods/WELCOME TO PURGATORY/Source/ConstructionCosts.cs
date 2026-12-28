// Construction action skill: cheaper block upgrades and repairs, and less tool wear from repairing.
// The game has these amounts fixed in code, so XML alone can't change them.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ActionSkillsConstruction
{
    public class Init : IModApi
    {
        public void InitMod(Mod _modInstance)
        {
            // Each change is separate, so if one can't start the others still work
            Harmony harmony = new Harmony("actionskills.construction");
            int ok = 0, bad = 0;
            foreach (Type t in Assembly.GetExecutingAssembly().GetTypes())
            {
                if (t.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try { harmony.CreateClassProcessor(t).Patch(); ok++; }
                catch (Exception e) { bad++; Log.Warning("[ActionSkills] " + t.Name + " could not start: " + e); }
            }
            Log.Out("[ActionSkills] ready, " + ok + " started, " + bad + " failed");
        }
    }

    public static class Costs
    {
        public const string Perk = "perkASConstruction";
        public const float PerLevel = 0.0025f; // 0.25% per level, 50% at level 200
        public const float Max = 0.5f;
        static readonly System.Random rand = new System.Random();

        public static float Reduction()
        {
            try
            {
                if (GameManager.Instance == null || GameManager.Instance.World == null) return 0f;
                EntityPlayerLocal player = GameManager.Instance.World.GetPrimaryPlayer();
                if (player == null || player.Progression == null) return 0f;
                ProgressionValue pv = player.Progression.GetProgressionValue(Perk);
                if (pv == null) return 0f;
                return FromLevel(pv.GetCalculatedLevel(player));
            }
            catch (Exception) { return 0f; }
        }

        public static float FromLevel(float level) { return Math.Max(0f, Math.Min(Max, level * PerLevel)); }

        // What you must be carrying: rounded up, so it always covers what is taken
        public static int Needed(int count, float reduction)
        {
            if (count <= 1 || reduction <= 0f) return count;
            return Math.Max(1, (int)Math.Ceiling(count * (1.0 - reduction) - 0.0001));
        }

        // What is taken: the fraction is rolled, so every level helps on average. Never below 1
        public static int Taken(int count, float reduction, double roll)
        {
            if (count <= 1 || reduction <= 0f) return count;
            double exact = count * (1.0 - reduction);
            int whole = (int)Math.Floor(exact + 0.0001);
            if (roll < exact - whole) whole++;
            return Math.Max(1, whole);
        }

        public static bool ParseNeeded(string s, out int count)
        {
            bool ok = int.TryParse(s, out count);
            if (ok) count = Needed(count, Reduction());
            return ok;
        }

        public static bool ParseTaken(string s, out int count)
        {
            bool ok = int.TryParse(s, out count);
            if (ok) count = Taken(count, Reduction(), rand.NextDouble());
            return ok;
        }

        public static int RollTaken(int count) { return Taken(count, Reduction(), rand.NextDouble()); }

        public static void SetWear(ItemValue item, float newUseTimes)
        {
            float before = item.UseTimes;
            item.UseTimes = before + (newUseTimes - before) * (1f - Reduction());
        }

        // Swaps the number lookup for UpgradeBlock's ItemCount only, not the hit count next to it
        public static IEnumerable<CodeInstruction> SwapItemCount(IEnumerable<CodeInstruction> code, string replacement)
        {
            FieldInfo itemCount = AccessTools.Field(typeof(Block), "PropUpgradeBlockItemCount");
            MethodInfo parse = AccessTools.Method(typeof(int), "TryParse", new Type[] { typeof(string), typeof(int).MakeByRefType() });
            MethodInfo mine = AccessTools.Method(typeof(Costs), replacement);
            bool armed = false; int done = 0;
            foreach (CodeInstruction i in code)
            {
                if (i.LoadsField(itemCount)) armed = true;
                else if (armed && i.Calls(parse)) { i.opcode = OpCodes.Call; i.operand = mine; armed = false; done++; }
                yield return i;
            }
            if (done != 1) Log.Warning("[ActionSkills] Upgrade cost: expected 1 match, found " + done);
        }
    }

    [HarmonyPatch(typeof(ItemActionRepair), "CanRemoveRequiredResource")]
    public static class UpgradeNeeded
    {
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) { return Costs.SwapItemCount(instructions, "ParseNeeded"); }
    }

    [HarmonyPatch(typeof(ItemActionRepair), "RemoveRequiredResource")]
    public static class UpgradeTaken
    {
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) { return Costs.SwapItemCount(instructions, "ParseTaken"); }
    }

    [HarmonyPatch(typeof(ItemActionRepair), "canRemoveRequiredItem")]
    public static class RepairNeeded
    {
        static void Prefix(ItemStack __1) { if (__1 != null) __1.count = Costs.Needed(__1.count, Costs.Reduction()); }
    }

    [HarmonyPatch(typeof(ItemActionRepair), "removeRequiredItem")]
    public static class RepairTaken
    {
        static void Prefix(ItemStack __1) { if (__1 != null) __1.count = Costs.RollTaken(__1.count); }
    }

    [HarmonyPatch(typeof(ItemActionRepair), "ExecuteAction")]
    public static class RepairWear
    {
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo set = AccessTools.PropertySetter(typeof(ItemValue), "UseTimes");
            MethodInfo mine = AccessTools.Method(typeof(Costs), "SetWear");
            int done = 0;
            foreach (CodeInstruction i in instructions)
            {
                if (i.Calls(set)) { i.opcode = OpCodes.Call; i.operand = mine; done++; }
                yield return i;
            }
            if (done != 1) Log.Warning("[ActionSkills] Tool wear: expected 1 match, found " + done);
        }
    }
}
