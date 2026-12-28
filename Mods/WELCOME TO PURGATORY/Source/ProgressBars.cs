// Progress bars in the skills menu: how much XP you have towards the next level of each action skill, and how much you need.
// Fills in the {as_...} values used by Config/XUi_InGame/templates.xml and windows.xml
using System;
using System.Globalization;
using HarmonyLib;

namespace ActionSkillsConstruction
{
    public struct SkillProgress
    {
        public bool Show, Maxed;
        public int Have, Need, Level;

        // total and nextAdd are the mod's own counters: total is all XP ever needed for the next level, nextAdd is this level's share of it
        public static SkillProgress From(float xp, float total, float nextAdd, float level, int maxLevel, bool capped)
        {
            SkillProgress p = new SkillProgress { Show = true, Level = (int)level };
            if (total <= 0f || nextAdd <= 0f) { total = 500f; nextAdd = 500f; xp = 0f; }
            p.Maxed = capped || p.Level >= maxLevel;
            p.Need = Math.Max(1, (int)Math.Ceiling(nextAdd));
            p.Have = Math.Max(0, Math.Min(p.Need, (int)Math.Floor(xp - (total - nextAdd))));
            return p;
        }

        public static SkillProgress For(EntityPlayerLocal player, ProgressionValue skill)
        {
            string name = skill == null ? null : skill.Name;
            if (player == null || player.Buffs == null || name == null || !name.StartsWith("perkAS", StringComparison.OrdinalIgnoreCase)) return new SkillProgress();
            string v = "AS_" + name.Substring(6) + "_";
            EntityBuffs b = player.Buffs;
            return From(b.GetCustomVar(v + "XP"), b.GetCustomVar(v + "LvlNextTotal"), b.GetCustomVar(v + "LvlNextAdd"),
                skill.GetCalculatedLevel(player), skill.ProgressionClass.MaxLevel, b.GetCustomVar(v + "Lvl") >= skill.ProgressionClass.MaxLevel);
        }

        static string N(int n) { return n.ToString("#,0", CultureInfo.InvariantCulture); }

        // One of the {as_...} values, or null if it isn't one of ours
        public string Value(string binding)
        {
            switch (binding)
            {
                case "as_show": return Show ? "true" : "false";
                case "as_fill": return !Show ? "0" : Maxed ? "1" : ((float)Have / Need).ToString("0.###", CultureInfo.InvariantCulture);
                case "as_xp": return !Show ? "" : Maxed ? "MAX" : N(Have) + " / " + N(Need) + " XP";
                case "as_short": return !Show ? "" : Maxed ? "MAX" : N(Have) + " / " + N(Need);
                case "as_next": return !Show ? "" : Maxed ? "Highest level reached" : "Progress to level " + (Level + 1);
                case "as_left": return !Show || Maxed ? "" : N(Need - Have) + " XP to go";
                default: return null;
            }
        }

        public static bool Bind(XUiController c, ProgressionValue skill, ref string value, string binding, ref bool result)
        {
            if (binding == null || !binding.StartsWith("as_", StringComparison.Ordinal)) return true;
            string s = null;
            try { s = For(c.xui.playerUI.entityPlayer, skill).Value(binding); }
            catch (Exception) { s = new SkillProgress().Value(binding); }
            if (s == null) return true;
            value = s;
            result = true;
            return false;
        }
    }

    [HarmonyPatch(typeof(XUiC_SkillEntry), "GetBindingValueInternal")]
    public static class RowBar
    {
        static bool Prefix(XUiC_SkillEntry __instance, ref string __0, string __1, ref bool __result)
        {
            return SkillProgress.Bind(__instance, __instance.Skill, ref __0, __1, ref __result);
        }
    }

    [HarmonyPatch(typeof(XUiC_SkillPerkInfoWindow), "GetBindingValueInternal")]
    public static class DetailsBar
    {
        static bool Prefix(XUiC_SkillPerkInfoWindow __instance, ref string __0, string __1, ref bool __result)
        {
            return SkillProgress.Bind(__instance, __1 != null && __1.StartsWith("as_", StringComparison.Ordinal) ? __instance.CurrentSkill : null, ref __0, __1, ref __result);
        }
    }
}
