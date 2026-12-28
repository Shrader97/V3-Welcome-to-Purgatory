// Purgatory's Working Stove is wired straight to a generator, battery or solar bank and only cooks while it has power.
//
// In the game a block is either a cooking station or a powered block, never both. The power network itself is kept
// separately and by position, so each stove gets a hidden power connection (StovePower) that the Wire Tool and
// the wires use, while the stove stays a normal station. The network saves the connection with the world by itself.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace PoweredStove
{
    public class Init : IModApi
    {
        public void InitMod(Mod _modInstance)
        {
            Harmony harmony = new Harmony("local.poweredstove");
            int ok = 0, bad = 0;
            foreach (Type t in Assembly.GetExecutingAssembly().GetTypes())
            {
                if (t.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try { harmony.CreateClassProcessor(t).Patch(); ok++; }
                catch (Exception e) { bad++; Log.Warning("[PoweredStove] " + t.Name + " could not start: " + e); }
            }
            Log.Out("[PoweredStove] 2.0 ready, " + ok + " started, " + bad + " failed");
        }
    }

    // The hidden power connection. It is never stored in the map and never sent over the network as a block
    public class StovePower : TileEntityPowered
    {
        public StovePower(Chunk chunk) : base(chunk) { }
        public override void setModified() { }
    }

    public static class Stove
    {
        public const string Prop = "NeedsPower";
        static readonly ConditionalWeakTable<TileEntityWorkstation, StovePower> known = new ConditionalWeakTable<TileEntityWorkstation, StovePower>();
        static bool warned;

        public static bool IsServer { get { return SingletonMonoBehaviour<ConnectionManager>.Instance.IsServer; } }

        public static bool Is(Block b) { return b != null && b.Properties != null && b.Properties.Values.ContainsKey(Prop); }

        public static void Warn(Exception e)
        {
            if (warned) return;
            warned = true;
            Log.Warning("[PoweredStove] " + e);
        }

        public static StovePower Known(TileEntityWorkstation te)
        {
            StovePower p;
            return te != null && known.TryGetValue(te, out p) ? p : null;
        }

        // The power connection of the stove at this position, made the first time it is asked for
        public static StovePower At(WorldBase world, Vector3i pos)
        {
            if (world == null) return null;
            return For(world, world.GetTileEntity(pos) as TileEntityWorkstation);
        }

        public static StovePower For(WorldBase world, TileEntityWorkstation te)
        {
            if (te == null || te.GetChunk() == null) return null;
            StovePower p;
            if (!known.TryGetValue(te, out p))
            {
                Vector3i pos = te.ToWorldPos();
                if (!Is(world.GetBlock(pos).Block)) return null;
                p = new StovePower(te.GetChunk());
                p.localChunkPos = te.localChunkPos;
                if (IsServer)
                {
                    // Left over from before this part of the map was last unloaded
                    PowerItem item = PowerManager.Instance.GetPowerItemByWorldPos(pos);
                    if (item != null && item.TileEntity is StovePower) item.TileEntity = null;
                }
                p.InitializePowerData();
                known.Add(te, p);
            }
            if (p.BlockTransform == null)
            {
                BlockEntityData d = te.GetChunk().GetBlockEntity(te.ToWorldPos());
                if (d != null && d.transform != null) Show(p, d);
            }
            return p;
        }

        public static void Show(StovePower p, BlockEntityData d)
        {
            p.BlockTransform = d.transform;
            p.MarkWireDirty();
            PowerItem item = p.GetPowerItem();
            if (item != null && item.Parent != null && item.Parent.TileEntity != null) item.Parent.TileEntity.MarkWireDirty();
        }

        public static void Forget(TileEntityWorkstation te)
        {
            StovePower p = Known(te);
            if (p == null) return;
            known.Remove(te);
            PowerItem item = p.GetPowerItem();
            if (item != null) item.RemoveTileEntity(p);
            p.RemoveWires();
        }

        // True for every normal station, and for a stove that has power.
        // Only the host knows the power network, so a visiting player's game leaves the decision to the host
        public static bool CanRun(WorldBase world, Vector3i pos, Block b)
        {
            if (world == null || !Is(b) || !IsServer) return true;
            PowerItem item = PowerManager.Instance.GetPowerItemByWorldPos(pos);
            return item != null && item.IsPowered;
        }

        public static bool CanRun(TileEntityWorkstation te)
        {
            World world = GameManager.Instance == null ? null : GameManager.Instance.World;
            if (te == null || world == null) return true;
            Vector3i pos = te.ToWorldPos();
            return CanRun(world, pos, world.GetBlock(pos).Block);
        }

        // Used in place of the normal lookup where wires are drawn
        public static TileEntity Find(WorldBase world, Vector3i pos)
        {
            TileEntity te = world.GetTileEntity(pos);
            TileEntityWorkstation w = te as TileEntityWorkstation;
            if (w == null) return te;
            StovePower p = For(world, w);
            return p != null ? p : te;
        }

        // What the Wire Tool is pointing at
        public static StovePower Target(ItemInventoryData data)
        {
            if (!IsServer) return null;
            EntityPlayerLocal player = data.holdingEntity as EntityPlayerLocal;
            if (player == null || player.HitInfo == null || !player.HitInfo.bHitValid) return null;
            return At(data.world, player.HitInfo.hit.blockPos);
        }

        public static string Message() { return Localization.Get("poweredStoveNoPower"); }
    }

    // ---- Wiring

    [HarmonyPatch(typeof(ItemActionConnectPower), "GetPoweredBlock", new Type[] { typeof(ItemInventoryData) })]
    public static class WireToolAim
    {
        static bool Prefix(ItemInventoryData __0, ref TileEntityPowered __result)
        {
            try { StovePower p = Stove.Target(__0); if (p != null) { __result = p; return false; } }
            catch (Exception e) { Stove.Warn(e); }
            return true;
        }
    }

    [HarmonyPatch(typeof(ItemActionConnectPower), "GetPoweredBlock", new Type[] { typeof(Vector3i) })]
    public static class WireToolStart
    {
        static bool Prefix(Vector3i __0, ref TileEntityPowered __result)
        {
            try
            {
                StovePower p = Stove.IsServer ? Stove.At(GameManager.Instance.World, __0) : null;
                if (p != null) { __result = p; return false; }
            }
            catch (Exception e) { Stove.Warn(e); }
            return true;
        }
    }

    [HarmonyPatch(typeof(ItemActionDisconnectPower), "GetPoweredBlock")]
    public static class WireToolCut
    {
        static bool Prefix(ItemInventoryData __0, ref IPowered __result)
        {
            try { StovePower p = Stove.Target(__0); if (p != null) { __result = p; return false; } }
            catch (Exception e) { Stove.Warn(e); }
            return true;
        }
    }

    // Same crosshair as other powered blocks
    [HarmonyPatch(typeof(ItemActionConnectPower), "GetCrosshairType")]
    public static class WireToolCrosshair
    {
        static void Postfix(ItemActionData __0, ref ItemClass.EnumCrosshairType __result)
        {
            try
            {
                EntityPlayerLocal player = __0.invData.holdingEntity as EntityPlayerLocal;
                if (player == null || !player.HitInfo.bHitValid || player.HitInfo.hit.distanceSq > Constants.cDigAndBuildDistance * Constants.cDigAndBuildDistance) return;
                if (Stove.IsServer && Stove.Is(__0.invData.world.GetBlock(player.HitInfo.hit.blockPos).Block)) __result = ItemClass.EnumCrosshairType.PowerItem;
            }
            catch (Exception e) { Stove.Warn(e); }
        }
    }

    [HarmonyPatch(typeof(TileEntityPowered), "DrawWires")]
    public static class DrawWiresToStove
    {
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo mine = AccessTools.Method(typeof(Stove), "Find");
            int done = 0;
            foreach (CodeInstruction i in instructions)
            {
                MethodInfo m = i.operand as MethodInfo;
                if (m != null && m.Name == "GetTileEntity" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(Vector3i))
                {
                    i.opcode = OpCodes.Call; i.operand = mine; done++;
                }
                yield return i;
            }
            if (done != 2) Log.Warning("[PoweredStove] Wires: expected 2 matches, found " + done);
        }
    }

    // ---- Keeping the hidden connection in step with the stove

    [HarmonyPatch(typeof(BlockWorkstation), "OnBlockEntityTransformBeforeActivated")]
    public static class StoveShown
    {
        static void Postfix(BlockWorkstation __instance, WorldBase __0, Vector3i __1, BlockEntityData __3)
        {
            try
            {
                if (!Stove.Is(__instance) || __3 == null) return;
                StovePower p = Stove.At(__0, __1);
                if (p != null) Stove.Show(p, __3);
            }
            catch (Exception e) { Stove.Warn(e); }
        }
    }

    [HarmonyPatch(typeof(BlockWorkstation), "OnBlockRemoved")]
    public static class StoveRemoved
    {
        static void Prefix(BlockWorkstation __instance, WorldBase __0, Vector3i __2, BlockValue __3)
        {
            try
            {
                if (!Stove.Is(__instance) || __3.ischild) return;
                TileEntityWorkstation te = __0.GetTileEntity(__2) as TileEntityWorkstation;
                if (!GameManager.IsDedicatedServer)
                {
                    // Lets go of a wire that is being pulled from this stove right now
                    EntityPlayerLocal player = __0.GetPrimaryPlayer();
                    ItemClass held = player == null ? null : player.inventory.holdingItem;
                    ItemActionConnectPower tool = held == null || held.Actions == null || held.Actions.Length < 2 ? null : held.Actions[1] as ItemActionConnectPower;
                    if (tool != null) tool.CheckForWireRemoveNeeded(player, __2);
                }
                if (Stove.IsServer)
                {
                    PowerItem item = PowerManager.Instance.GetPowerItemByWorldPos(__2);
                    if (item != null)
                    {
                        PowerItem parent = item.Parent;
                        PowerManager.Instance.RemovePowerNode(item);
                        if (parent != null && parent.TileEntity != null) parent.TileEntity.SendWireData();
                    }
                }
                Stove.Forget(te);
            }
            catch (Exception e) { Stove.Warn(e); }
        }
    }

    [HarmonyPatch(typeof(TileEntity), "OnUnload")]
    public static class StoveUnloaded
    {
        static void Postfix(TileEntity __instance)
        {
            try { Stove.Forget(__instance as TileEntityWorkstation); }
            catch (Exception e) { Stove.Warn(e); }
        }
    }

    [HarmonyPatch(typeof(TileEntityWorkstation), "UpdateTick")]
    public static class StoveTick
    {
        static void Prefix(TileEntityWorkstation __instance, World __0, out StovePower __state)
        {
            __state = null;
            try
            {
                if (__0 == null || !Stove.Is(__0.GetBlock(__instance.ToWorldPos()).Block)) return;
                __state = Stove.For(__0, __instance);
                // A powered stove has no fire to light: it is on exactly while it is cooking
                __instance.IsBurning = __instance.IsCrafting;
            }
            catch (Exception e) { Stove.Warn(e); }
        }

        static void Postfix(World __0, StovePower __state)
        {
            try { if (__state != null) __state.UpdateTick(__0); }
            catch (Exception e) { Stove.Warn(e); }
        }
    }

    // ---- No power, no cooking

    // While the window is closed
    [HarmonyPatch(typeof(TileEntityWorkstation), "HandleRecipeQueue")]
    public static class QueueNeedsPower
    {
        static bool Prefix(TileEntityWorkstation __instance) { return Stove.CanRun(__instance); }
    }

    // Without power it isn't cooking, so no glow, sound or heat
    [HarmonyPatch(typeof(TileEntityWorkstation), "get_IsCrafting")]
    public static class NotCookingWithoutPower
    {
        static void Postfix(TileEntityWorkstation __instance, ref bool __result) { if (__result && !Stove.CanRun(__instance)) __result = false; }
    }

    // While the window is open. This is how the game itself pauses a campfire that runs out of wood
    [HarmonyPatch(typeof(XUiC_WorkstationWindowGroup), "Update")]
    public static class WindowNeedsPower
    {
        static void Postfix(XUiC_WorkstationWindowGroup __instance)
        {
            if (__instance.craftingQueue == null || __instance.WorkstationData == null) return;
            if (!Stove.CanRun(__instance.WorkstationData.TileEntity) && __instance.craftingQueue.IsCrafting()) __instance.craftingQueue.HaltCrafting();
        }
    }

    [HarmonyPatch(typeof(XUiC_WorkstationWindowGroup), "CraftingRequirementsValid")]
    public static class CantStartWithoutPower
    {
        static void Postfix(XUiC_WorkstationWindowGroup __instance, ref bool __result)
        {
            if (__result && __instance.WorkstationData != null && !Stove.CanRun(__instance.WorkstationData.TileEntity)) __result = false;
        }
    }

    [HarmonyPatch(typeof(XUiC_WorkstationWindowGroup), "CraftingRequirementsInvalidMessage")]
    public static class SayWhy
    {
        static void Postfix(XUiC_WorkstationWindowGroup __instance, ref string __result)
        {
            if (string.IsNullOrEmpty(__result) && __instance.WorkstationData != null && !Stove.CanRun(__instance.WorkstationData.TileEntity)) __result = Stove.Message();
        }
    }

    // Shown under "Press E" when you look at the stove
    [HarmonyPatch(typeof(BlockWorkstation), "GetActivationText")]
    public static class LookAtStove
    {
        static void Postfix(BlockWorkstation __instance, WorldBase __0, Vector3i __2, ref string __result)
        {
            if (!string.IsNullOrEmpty(__result) && !Stove.CanRun(__0, __2, __instance)) __result += "\n" + Stove.Message();
        }
    }
}
