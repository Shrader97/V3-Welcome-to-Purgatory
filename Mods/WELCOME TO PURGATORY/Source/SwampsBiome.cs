// The Swamps and the Plains: puts Purgatory's extra biomes into randomly generated worlds.
//
// The biomes themselves are plain XML (biomes.xml, spawning.xml, entitygroups.xml). The world generator however only knows
// five biomes, so this takes part of every large wasteland area and paints it as swamp, then digs shallow ponds in it.
// The Plains (from Alpha 16) are taken from the desert in the same way, but without ponds.
// The generator tells biomes apart by the green part of their map colour. The swamp colour has the same green value as
// the wasteland, so roads, towns and POIs are still planned there, using the wasteland's (hardest) POIs. The plains
// have the green value of the desert.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using WorldGenerationEngineFinal;

namespace SwampsBiome
{
    public class Init : IModApi
    {
        public void InitMod(Mod _modInstance)
        {
            SwampModels.LeafMaterial = "#@modfolder(" + _modInstance.Name + "):Resources/plants001.unity3d?Grape_leaves_Color.mat";
            SwampAnimal.DonorPrefab = "#@modfolder(" + _modInstance.Name + "):Resources/Devildog.unity3d?Infernal_Dog.prefab";
            GroundTexture.Folder = _modInstance.Path + "/Resources/";
            Harmony harmony = new Harmony("local.swampsbiome");
            int ok = 0, bad = 0;
            foreach (Type t in Assembly.GetExecutingAssembly().GetTypes())
            {
                if (t.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try { harmony.CreateClassProcessor(t).Patch(); ok++; }
                catch (Exception e) { bad++; Log.Warning("[SwampsBiome] " + t.Name + " could not start: " + e); }
            }
            Log.Out("[SwampsBiome] 1.29 ready, " + ok + " started, " + bad + " failed");
        }
    }

    public static class Settings
    {
        public const string BiomeName = "swamps";
        public const float PondChance = 0.75f;        // chance of a pond in each free 64 x 64 m of swamp

        // Must match biomemapcolor in biomes.xml (#4FA82D). Green has to stay 168, see the top of this file
        public static readonly Color32 MapColor = new Color32(79, 168, 45, 255);

        // The settings come after the game's own five biomes, in this order. The game's defaults are 24 for the wasteland
        // and 22 for the desert, so each new biome starts out equal to the one that it is taken from
        public static readonly ExtraBiome[] Biomes =
        {
            new ExtraBiome { Name = BiomeName, UiName = "xuiSwamps", From = BiomeType.wasteland, FromColor = WorldBuilderConstants.wastelandCol, Color = MapColor, Default = 12, DefaultFrom = 12 },
            // Must match biomemapcolor in biomes.xml (#78E43C). Green has to stay 228
            new ExtraBiome { Name = "plains", UiName = "xuiPlainsBiome", From = BiomeType.desert, FromColor = WorldBuilderConstants.desertCol, Color = new Color32(120, 228, 60, 255), Default = 11, DefaultFrom = 11 }
        };
        public const int FirstUiIndex = 5;

        public static ExtraBiome FromUi(int index)
        {
            index -= FirstUiIndex;
            return index >= 0 && index < Biomes.Length ? Biomes[index] : null;
        }

        public static bool IsSwamp(Color32 c) { return c.r == MapColor.r && c.g == MapColor.g && c.b == MapColor.b; }
    }

    public class ExtraBiome
    {
        public string Name, UiName;      // the biome in biomes.xml, and its setting in Localization.csv
        public BiomeType From;           // the game biome that it is taken from
        public Color32 FromColor, Color;
        public int Default, DefaultFrom; // default settings of this biome and of the one that it is taken from
    }

    [HarmonyPatch(typeof(WorldBuilder), "GenerateTerrain")]
    public static class PaintSwamps
    {
        public static void Postfix(WorldBuilder __instance)
        {
            for (int n = 0; n < Settings.Biomes.Length; n++)
            {
                ExtraBiome biome = Settings.Biomes[n];
                try
                {
                    Color32 from = biome.FromColor;
                    Color32[] map = __instance.biomeDest;
                    bool[] area = new bool[map.Length];
                    for (int i = 0; i < map.Length; i++)
                        area[i] = map[i].r == from.r && map[i].g == from.g && map[i].b == from.b;

                    int count = 0;
                    bool[] part = Shapes.TakePart(area, __instance.BiomeSize, __instance.Seed + n * 7907, BiomeWeights.Share(__instance, n));
                    for (int i = 0; i < map.Length; i++)
                        if (part[i]) { map[i] = biome.Color; count++; }
                    Log.Out("[SwampsBiome] " + (count * 100f / map.Length).ToString("0.0") + "% of the world is " + biome.Name
                        + (count == 0 ? " (turned off, or the world has no large " + biome.From + " area)" : ""));
                }
                catch (Exception e) { Log.Error("[SwampsBiome] Painting " + biome.Name + " failed: " + e); }
            }
            try { FlatPlains.ClearTiles(__instance); }
            catch (Exception e) { Log.Error("[SwampsBiome] Terrain types of the plains failed: " + e); }
        }
    }

