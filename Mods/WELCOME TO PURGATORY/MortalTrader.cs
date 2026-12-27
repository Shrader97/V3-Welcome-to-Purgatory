using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

public class MortalTrader : IModApi
{
    const ulong DayTicks = 24000UL; // one in-game day
    const float CorpseDelay = 0f;

    class Pending
    {
        public int EntityId;      // 0 when loaded from file
        public int ClassId;
        public Vector3 Pos;
        public Vector3 Rot;
        public ulong DueWorldTime;
        public float CorpseDue;
        public bool CorpseGone;
        public bool HasKiller;
        public Vector3 KillerPos;
        public float MoveDue;
        public bool BagMoved;
    }

    static readonly List<Pending> pending = new List<Pending>();
    static readonly Dictionary<int, int> lastAttacker = new Dictionary<int, int>(); // trader id -> attacker id
    static string saveFile;

    static string SaveFilePath()
    {
        string dir = System.IO.Path.GetDirectoryName(typeof(MortalTrader).Assembly.Location);
        string name = "";
        try { name = GamePrefs.GetString(EnumGamePrefs.GameName); } catch (Exception) { }
        foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return System.IO.Path.Combine(dir, "pending_" + name + ".txt");
    }

    static void SavePending()
    {
        try
        {
            List<string> lines = new List<string>();
            foreach (Pending p in pending)
            {
                lines.Add(string.Join(" ", new string[] {
                    p.ClassId.ToString(),
                    p.Pos.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                    p.Pos.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                    p.Pos.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                    p.Rot.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                    p.Rot.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                    p.Rot.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                    p.DueWorldTime.ToString() }));
            }
            System.IO.File.WriteAllLines(saveFile, lines.ToArray());
        }
        catch (Exception ex) { Log.Warning("[MortalTrader] save: " + ex.Message); }
    }

    static void OnGameStartDone(ref ModEvents.SGameStartDoneData _data)
    {
        try
        {
            pending.Clear();
            lastAttacker.Clear();
            saveFile = SaveFilePath();
            if (!System.IO.File.Exists(saveFile)) return;
            foreach (string line in System.IO.File.ReadAllLines(saveFile))
            {
                string[] a = line.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (a.Length < 8) continue;
                System.Globalization.CultureInfo ci = System.Globalization.CultureInfo.InvariantCulture;
                Pending p = new Pending();
                p.ClassId = int.Parse(a[0]);
                p.Pos = new Vector3(float.Parse(a[1], ci), float.Parse(a[2], ci), float.Parse(a[3], ci));
                p.Rot = new Vector3(float.Parse(a[4], ci), float.Parse(a[5], ci), float.Parse(a[6], ci));
                p.DueWorldTime = ulong.Parse(a[7]);
                p.CorpseGone = true;
                p.BagMoved = true;
                pending.RemoveAll(delegate(Pending q) { return SameSpot(q.Pos, p.Pos); });
                pending.Add(p);
            }
            Log.Out("[MortalTrader] " + pending.Count + " trader(s) still gone from the last session");
        }
        catch (Exception ex) { Log.Warning("[MortalTrader] load: " + ex.Message); }
    }

    public void InitMod(Mod _modInstance)
    {
        Harmony h = new Harmony("MortalTrader");
        BindingFlags f = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        BindingFlags s = BindingFlags.Static | BindingFlags.NonPublic;
        Type me = typeof(MortalTrader);

        MethodInfo m;
        m = typeof(EntityTrader).GetMethod("CanDamageEntity", f);
        if (m != null) h.Patch(m, null, new HarmonyMethod(me.GetMethod("CanDamagePost", s)));
        m = typeof(EntityTrader).GetMethod("DamageEntity", f);
        if (m != null) h.Patch(m, new HarmonyMethod(me.GetMethod("TraderIdOff", s)), new HarmonyMethod(me.GetMethod("TraderIdOn", s)));
        if (m != null) h.Patch(m, null, new HarmonyMethod(me.GetMethod("BleedPost", s)));
        m = typeof(EntityTrader).GetMethod("DamageEntity", f);
        if (m != null) h.Patch(m, new HarmonyMethod(me.GetMethod("HeadshotPre", s)));
        m = typeof(EntityTrader).GetMethod("AwardKill", f);
        if (m != null) h.Patch(m, new HarmonyMethod(me.GetMethod("TraderIdOff", s)), new HarmonyMethod(me.GetMethod("TraderIdOn", s)));
        m = typeof(EntityTrader).GetMethod("PostInit", f);
        if (m != null) h.Patch(m, null, new HarmonyMethod(me.GetMethod("PostInitPost", s)));
        m = typeof(EntityAlive).GetMethod("OnEntityDeath", f);
        if (m != null) h.Patch(m, null, new HarmonyMethod(me.GetMethod("DeathPost", s)));

        m = typeof(BlockSpawnEntity).GetMethod("UpdateTick", f);
        if (m != null) h.Patch(m, new HarmonyMethod(me.GetMethod("SpawnBlockPre", s)));
        else Log.Warning("[MortalTrader] spawn block not found, traders may return early");

        m = typeof(EntityBuffs).GetMethod("HasImmunity", f);
        if (m != null) h.Patch(m, null, new HarmonyMethod(me.GetMethod("ImmunityPost", s)));
        else Log.Warning("[MortalTrader] immunity check not found, traders may not bleed");

        m = typeof(EAIApproachAndAttackTarget).GetMethod("CanExecute", f);
        if (m != null) h.Patch(m, new HarmonyMethod(me.GetMethod("AttackTraderPre", s)));
        else Log.Warning("[MortalTrader] attack AI not found, some enemies may ignore traders");

        m = typeof(ItemActionUseOther).GetMethod("ExecuteAction", f);
        if (m != null) h.Patch(m, new HarmonyMethod(me.GetMethod("HealPre", s)));
        else Log.Warning("[MortalTrader] use-on-other action not found, traders can't be healed");

        ModEvents.GameStartDone.RegisterHandler(OnGameStartDone);
        ModEvents.GameUpdate.RegisterHandler(OnGameUpdate);
        Log.Out("[MortalTrader] loaded (test build 8)");
    }

