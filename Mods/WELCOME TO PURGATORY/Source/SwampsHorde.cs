// The Infernal Dog horde. It comes by itself like the game's own dog horde, see Config/gamestages.xml.
// The console command "infernalhorde" calls one right now, to try it out.
using System.Collections.Generic;
using HarmonyLib;

namespace SwampsBiome
{
    public class ConsoleCmdInfernalHorde : ConsoleCmdAbstract
    {
        public const int Stage = 39;        // the stage of WanderingHorde in gamestages.xml that is an Infernal Dog horde
        public static bool Forced;

        public override string[] getCommands() { return new[] { "infernalhorde", "ihorde" }; }
        public override string getDescription() { return "Spawns a wandering horde of Infernal Dogs near a player"; }

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            World world = GameManager.Instance.World;
            if (world == null || world.aiDirector == null) return;
            AIDirectorWanderingHordeComponent hordes = world.aiDirector.GetComponent<AIDirectorWanderingHordeComponent>();
            ulong next = hordes.HordeNextTime;
            bool comes = false;
            Forced = true;
            try
            {
                // The game often skips a horde when it finds no good place to start, or by chance for a single player
                for (int i = 0; i < 12 && !comes; i++)
                {
                    hordes.StartSpawning(AIWanderingHordeSpawner.SpawnType.Horde);
                    comes = hordes.HasAnySpawns;
                }
            }
            finally { Forced = false; }
            hordes.HordeNextTime = next;    // the normal hordes keep their schedule
            SingletonMonoBehaviour<SdtdConsole>.Instance.Output(comes ? "Infernal Dogs are coming" : "No place to start from here. Go outside, away from water, and try again");
        }
    }

    [HarmonyPatch(typeof(AIDirectorGameStagePartySpawner), "SetPartyLevel")]
    public static class InfernalHordeStage
    {
        public static void Prefix(ref int _partyLevel)
        {
            if (ConsoleCmdInfernalHorde.Forced) _partyLevel = ConsoleCmdInfernalHorde.Stage;
        }
    }

    // A bug in the game itself: porta-potties and manhole hatches count as doors but have no damaged look. When one of them is
    // down to its last hit point, the path finding crashes on it, and after that no zombie or animal finds its way any more
    [HarmonyPatch(typeof(BlockShapeModelEntity), "IsObstructionForDamageState")]
    public static class DoorWithoutDamage
    {
        public static bool Prefix(BlockShapeModelEntity __instance, ref bool __result)
        {
            if (__instance.damageStates != null) return true;
            __result = true;   // still in the way, like every door without damage
            return false;
        }
    }
}