    // The game puts mountains in the desert, and the plains are a part of it: make them flat. Runs right after the generator
    // has put the mountains, hills and lakes into the height map, and before it places POIs and roads
    [HarmonyPatch(typeof(WorldBuilder), "GenerateTerrainLast")]
    public static class FlatPlains
    {
        const int Cell = 8;

        public static void Postfix(WorldBuilder __instance)
        {
            try { Flatten(__instance); }
            catch (Exception e) { Log.Error("[SwampsBiome] Flattening the plains failed: " + e); }
        }

        static void Flatten(WorldBuilder wb)
        {
            int n = wb.BiomeSize, size = wb.WorldSize, count = 0;
            Color32 color = Settings.Biomes[1].Color;
            bool[] plains = new bool[n * n], wet = new bool[n * n];
            for (int i = 0; i < plains.Length; i++)
            {
                Color32 c = wb.biomeDest[i];
                plains[i] = c.r == color.r && c.g == color.g && c.b == color.b;
                if (plains[i]) count++;
            }
            if (count == 0) return;
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            NativeArray<float> map = wb.data.HeightMap, water = wb.data.waterDest;
            float[] average = new float[n * n];
            for (int y = 0; y < n * Cell; y++)
            for (int x = 0; x < n * Cell; x++)
            {
                int at = x + y * size, cell = x / Cell + y / Cell * n;
                average[cell] += map[at] / (Cell * Cell);
                if (water[at] > 0f) wet[cell] = true;
            }
            float[] weight, target, detail;
            Shapes.Flatten(average, plains, wet, n, out weight, out target, out detail);
            float before = 0f, after = 0f;
            for (int y = 0; y < n * Cell; y++)
            for (int x = 0; x < n * Cell; x++)
            {
                int cell = x / Cell + y / Cell * n;
                if (weight[cell] <= 0f) continue;
                int at = x + y * size;
                float w = Between(weight, x, y, n), old = map[at];
                float now = Between(target, x, y, n) + (old - Between(average, x, y, n)) * Between(detail, x, y, n);
                now = old + (now - old) * w;
                if (water[at] > 0f) now = old;
                map[at] = now;
                if (!plains[cell]) continue;
                before = Math.Max(before, old);
                after = Math.Max(after, now);
            }
            Log.Out("[SwampsBiome] Plains flattened in " + watch.ElapsedMilliseconds + " ms, highest point " + before.ToString("0") + " -> " + after.ToString("0") + " m");
        }

        // Value of a map with one point per 8 x 8 m at any place in between
        static float Between(float[] map, int x, int y, int n)
        {
            float fx = Math.Max(0f, Math.Min(n - 1.001f, (x + 0.5f) / Cell - 0.5f)), fy = Math.Max(0f, Math.Min(n - 1.001f, (y + 0.5f) / Cell - 0.5f));
            int x0 = (int)fx, y0 = (int)fy, at = x0 + y0 * n;
            fx -= x0;
            fy -= y0;
            return (map[at] * (1f - fx) + map[at + 1] * fx) * (1f - fy) + (map[at + n] * (1f - fx) + map[at + n + 1] * fx) * fy;
        }

        // The generator keeps POIs away from squares of 256 x 256 m with a mountain. In the plains there is none any more
        public static void ClearTiles(WorldBuilder wb)
        {
            const int part = 256 / Cell;
            Color32 color = Settings.Biomes[1].Color;
            for (int ty = 0; ty < wb.terrainTypeMap.width; ty++)
            for (int tx = 0; tx < wb.terrainTypeMap.width; tx++)
            {
                if (wb.terrainTypeMap.Get(tx, ty) != TerrainType.mountains) continue;
                int own = 0;
                for (int y = 0; y < part; y++)
                for (int x = 0; x < part; x++)
                {
                    Color32 c = wb.biomeDest[tx * part + x + (ty * part + y) * wb.BiomeSize];
                    if (c.r == color.r && c.g == color.g && c.b == color.b) own++;
                }
                if (own == part * part) wb.terrainTypeMap.Set(tx, ty, TerrainType.plains);
            }
        }
    }

    // Last step of the generator, so the ponds can keep away from roads, towns and POIs
    [HarmonyPatch(typeof(WorldBuilder), "FinalizeWater", new Type[0])]
    public static class DigPonds
    {
        public static void Postfix(WorldBuilder __instance)
        {
            try { Dig(__instance); }
            catch (Exception e) { Log.Error("[SwampsBiome] Digging ponds failed: " + e); }
        }