    // The game hard-codes: traders cannot be damaged.
    static void CanDamagePost(ref bool __result)
    {
        __result = true;
    }

    // The game returns early from DamageEntity/AwardKill when TraderID > 0, so hide it for the call.
    static void TraderIdOff(EntityTrader __instance, out int __state)
    {
        __state = 0;
        object info = Traverse.Create(__instance).Property("NPCInfo").GetValue();
        if (info == null) return;
        Traverse t = Traverse.Create(info).Field("TraderID");
        __state = t.GetValue<int>();
        t.SetValue(0);
    }

    static void TraderIdOn(EntityTrader __instance, int __state)
    {
        object info = Traverse.Create(__instance).Property("NPCInfo").GetValue();
        if (info == null) return;
        Traverse.Create(info).Field("TraderID").SetValue(__state);
    }

    // A hit from a knife or machete makes the trader bleed.
    static void BleedPost(EntityTrader __instance, DamageSource __0)
    {
        try
        {
            if (__0 != null)
            {
                EntityAlive a = GameManager.Instance.World.GetEntity(__0.getEntityId()) as EntityAlive;
                string item = a != null && a.inventory.holdingItem != null ? a.inventory.holdingItem.GetItemName() : "none";
                Log.Out("[MortalTrader] hit: item=" + item + " source=" + __0.GetSource() + " type=" + __0.damageType);
            }
            // Skip internal damage (such as the bleed itself), or it would keep renewing the bleed.
            if (__0 == null || __0.GetSource() != EnumDamageSource.External) return;
            World world = GameManager.Instance.World;
            if (world == null) return;
            EntityAlive attacker = world.GetEntity(__0.getEntityId()) as EntityAlive;
            if (attacker == null) return;
            lastAttacker[__instance.entityId] = attacker.entityId;
            if (__instance.IsDead()) return;
            ItemClass held = attacker.inventory.holdingItem;
            if (held == null || held.GetItemName().IndexOf("WpnBlade", StringComparison.Ordinal) < 0) return;
            EntityBuffs.BuffStatus status = __instance.Buffs.AddBuff("buffInjuryBleeding", attacker.entityId);
            Log.Out("[MortalTrader] blade hit, bleed result=" + status + " health=" + __instance.Health);
        }
        catch (Exception ex) { Log.Warning("[MortalTrader] bleed: " + ex.Message); }
    }

    static bool SameSpot(Vector3 a, Vector3 b)
    {
        return Vector3.Distance(a, b) < 5f;
    }

    // The trader's spawn block makes a new one when its spot is empty. Hold that off while he is gone.
    static bool SpawnBlockPre(BlockSpawnEntity __instance, WorldBase _world, Vector3i _blockPos, ref bool __result)
    {
        foreach (Pending p in pending)
        {
            if (!SameSpot(p.Pos, _blockPos.ToVector3())) continue;
            // Keep the block ticking so it still works afterwards.
            _world.GetWBT().AddScheduledBlockUpdate(_blockPos, __instance.blockID, 320UL);
            __result = false;
            return false;
        }
        return true;
    }

    static bool TraderAlreadyThere(World world, Vector3 pos)
    {
        foreach (Entity en in world.Entities.list)
        {
            EntityTrader t = en as EntityTrader;
            if (t != null && !t.IsDead() && SameSpot(t.position, pos)) return true;
        }
        return false;
    }

