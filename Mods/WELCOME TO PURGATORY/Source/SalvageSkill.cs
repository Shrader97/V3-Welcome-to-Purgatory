// Salvage Operations action skill: tells the XML whether this hit is on something that really has salvage in it.
// The game gives salvageable blocks no common label, so XML alone can't tell a car from a wall.
using System;
using System.Collections.Generic;
using HarmonyLib;

namespace ActionSkillsConstruction
{
    public static class Salvage
    {
        public const string HitVar = ".AS_SalvageHit";   // 1 while the game handles a hit on something salvageable
        public const string CutVar = ".AS_SalvageCut";   // 1 when that hit was rolled as double, set in progression.xml

        public static bool HasSalvage(string tag, int maxCount)
        {
            if (maxCount <= 0 || string.IsNullOrEmpty(tag)) return false;
            foreach (string t in tag.Split(',')) if (t.Trim() == "salvageHarvest") return true;
            return false;
        }

        public static bool HasSalvage(Dictionary<EnumDropEvent, List<Block.SItemDropProb>> drops)
        {
            List<Block.SItemDropProb> list;
            if (drops == null || !drops.TryGetValue(EnumDropEvent.Harvest, out list) || list == null) return false;
            foreach (Block.SItemDropProb d in list) if (HasSalvage(d.tag, d.maxCount)) return true;
            return false;
        }
    }

    [HarmonyPatch(typeof(GameUtils), "HarvestOnAttack")]
    public static class SalvageHit
    {
        static void Prefix(ItemActionData __0)
        {
            try
            {
                if (__0 == null || __0.invData == null || __0.attackDetails == null) return;
                EntityPlayerLocal player = __0.invData.holdingEntity as EntityPlayerLocal;
                if (player == null || player.Buffs == null) return;
                bool hit = __0.attackDetails.bBlockHit && Salvage.HasSalvage(__0.attackDetails.itemsToDrop);
                player.Buffs.SetCustomVar(Salvage.HitVar, hit ? 1f : 0f, false);
                player.Buffs.SetCustomVar(Salvage.CutVar, 0f, false);
            }
            catch (Exception e) { Log.Warning("[ActionSkills] Salvage: " + e); }
        }
    }
}