        static void Dig(WorldBuilder wb)
        {
            const int cell = Shapes.Cell;
            int size = wb.WorldSize, ponds = 0;
            System.Random rnd = new System.Random(wb.Seed + 7919);
            float[] ground = new float[cell * cell];
            for (int y0 = 0; y0 + cell <= size; y0 += cell)
            for (int x0 = 0; x0 + cell <= size; x0 += cell)
            {
                if (rnd.NextDouble() >= Settings.PondChance || !IsFree(wb, x0, y0)) continue;
                for (int i = 0; i < ground.Length; i++)
                    ground[i] = wb.data.HeightMap[x0 + i % cell + (y0 + i / cell) * size];
                bool[] wet;
                int level = Shapes.DigPond(ground, rnd, out wet);
                if (level <= 0) continue;
                for (int i = 0; i < ground.Length; i++)
                {
                    int at = x0 + i % cell + (y0 + i / cell) * size;
                    wb.data.HeightMap[at] = ground[i];
                    if (wet[i]) wb.data.waterDest[at] = level;
                }
                ponds++;
            }
            Log.Out("[SwampsBiome] " + ponds + " ponds");
        }

        static bool IsFree(WorldBuilder wb, int x0, int y0)
        {
            const int cell = Shapes.Cell;
            int size = wb.WorldSize;
            for (int y = y0; y < y0 + cell; y += 8)
            for (int x = x0; x < x0 + cell; x += 8)
            {
                if (!Settings.IsSwamp(wb.biomeDest[x / 8 + y / 8 * wb.BiomeSize])) return false;
                StreetTile st = wb.GetStreetTileWorld(x, y);
                if (st != null && (st.Used || st.Township != null)) return false;
            }
            for (int y = y0; y < y0 + cell; y++)
            for (int x = x0; x < x0 + cell; x++)
            {
                int at = x + y * size;
                if (wb.roadDest[at].a > 0 || wb.data.waterDest[at] > 0f) return false;
            }
            return true;
        }
    }

    // Swamps are carved out of the wasteland and plains out of the desert, so the generator is asked for both together
    // and this remembers how much of that has to be swamp or plains
    [HarmonyPatch(typeof(WorldBuilder), "SetBiomeWeight")]
    public static class BiomeWeights
    {
        const float DefaultShare = 0.5f;   // used when a world is made without the biome settings
        static readonly ConditionalWeakTable<WorldBuilder, float[]> shares = new ConditionalWeakTable<WorldBuilder, float[]>();

        static float[] Shares(WorldBuilder wb)
        {
            return shares.GetValue(wb, w =>
            {
                float[] all = new float[Settings.Biomes.Length];
                for (int i = 0; i < all.Length; i++) all[i] = DefaultShare;
                return all;
            });
        }

        public static float Share(WorldBuilder wb, int biome) { return Shares(wb)[biome]; }

        public static void Prefix(WorldBuilder __instance, BiomeType _type, ref int _weight)
        {
            XUiC_WorldGenerationWindow window = XUiC_WorldGenerationWindow.Instance;
            if (window == null || window.biomeBoxes == null) return;
            for (int n = 0; n < Settings.Biomes.Length; n++)
            {
                if (_type != Settings.Biomes[n].From || window.biomeBoxes.Length <= Settings.FirstUiIndex + n) continue;
                int own = window.biomeBoxes[Settings.FirstUiIndex + n].Value, total = _weight + own;
                Shares(__instance)[n] = total > 0 ? own / (float)total : 0f;
                _weight = total;
                return;
            }
        }
    }

    // The Swamps and Plains lines in the advanced world generation. The lines themselves come from Config/XUi_Menu/windows.xml
    [HarmonyPatch(typeof(XUiC_WorldGenerationWindow.XUiC_RwgBiome), "BiomeName", MethodType.Getter)]
    public static class SettingName
    {
        public static void Postfix(XUiC_WorldGenerationWindow.XUiC_RwgBiome __instance, ref string __result)
        {
            ExtraBiome biome = Settings.FromUi(__instance.BiomeIdx);
            if (biome != null) __result = biome.UiName;
        }
    }

    [HarmonyPatch(typeof(XUiC_WorldGenerationWindow.XUiC_RwgBiome), "BiomeColor", MethodType.Getter)]
    public static class SettingColor
    {
        public static void Postfix(XUiC_WorldGenerationWindow.XUiC_RwgBiome __instance, ref Color __result)
        {
            ExtraBiome biome = Settings.FromUi(__instance.BiomeIdx);
            if (biome == null) return;
            Color c = biome.Color;
            __result = new Color(c.r * 0.7f, c.g * 0.7f, c.b * 0.7f, 1f);
        }
    }

    [HarmonyPatch(typeof(XUiC_WorldGenerationWindow.XUiC_RwgBiome), "BiomeIdx", MethodType.Setter)]
    public static class SettingDefault
    {
        public static void Postfix(XUiC_WorldGenerationWindow.XUiC_RwgBiome __instance)
        {
            ExtraBiome biome = Settings.FromUi(__instance.BiomeIdx);
            if (biome == null) return;
            __instance.combo.Min = 0;   // 0 turns the biome off
            __instance.combo.Value = biome.Default;
            XUiC_WorldGenerationWindow window = __instance.GetParentByType<XUiC_WorldGenerationWindow>();
            if (window != null) window.biomeBoxes[(int)biome.From].combo.Value = biome.DefaultFrom;
        }
    }