    // Traders shrug off debuffs. Let bleeding through, and nothing else.
    static void ImmunityPost(EntityBuffs __instance, BuffClass __0, ref bool __result)
    {
        if (__instance.parent is EntityTrader && !__instance.parent.IsDead() && __0.Name.Equals("buffInjuryBleeding", StringComparison.OrdinalIgnoreCase))
            __result = false;
    }

    const float AggroRange = 20f;
    static float nextAggro;

    // Zombies and hostile animals with nothing else to attack go for a nearby trader.
    static void AggroTraders(World world)
    {
        List<EntityTrader> traders = new List<EntityTrader>();
        foreach (Entity en in world.Entities.list)
        {
            EntityTrader t = en as EntityTrader;
            if (t != null && !t.IsDead()) traders.Add(t);
        }
        if (traders.Count == 0) return;
        foreach (Entity en in world.Entities.list)
        {
            EntityEnemy foe = en as EntityEnemy;
            if (foe == null || foe.IsDead() || foe.isEntityRemote || foe.GetAttackTarget() != null) continue;
            foreach (EntityTrader t in traders)
            {
                if (Vector3.Distance(foe.position, t.position) > AggroRange) continue;
                foe.SetAttackTarget(t, 600);
                break;
            }
        }
    }

    // Some enemies only attack listed kinds of target. Add traders to the list when one is targeted.
    static void AttackTraderPre(EAIApproachAndAttackTarget __instance)
    {
        try
        {
            if (!(__instance.theEntity is EntityEnemy) || !(__instance.theEntity.GetAttackTarget() is EntityTrader)) return;
            System.Collections.IList list = Traverse.Create(__instance).Field("targetClasses").GetValue() as System.Collections.IList;
            if (list == null) return;
            foreach (object item in list)
            {
                Type known = Traverse.Create(item).Field("type").GetValue() as Type;
                if (known != null && known.IsAssignableFrom(typeof(EntityTrader))) return;
            }
            object entry = Activator.CreateInstance(list.GetType().GetGenericArguments()[0]);
            entry.GetType().GetField("type", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(entry, typeof(EntityTrader));
            list.Add(entry);
        }
        catch (Exception ex) { Log.Warning("[MortalTrader] attack AI: " + ex.Message); }
    }

    static float nextHeal;

    // Right-click with a bandage or first aid kit while facing a trader to heal him.
    static bool HealPre(ItemActionData __0, bool __1)
    {
        try
        {
            if (!__1 || __0 == null) return true; // act when the button is let go
            EntityAlive user = __0.invData.holdingEntity;
            World world = GameManager.Instance.World;
            if (world == null || !(user is EntityPlayer)) return true;
            string item = user.inventory.holdingItem.GetItemName();
            int percent; // of his full health
            if (item.Contains("FirstAidKit")) percent = 50;
            else if (item.Contains("FirstAidBandage")) percent = 25;
            else if (item.Contains("Bandage")) percent = 10;
            else return true;

            EntityTrader target = null;
            Vector3 look = user.GetLookRay().direction;
            foreach (Entity en in world.Entities.list)
            {
                EntityTrader t = en as EntityTrader;
                if (t == null || t.IsDead()) continue;
                if (Vector3.Distance(user.position, t.position) > 3.5f) continue;
                Vector3 toChest = t.position + new Vector3(0f, 1.2f, 0f) - user.getHeadPosition();
                if (Vector3.Angle(look, toChest) < 35f) { target = t; break; }
            }
            if (target == null) return true;

            bool bleeding = target.Buffs.HasBuff("buffInjuryBleeding");
            if (!bleeding && target.Health >= target.GetMaxHealth())
            {
                Log.Out("[MortalTrader] trader is already at full health");
                return false;
            }
            if (Time.time < nextHeal) return false;
            nextHeal = Time.time + 1f;
            if (bleeding) target.Buffs.RemoveBuff("buffInjuryBleeding");
            int amount = target.GetMaxHealth() * percent / 100;
            target.AddHealth(Math.Min(amount, Math.Max(0, target.GetMaxHealth() - target.Health)));
            user.inventory.DecHoldingItem(1);
            Log.Out("[MortalTrader] healed trader with " + item + ", health=" + target.Health + "/" + target.GetMaxHealth());
            return false;
        }
        catch (Exception ex)
        {
            Log.Warning("[MortalTrader] heal: " + ex.Message);
            return true;
        }
    }

    const int HeadshotMultiplier = 3;

    // A player's gun or bow shot to the head does extra damage.
    static void HeadshotPre(EntityTrader __instance, DamageSource __0, ref int __1)
    {
        try
        {
            if (__0 == null || __0.GetSource() != EnumDamageSource.External) return;
            EntityPlayer shooter = GameManager.Instance.World.GetEntity(__0.getEntityId()) as EntityPlayer;
            if (shooter == null || shooter.inventory.holdingItem == null) return;
            if (!shooter.inventory.holdingItem.GetItemName().StartsWith("gun", StringComparison.Ordinal)) return;
            if ((__0.GetEntityDamageBodyPart(__instance) & EnumBodyPartHit.Head) == 0) return;
            int before = __1;
            __1 = before * HeadshotMultiplier;
            Log.Out("[MortalTrader] headshot, damage " + before + " -> " + __1);
        }
        catch (Exception ex) { Log.Warning("[MortalTrader] headshot: " + ex.Message); }
    }

    // PostInit turns on god mode for every trader.
    static void PostInitPost(EntityTrader __instance)
    {
        __instance.IsGodMode.Value = false;
    }

    static void DeathPost(EntityAlive __instance)
    {
        EntityTrader t = __instance as EntityTrader;
        if (t == null) return;
        World world = GameManager.Instance.World;
        if (world == null) return;
        foreach (Pending q in pending)
            if (q.EntityId == t.entityId) return;
        if (saveFile == null) saveFile = SaveFilePath();
        Pending n = new Pending();
        n.EntityId = t.entityId;
        n.ClassId = t.entityClass;
        n.Pos = t.position;
        n.Rot = t.rotation;
        n.DueWorldTime = world.worldTime + DayTicks;
        n.CorpseDue = Time.time + CorpseDelay;
        EntityAlive killer = t.entityThatKilledMe;
        int attackerId;
        // Bleeding out may leave no killer, so fall back to whoever hit him last.
        if (killer == null && lastAttacker.TryGetValue(t.entityId, out attackerId))
            killer = world.GetEntity(attackerId) as EntityAlive;
        lastAttacker.Remove(t.entityId);
        if (killer is EntityPlayer) // only move the bag for a player, not a zombie
        {
            n.HasKiller = true;
            n.KillerPos = killer.position;
        }
        n.MoveDue = Time.time + 1.0f;
        pending.RemoveAll(delegate(Pending q) { return SameSpot(q.Pos, n.Pos); });
        pending.Add(n);
        SavePending();
        Log.Out("[MortalTrader] trader died at world time " + world.worldTime + ", due back at " + n.DueWorldTime);
    }

    static void OnGameUpdate(ref ModEvents.SGameUpdateData _data)
    {
        try
        {
            World world = GameManager.Instance.World;
            if (world == null) return;
            if (Time.time >= nextAggro)
            {
                nextAggro = Time.time + 1f;
                AggroTraders(world);
            }
            if (pending.Count == 0) return;
            bool changed = false;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                Pending p = pending[i];
                if (!p.BagMoved && p.HasKiller && Time.time >= p.MoveDue)
                {
                    p.BagMoved = true;
                    MoveBag(world, p);
                }
                if (!p.CorpseGone && Time.time >= p.CorpseDue)
                {
                    p.CorpseGone = true;
                    Entity corpse = world.GetEntity(p.EntityId);
                    if (corpse != null) corpse.MarkToUnload();
                }
                if (world.worldTime < p.DueWorldTime) continue;
                Entity old = p.EntityId != 0 ? world.GetEntity(p.EntityId) : null;
                if (old != null) old.MarkToUnload();
                pending.RemoveAt(i);
                changed = true;
                if (TraderAlreadyThere(world, p.Pos)) continue;
                Entity e = EntityFactory.CreateEntity(p.ClassId, p.Pos + new Vector3(0f, 0.1f, 0f), p.Rot);
                if (e != null)
                {
                    e.SetSpawnerSource((EnumSpawnerSource)2); // same as the spawn block uses
                    world.SpawnEntityInWorld(e);
                    Log.Out("[MortalTrader] trader is back at world time " + world.worldTime);
                }
            }
            if (changed) SavePending();
        }
        catch (Exception ex)
        {
            Log.Error("[MortalTrader] " + ex);
        }
    }

    // The bag drops where he died (behind the counter). Move it to where the killer stood.
    static void MoveBag(World world, Pending p)
    {
        Entity best = null;
        float bestDist = 6f;
        foreach (Entity en in world.Entities.list)
        {
            EntityLootContainer bag = en as EntityLootContainer;
            if (bag == null) continue;
            float d = Vector3.Distance(en.position, p.Pos);
            if (d < bestDist) { bestDist = d; best = en; }
        }
        if (best == null) { Log.Warning("[MortalTrader] no loot bag found to move"); return; }
        best.SetPosition(p.KillerPos + new Vector3(0f, 0.6f, 0f), true);
        Log.Out("[MortalTrader] moved loot bag to killer");
    }
}
