// Solar panels can be wired to each other. Wired panels work as one big panel:
// the watts of all of them are added up, and everything that is wired to any of them shares that power.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace SwampsBiome
{
    public static class SolarArray
    {
        class State { public int Total = -1; public float Next; }
        static readonly ConditionalWeakTable<PowerSolarPanel, State> states = new ConditionalWeakTable<PowerSolarPanel, State>();
        static readonly List<PowerSolarPanel> list = new List<PowerSolarPanel>();

        // replaced by the test program
        public static Func<float> Now = () => Time.time;
        public static Action<PowerSolarPanel> CheckLight = p => p.CheckLightLevel();

        public static bool InArray(PowerSolarPanel p)
        {
            if (p.Parent is PowerSolarPanel) return true;
            for (int i = 0; i < p.Children.Count; i++) if (p.Children[i] is PowerSolarPanel) return true;
            return false;
        }

        // a panel only ever has another panel as its parent
        public static PowerSolarPanel Root(PowerSolarPanel p)
        {
            while (p.Parent is PowerSolarPanel) p = (PowerSolarPanel)p.Parent;
            return p;
        }

        static void Collect(PowerSolarPanel p, List<PowerSolarPanel> l)
        {
            l.Add(p);
            for (int i = 0; i < p.Children.Count; i++) if (p.Children[i] is PowerSolarPanel c) Collect(c, l);
        }

        static bool Working(PowerSolarPanel p) { return p.IsOn && p.HasLight; }

        static int Total(List<PowerSolarPanel> l)
        {
            int t = 0;
            for (int i = 0; i < l.Count; i++) if (Working(l[i])) t += l[i].MaxOutput;
            return Math.Min(t, ushort.MaxValue);
        }

        public static void Stats(PowerSolarPanel p, out int max, out int used)
        {
            var l = new List<PowerSolarPanel>(); Collect(Root(p), l); max = 0; used = 0;
            for (int i = 0; i < l.Count; i++) { if (l[i].IsOn) max += l[i].MaxOutput; used += l[i].LastPowerUsed; }
        }

        public static bool HasPower(PowerSolarPanel p)
        {
            var l = new List<PowerSolarPanel>(); Collect(Root(p), l); return Total(l) > 0;
        }

        public static void Update(PowerSolarPanel root)
        {
            list.Clear(); Collect(root, list);
            State st = states.GetOrCreateValue(root);
            bool changed = false;
            if (Now() > st.Next)
            {
                st.Next = Now() + 2f;
                for (int i = 0; i < list.Count; i++)
                {
                    if (!list[i].IsOn) continue;
                    bool was = list[i].HasLight; CheckLight(list[i]); if (was != list[i].HasLight) changed = true;
                }
            }
            for (int i = 0; i < list.Count; i++) if (list[i].hasChangesLocal) { changed = true; list[i].hasChangesLocal = false; }
            int total = Total(list);
            if (!changed && total == st.Total) return;
            // less power than before: switch everything off first, so that nothing keeps running on power that is gone
            if (total < st.Total) Each((c) => c.HandleDisconnect());
            st.Total = total;
            ushort power = (ushort)total;
            if (total > 0) Each((c) => c.HandlePowerReceived(ref power));
            int used = total - power;
            for (int i = 0; i < list.Count; i++)
            {
                int own = Working(list[i]) ? list[i].MaxOutput : 0, u = Math.Min(own, used); used -= u;
                list[i].CurrentPower = (ushort)own; list[i].LastPowerUsed = (ushort)u;
            }
            Each((c) => c.HandlePowerUpdate(total > 0));
        }

        static void Each(Action<PowerItem> f)
        {
            for (int i = 0; i < list.Count; i++)
                for (int j = 0; j < list[i].Children.Count; j++)
                    if (!(list[i].Children[j] is PowerSolarPanel)) f(list[i].Children[j]);
        }

        // Every power block can have one wire going in. A panel that already has one is joined the other way around.
        public static void Join(PowerSolarPanel child, PowerSolarPanel other)
        {
            var path = new List<PowerSolarPanel>();
            for (var p = other; p != null; p = p.Parent as PowerSolarPanel) path.Add(p);
            PowerManager m = PowerManager.Instance;
            for (int i = 0; i + 1 < path.Count; i++) m.SetParent(path[i], (PowerItem)null);
            for (int i = 1; i < path.Count; i++) m.SetParent(path[i], path[i - 1]);
            m.SetParent(other, child);
            Wires(child); for (int i = 0; i < path.Count; i++) Wires(path[i]);
        }

        static void Wires(PowerItem p)
        {
            TileEntityPowered t = p.TileEntity; if (t == null) return;
            t.CreateWireDataFromPowerItem(); t.SendWireData(); t.RemoveWires(); t.DrawWires();
        }
    }

    [HarmonyPatch(typeof(TileEntityPowerSource), "CanHaveParent")]
    static class SolarWire
    {
        static void Postfix(TileEntityPowerSource __instance, IPowered powered, ref bool __result)
        {
            if (!__result && __instance.PowerItemType == PowerItem.PowerItemTypes.SolarPanel && powered is TileEntityPowered t && t.PowerItemType == PowerItem.PowerItemTypes.SolarPanel) __result = true;
        }
    }

    [HarmonyPatch(typeof(PowerManager), "SetParent", new[] { typeof(PowerItem), typeof(PowerItem) })]
    static class SolarJoin
    {
        static bool Prefix(PowerItem child, PowerItem parent)
        {
            if (!(child is PowerSolarPanel c) || !(parent is PowerSolarPanel p) || c.Parent == null) return true;
            if (SolarArray.Root(c) != SolarArray.Root(p)) SolarArray.Join(c, p);
            return false;    // already wired together
        }
    }

    [HarmonyPatch(typeof(PowerManager), "RemoveParent")]
    static class SolarSplit
    {
        static void Prefix(PowerItem node, out PowerItem __state) { __state = node.Parent; }
        static void Postfix(PowerItem node, PowerItem __state)
        {
            if (!(node is PowerSolarPanel) || !(__state is PowerSolarPanel)) return;
            // both halves start again with their own power
            __state.HandleDisconnect(); __state.SendHasLocalChangesToRoot(); node.SendHasLocalChangesToRoot();
        }
    }

    [HarmonyPatch(typeof(PowerSource), "Update")]
    static class SolarUpdate
    {
        static bool Prefix(PowerSource __instance)
        {
            if (!(__instance is PowerSolarPanel p) || !SolarArray.InArray(p)) return true;
            if (!(p.Parent is PowerSolarPanel)) SolarArray.Update(p);
            return false;
        }
    }

    // a battery bank on a panel that is off still gets the power of the other panels
    [HarmonyPatch(typeof(PowerBatteryBank), "ParentPowering", MethodType.Getter)]
    static class SolarBattery
    {
        static void Postfix(PowerBatteryBank __instance, ref bool __result)
        {
            if (!__result && __instance.Parent is PowerSolarPanel p && SolarArray.InArray(p)) __result = SolarArray.HasPower(p);
        }
    }

    // the window of a wired panel shows the watts of all panels together
    [HarmonyPatch(typeof(XUiC_PowerSourceStats), "GetBindingValueInternal")]
    static class SolarWindow
    {
        static void Postfix(XUiC_PowerSourceStats __instance, ref string value, string bindingName)
        {
            if (bindingName != "maxoutput" && bindingName != "power" && bindingName != "powerfill") return;
            if (__instance.tileEntity == null || !(__instance.tileEntity.GetPowerItem() is PowerSolarPanel p) || !SolarArray.InArray(p)) return;
            int max, used; SolarArray.Stats(p, out max, out used);
            if (bindingName == "maxoutput") value = max.ToString();
            else if (bindingName == "power") value = used.ToString();
            else value = (max == 0 ? 0f : (float)used / max).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