    // The game only adds up its own five biomes when it shows the percentages
    [HarmonyPatch(typeof(XUiC_WorldGenerationWindow), "updateBiomePercentages")]
    public static class SettingPercentages
    {
        public static bool Prefix(XUiC_WorldGenerationWindow __instance)
        {
            XUiC_WorldGenerationWindow.XUiC_RwgBiome[] boxes = __instance.biomeBoxes;
            if (boxes == null || boxes.Length <= Settings.FirstUiIndex) return true;
            int[] weights = new int[boxes.Length];
            for (int i = 0; i < boxes.Length; i++) weights[i] = boxes[i].Value;
            int[] percent = Shapes.Percentages(weights);
            for (int i = 0; i < boxes.Length; i++)
            {
                boxes[i].SetLabel(percent[i] + "%");
                boxes[i].IsDirty = true;
            }
            return false;
        }
    }

    // When a world loads, the game writes a map of which ground belongs where, and only knows its own five biomes. Any
    // other biome gets no ground at all and turns black. The three free channels of that map are used here:
    // one for the swamp ground, one for the mud patches in it and one for the plains
    [HarmonyPatch]
    public static class SwampGround
    {
        const byte ForestId = 3;

        public static MethodBase TargetMethod()
        {
            MethodInfo init = AccessTools.Method(typeof(ChunkProviderGenerateWorldFromRaw), "Init");
            IteratorStateMachineAttribute steps = (IteratorStateMachineAttribute)Attribute.GetCustomAttribute(init, typeof(IteratorStateMachineAttribute));
            return AccessTools.Method(steps.StateMachineType, "MoveNext");
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);
            FieldInfo id = AccessTools.Field(typeof(BiomeDefinition), "m_Id");
            int choice = code.FindIndex(c => c.opcode == OpCodes.Ldfld && Equals(c.operand, id));
            if (choice < 1)
            {
                Log.Warning("[SwampsBiome] Ground choice not found, swamps and plains will be black");
                return code;
            }
            // First pixels[i] = value, then pixels2[i] = value2. The second one holds the free channels
            int first = code.FindIndex(choice, IsSetPixel), second = first < 0 ? -1 : code.FindIndex(first + 1, IsSetPixel);
            FieldInfo provider = AccessTools.Field(original.DeclaringType, "<>4__this");
            if (second < 0 || provider == null || !code[choice - 1].IsLdloc() || !code[second - 2].IsLdloc())
            {
                Log.Warning("[SwampsBiome] Ground map not found, swamps and plains use the forest ground");
                code.Insert(choice + 1, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(SwampGround), "ForestGround")));
                return code;
            }
            code.InsertRange(second, new[]
            {
                new CodeInstruction(code[choice - 1].opcode, code[choice - 1].operand),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, provider),
                new CodeInstruction(code[second - 2].opcode, code[second - 2].operand),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(SwampGround), "MarkSwamp"))
            });
            return code;
        }

        static bool IsSetPixel(CodeInstruction c)
        {
            MethodInfo m = c.operand as MethodInfo;
            return m != null && m.Name == "set_Item" && m.DeclaringType == typeof(NativeArray<Color32>);
        }

        static bool Is(int biome, byte id)
        {
            byte own;
            return BiomeDefinition.nameToId != null && BiomeDefinition.nameToId.TryGetValue(Settings.Biomes[biome].Name, out own) && id == own;
        }

        public static byte ForestGround(byte id) { return Is(0, id) || Is(1, id) ? ForestId : id; }

        public static Color32 MarkSwamp(Color32 pixel, BiomeDefinition biome, ChunkProviderGenerateWorldFromRaw provider, int index)
        {
            if (Is(1, biome.m_Id))
            {
                GroundTexture.UsePlains();
                pixel.a = 255;
                return pixel;
            }
            if (!Is(0, biome.m_Id)) return pixel;
            int width = provider.GetWorldSize().x / 8, x = index % width * 8, z = index / width * 8;
            pixel.b = (byte)(Shapes.Mud(x, z) * 255f);
            pixel.g = (byte)(255 - pixel.b);
            return pixel;
        }
    }

    // Puts the swamp's textures into ground slots 3 and 1. The game keeps second copies of its
    // desert stone and rock there, so its own rules are moved to the other copies in slots 20 and 19. The plains get slot 6,
    // the concrete ground of a few very old POIs (see OldConcrete), once a world with plains is loaded. Each file in Resources holds three DXT5 textures of
    // 2048 x 2048 with all mipmaps: colour + height, normal map (X in green, Y in alpha), smoothness (green) + occlusion (alpha)
    public static class GroundTexture
    {
        const int Size = 2048, Mips = 12, Bytes = 5592432;
        static readonly int[] targets = { 3, 1, 6 }, twins = { 20, 19, 16 };
        static readonly string[] files = { "SwampGround.dat", "SwampMud.dat", "PlainsGround.dat" };
        static readonly Vector4[] channels = { new Vector4(0f, 1f, 0f, 0f), new Vector4(0f, 0f, 1f, 0f), new Vector4(0f, 0f, 0f, 1f) };
        static readonly int[] slots = { -1, -1, -1 };
        const int Plains = 2;
        public static string Folder;

        // The forest's ground rules, moved to the swamp's channels and with the swamp's own textures
        public static void AddLayers(MicroSplatProceduralTextureConfig config, MicroSplatPropData props)
        {
            List<MicroSplatProceduralTextureConfig.Layer> rock = new List<MicroSplatProceduralTextureConfig.Layer>();
            List<MicroSplatProceduralTextureConfig.Layer> own = new List<MicroSplatProceduralTextureConfig.Layer>();
            string before = "";
            MicroSplatProceduralTextureConfig.Layer grass = null;
            foreach (MicroSplatProceduralTextureConfig.Layer layer in config.layers)
            {
                before += " " + layer.textureIndex + ":" + layer.biomeWeights + layer.biomeWeights2;
                layer.biomeWeights2.y = layer.biomeWeights2.z = layer.biomeWeights2.w = 0f;
                if (layer.biomeWeights.y <= 0f) continue;
                if (layer.textureIndex == targets[1] || layer.textureIndex == twins[1]) rock.Add(CopyFor(layer, channels[0] + channels[1] + channels[2]));
                else grass = layer;
            }
            Log.Out("[SwampsBiome] Ground rules:" + before);
            config.layers.AddRange(rock);
            if (grass == null)
            {
                Log.Warning("[SwampsBiome] Forest ground not found, swamps and plains will be black");
                return;
            }
            for (int i = 0; i < files.Length; i++)
            {
                MicroSplatProceduralTextureConfig.Layer ground = CopyFor(grass, channels[i]);
                config.layers.Add(ground);
                own.Add(ground);
                int free = targets[i];
                if (i == Plains ? !CanUpload(files[i], free) : !Upload(files[i], free))
                {
                    Log.Warning("[SwampsBiome] " + files[i] + " not used, that part of the biome gets the forest ground");
                    continue;
                }
                foreach (MicroSplatProceduralTextureConfig.Layer layer in config.layers)
                    if (layer.textureIndex == free && !own.Contains(layer)) layer.textureIndex = twins[i];
                ground.textureIndex = free;
                if (i == Plains) plainsReady = true; else slots[i] = free;

                // Same size and shine settings as the grass, but without its colour tint
                for (int y = 0; y < 32; y++) props.SetValue(free, y, props.GetValue(grass.textureIndex, y));
                const int tintRow = (int)MicroSplatPropData.PerTexColor.Tint / 4;
                Color tint = props.GetValue(free, tintRow);
                props.SetValue(free, tintRow, new Color(1f, 1f, 1f, tint.a));
                Log.Out("[SwampsBiome] " + files[i] + " in ground slot " + free + ", rules from slot " + grass.textureIndex + ", scale " + props.GetValue(free, 0));
            }
            if (plainsWanted) UsePlains();
        }

        static MicroSplatProceduralTextureConfig.Layer CopyFor(MicroSplatProceduralTextureConfig.Layer layer, Vector4 channel)
        {
            MicroSplatProceduralTextureConfig.Layer copy = layer.Copy();
            copy.biomeWeights = Vector4.zero;
            copy.biomeWeights2 = channel;
            return copy;
        }

        // The game loads its ground textures again when the texture quality is changed
        public static void Refresh()
        {
            for (int i = 0; i < files.Length; i++) if (slots[i] >= 0) Upload(files[i], slots[i]);
        }

        static bool plainsReady, plainsWanted;

        // Called for every piece of plains in a world that is being loaded; does its work the first time. The first world after
        // the start of the game is marked before the ground rules exist: then AddLayers calls this again
        public static void UsePlains()
        {
            plainsWanted = true;
            if (!plainsReady || slots[Plains] >= 0) return;
            slots[Plains] = targets[Plains];
            try { Upload(files[Plains], targets[Plains]); }
            catch (Exception e) { Log.Error("[SwampsBiome] Plains ground failed: " + e); }
        }

        static Texture2DArray[] Arrays()
        {
            MeshDescription terrain = MeshDescription.meshes[MeshDescription.MESH_TERRAIN];
            return new[] { terrain.TexDiffuse as Texture2DArray, terrain.TexNormal as Texture2DArray, terrain.TexSpecular as Texture2DArray };
        }

        static bool CanUpload(string file, int target)
        {
            Texture2DArray[] arrays = Arrays();
            foreach (Texture2DArray array in arrays)
            {
                if (array != null && target < array.depth && array.width == array.height && array.width <= Size && Size % array.width == 0 && array.width == arrays[0].width
                    && (array.graphicsFormat == GraphicsFormat.RGBA_DXT5_SRGB || array.graphicsFormat == GraphicsFormat.RGBA_DXT5_UNorm)) continue;
                Log.Warning("[SwampsBiome] Unexpected ground textures: " + (array == null ? "none" : array.name + " " + array.width + " x " + array.height + " x " + array.depth + " " + array.graphicsFormat));
                return false;
            }
            System.IO.FileInfo info = new System.IO.FileInfo(Folder + file);
            if (info.Exists && info.Length == Bytes * 3) return true;
            Log.Warning("[SwampsBiome] Missing or wrong size: " + info.FullName);
            return false;
        }

        static bool Upload(string file, int target)
        {
            if (!CanUpload(file, target)) return false;
            Texture2DArray[] arrays = Arrays();
            byte[] all = System.IO.File.ReadAllBytes(Folder + file);
            // Load all three first and copy after that, so a slot never ends up half changed
            Texture2D[] sources = new Texture2D[arrays.Length];
            bool ok = true;
            byte[] one = new byte[Bytes];
            for (int i = 0; i < arrays.Length; i++)
            {
                Buffer.BlockCopy(all, i * Bytes, one, 0, Bytes);
                // Without IgnoreMipmapLimit Unity shrinks this to the player's texture quality and then refuses the copy
                sources[i] = new Texture2D(Size, Size, arrays[i].graphicsFormat, Mips, TextureCreationFlags.MipChain | TextureCreationFlags.IgnoreMipmapLimit);
                sources[i].LoadRawTextureData(one);
                sources[i].Apply(false, true);
                ok &= sources[i].activeMipmapLimit == 0;
            }
            int skip = 0;   // lower texture quality means smaller ground textures: start at a smaller mipmap
            while (Size >> skip > arrays[0].width) skip++;
            for (int i = 0; i < arrays.Length; i++)
            {
                if (ok)
                    for (int mip = 0; mip < arrays[i].mipmapCount && mip + skip < Mips; mip++)
                        Graphics.CopyTexture(sources[i], 0, mip + skip, arrays[i], target, mip);
                UnityEngine.Object.Destroy(sources[i]);
            }
            Log.Out("[SwampsBiome] " + file + " " + (ok ? "copied to" : "shrunk by Unity, not copied to") + " slot " + target + ", " + arrays[0].width + " pixels, texture quality " + GameOptionsManager.GetTextureQuality());
            return ok;
        }
    }

    // The plains use the ground slot of the concrete that only a few very old POIs stand on. Those get asphalt instead.
    // The game works this out once for each world, when it is loaded for the first time
    [HarmonyPatch(typeof(DynamicPrefabDecorator), "CopyWorldPrefabHeightsIntoHeightMap")]
    public static class OldConcrete
    {
        const ushort Concrete = 8, Asphalt = 10;   // the textures of terrConcrete and terrAsphalt

        public static void Postfix(ref System.Collections.IEnumerator __result, ushort[] _topTextures)
        {
            if (__result != null && _topTextures != null) __result = Replace(__result, _topTextures);
        }

        static System.Collections.IEnumerator Replace(System.Collections.IEnumerator game, ushort[] textures)
        {
            while (game.MoveNext()) yield return game.Current;
            for (int i = 0; i < textures.Length; i++) if (textures[i] == Concrete) textures[i] = Asphalt;
        }
    }

    [HarmonyPatch(typeof(VoxelMeshTerrain), "InitMicroSplat")]
    public static class GroundSetup
    {
        public static void Postfix()
        {
            if (GameManager.IsDedicatedServer) return;
            try
            {
                GroundTexture.AddLayers(VoxelMeshTerrain.msProcData, VoxelMeshTerrain.msPropData);
                VoxelMeshTerrain.msPropTex = VoxelMeshTerrain.msPropData.GetTexture();
                VoxelMeshTerrain.msProcCurveTex = VoxelMeshTerrain.msProcData.GetCurveTexture();
                VoxelMeshTerrain.msProcParamTex = VoxelMeshTerrain.msProcData.GetParamTexture();
            }
            catch (Exception e) { Log.Error("[SwampsBiome] Swamp ground failed: " + e); }
        }
    }

    [HarmonyPatch(typeof(MeshDescription), "ReloadTextureArrays")]
    public static class GroundReload
    {
        public static void Postfix(bool _isSplatmap)
        {
            if (!_isSplatmap || GameManager.IsDedicatedServer) return;
            try { GroundTexture.Refresh(); }
            catch (Exception e) { Log.Error("[SwampsBiome] Swamp ground failed: " + e); }
        }
    }

    // Makes the models from Resources/swampstuff.unity3d ready for use as blocks, once, when the game loads them
    [HarmonyPatch(typeof(BlockShapeModelEntity), "getPrefab")]
    public static class SwampModels
    {
        static readonly Dictionary<string, Vector2> sizes = new Dictionary<string, Vector2>
        {
            { "CypressTree", new Vector2(7.3f, 3.6f) },
            { "CypressTree002", new Vector2(11f, 5.5f) },
            { "SwampTree", new Vector2(7.5f, 1.5f) },
            { "SwampTree002", new Vector2(15f, 3f) },
            { "MossRock", new Vector2(2.6f, 0f) }
        };
        static readonly Dictionary<string, Mesh> leaves = new Dictionary<string, Mesh>();
        public static string LeafMaterial;

        public static void Postfix(Transform __result)
        {
            if (__result == null) return;
            string name = __result.name;
            Vector2 size;   // height, and where the middle is
            if (!sizes.TryGetValue(name, out size) || __result.GetComponent<LODGroup>() != null) return;
            try
            {
                if (name.StartsWith("SwampTree")) CentreOnTrunk(__result);
                if (name.StartsWith("Cypress")) MoveTrunkUp(__result);
                if (name == "MossRock") LinkToTop(__result);
                if (!GameManager.IsDedicatedServer) CutOutLeaves(__result);

                // Without this the models would be drawn at any distance. The game sets the distance itself, see LODCullScale
                LODGroup group = __result.gameObject.AddComponent<LODGroup>();
                group.SetLODs(new[] { new LOD(0.05f, __result.GetComponentsInChildren<Renderer>(true)) });
                group.localReferencePoint = new Vector3(0f, size.y, 0f);
                group.size = size.x;
                Log.Out("[SwampsBiome] Model " + name + " ready");
            }
            catch (Exception e) { Log.Error("[SwampsBiome] Model " + name + " failed: " + e); }
        }

        // The game ignores the position stored in a prefab, and this trunk stands beside the middle.
        // The collider was made for the model at scale 0.005, so for a larger model it has to grow along
        static void CentreOnTrunk(Transform tree)
        {
            CapsuleCollider trunk = tree.GetComponent<CapsuleCollider>();
            if (trunk == null) return;
            float grow = tree.childCount > 0 ? tree.GetChild(0).localScale.y / 0.005f : 1f;
            trunk.center *= grow;
            trunk.height *= grow;
            trunk.radius *= grow;
            Vector3 shift = new Vector3(-trunk.center.x, 0f, -trunk.center.z);
            trunk.center += shift;
            foreach (Transform child in tree) child.localPosition += shift;
        }

        // The game looks up a tree by the object that was hit, which has to be the top one of the model.
        // The colliders of the cypresses are on the parts below it, so these trees could not be chopped
        static void MoveTrunkUp(Transform tree)
        {
            if (tree.GetComponent<Collider>() != null) return;
            CapsuleCollider[] old = tree.GetComponentsInChildren<CapsuleCollider>(true);
            if (old.Length == 0) return;
            CapsuleCollider best = old[old.Length - 1];   // the one on the bark fits the trunk best
            float scale = best.transform.lossyScale.y / tree.lossyScale.y;
            CapsuleCollider trunk = tree.gameObject.AddComponent<CapsuleCollider>();
            trunk.direction = 1;
            trunk.center = tree.InverseTransformPoint(best.transform.TransformPoint(best.center));
            trunk.radius = best.radius * scale;
            trunk.height = best.height * scale;
            foreach (CapsuleCollider c in old) UnityEngine.Object.DestroyImmediate(c, true);
            Log.Out("[SwampsBiome] Trunk of " + tree.name + ": centre " + trunk.center.ToString("F2") + ", radius " + trunk.radius.ToString("0.00") + ", height " + trunk.height.ToString("0.00"));
        }

        // Same for the rock, but its collider belongs to the turned stone, so that one gets a reference to the top instead
        static void LinkToTop(Transform model)
        {
            foreach (Collider c in model.GetComponentsInChildren<Collider>(true))
            {
                c.gameObject.tag = "T_Block";
                if (c.transform != model && c.GetComponent<RootTransformRefParent>() == null)
                    c.gameObject.AddComponent<RootTransformRefParent>().RootTransform = model;
            }
        }

        // Transparent materials have no shadows and look like glass. Leaves need cut-out, as used by Purgatory's own plants.
        // This changes the material from the bundle itself: the game destroys every material made at runtime as soon as one
        // of the trees is removed, and then the leaves of all of them turn pink
        static void CutOutLeaves(Transform model)
        {
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                Material mat = renderer.sharedMaterial;
                if (mat == null || mat.renderQueue < 2400) continue;
                MakeTwoSided(renderer.GetComponent<MeshFilter>());
                if (mat.renderQueue < 3000) continue;   // done with an earlier model
                Material leaf = DataLoader.LoadAsset<Material>(LeafMaterial);
                if (leaf == null)
                {
                    Log.Warning("[SwampsBiome] Leaf material not found, " + mat.name + " stays transparent");
                    continue;
                }
                Texture colour = mat.GetTexture("_MainTex"), bumps = mat.GetTexture("_BumpMap");
                mat.shader = leaf.shader;
                mat.CopyPropertiesFromMaterial(leaf);
                mat.shaderKeywords = leaf.shaderKeywords;
                mat.renderQueue = leaf.renderQueue;
                mat.SetTexture("_MainTex", colour);
                mat.SetTexture("_BumpMap", bumps);
                mat.SetColor("_Color", Color.white);
                mat.SetFloat("_Cutoff", 0.35f);
                mat.SetFloat("_Glossiness", 0.85f);   // roughness in this shader
                mat.SetFloat("_Metallic", 0f);
                Log.Out("[SwampsBiome] Leaves " + mat.name + ": " + mat.shader.name + ", works " + mat.shader.isSupported + ", id " + mat.GetInstanceID());
            }
        }

        // The leaves only have a front, which mostly faces up. SwampLeaves.dat holds the same meshes with backs added
        static void MakeTwoSided(MeshFilter filter)
        {
            if (filter == null || filter.sharedMesh == null) return;
            if (leaves.Count == 0) LoadMeshes("SwampLeaves.dat", leaves);
            Mesh mesh;
            if (leaves.TryGetValue(filter.sharedMesh.name, out mesh) && mesh.vertexCount == filter.sharedMesh.vertexCount) filter.sharedMesh = mesh;
            else Log.Warning("[SwampsBiome] No two-sided version of " + filter.sharedMesh.name);
        }

        public static void LoadMeshes(string file, Dictionary<string, Mesh> into)
        {
            using (System.IO.BinaryReader r = new System.IO.BinaryReader(System.IO.File.OpenRead(GroundTexture.Folder + file)))
            {
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    Mesh mesh = new Mesh();
                    mesh.name = System.Text.Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte()));
                    int count = r.ReadInt32();
                    Vector3[] points = new Vector3[count], normals = new Vector3[count];
                    Vector4[] tangents = new Vector4[count];
                    Vector2[] uvs = new Vector2[count];
                    for (int i = 0; i < count; i++)
                    {
                        points[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        normals[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        tangents[i] = new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                        uvs[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                    }
                    int[] triangles = new int[r.ReadInt32()];
                    for (int i = 0; i < triangles.Length; i++) triangles[i] = r.ReadInt32();
                    mesh.vertices = points;
                    mesh.normals = normals;
                    mesh.tangents = tangents;
                    mesh.uv = uvs;
                    mesh.triangles = triangles;
                    mesh.RecalculateBounds();
                    mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    into[mesh.name] = mesh;
                }
            }
        }
    }

    // Buildings and road tiles contain stand-in blocks (stone, trees, grass) that the game swaps for the right block of each
    // biome. A biome without its own entries gets air instead, which left road tiles hollow so that the ground fell down.
    // The swamps and the plains use the entries of the forest, also those of other mods
    [HarmonyPatch(typeof(BlockPlaceholderMap), "AddPlaceholder")]
    public static class SwampStandIns
    {
        public const string Like = "pine_forest";

        public static void Postfix(BlockPlaceholderMap __instance, BlockValue _placeholderBlockValue, BlockValue _targetValue, float _targetProb, string _biome, bool _randomRotation, string _sandboxOption)
        {
            if (Like.Equals(_biome, StringComparison.OrdinalIgnoreCase))
                foreach (ExtraBiome biome in Settings.Biomes)
                    __instance.AddPlaceholder(_placeholderBlockValue, _targetValue, _targetProb, biome.Name, _randomRotation, _sandboxOption);
        }
    }

    [HarmonyPatch(typeof(BlockPlaceholderMap), "AddQuestResetPlaceholder")]
    public static class SwampQuestStandIns
    {
        public static void Postfix(BlockPlaceholderMap __instance, BlockValue _placeholderBlockValue, BlockValue _targetValue, float _targetProb, string _biome, bool _randomRotation, FastTags<TagGroup.Global> questTags)
        {
            if (SwampStandIns.Like.Equals(_biome, StringComparison.OrdinalIgnoreCase))
                foreach (ExtraBiome biome in Settings.Biomes)
                    __instance.AddQuestResetPlaceholder(_placeholderBlockValue, _targetValue, _targetProb, biome.Name, _randomRotation, questTags);
        }
    }

    // The game has no weather at all until 22:00 on day 1. The swamps are foggy from the start
    [HarmonyPatch(typeof(WeatherManager), "CurrentWeatherFromNearBiomesFrameUpdate")]
    public static class EarlyFog
    {
        const float Fog = 31f, Clouds = 60f;   // like the default weather in biomes.xml

        public static void Postfix()
        {
            if (!WeatherManager.inWeatherGracePeriod || WeatherManager.currentWeather == null) return;
            World world = GameManager.Instance.World;
            if (world == null || world.BiomeAtmosphereEffects == null) return;
            float all = 0f, swamp = 0f;
            foreach (BiomeDefinition biome in world.BiomeAtmosphereEffects.nearBiomes)
            {
                if (biome == null) continue;
                all += biome.currentPlayerIntensity;
                if (biome.m_sBiomeName == Settings.BiomeName) swamp += biome.currentPlayerIntensity;
            }
            if (all <= 0f || swamp <= 0f) return;
            WeatherManager.currentWeather.parameters[4].target = Fog * swamp / all;
            WeatherManager.currentWeather.parameters[2].target = Clouds * swamp / all;
        }
    }

    // Ambient sounds are only known for the game's own biomes: use the forest's birds and insects
    [HarmonyPatch(typeof(EnvironmentAudioManager), "EnterBiome")]
    public static class SwampSounds
    {
        public static void Postfix()
        {
            byte id;
            if (AudioObject.biomeIdMap == null || BiomeDefinition.nameToId == null) return;
            foreach (ExtraBiome biome in Settings.Biomes)
                if (BiomeDefinition.nameToId.TryGetValue(biome.Name, out id)) AudioObject.biomeIdMap[id] = BiomeDefinition.BiomeType.PineForest;
        }
    }
}
