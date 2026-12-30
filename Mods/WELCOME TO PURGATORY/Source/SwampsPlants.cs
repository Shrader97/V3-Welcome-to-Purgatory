// The cattails of the swamps, and everything that grows around the water there.
// Meshes: Resources/SwampCattail.dat, picture: Resources/Cattail.jpg. Made from two models, see Credits.txt.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace SwampsBiome
{
    // Builds the models of the blocks swampCattail1 to 3, which are in no asset bundle
    [HarmonyPatch(typeof(BlockShapeModelEntity), "getPrefab")]
    public static class CattailModels
    {
        public const string Name = "SwampCattail";
        static readonly Dictionary<string, Transform> models = new Dictionary<string, Transform>();
        static readonly Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>();
        static Transform shelf;
        public static Material look;

        static bool Use(string path, ref Transform result)
        {
            string name = GameIO.GetFilenameFromPathWithoutExtension(path);
            if (name == null || !name.StartsWith(Name)) return true;
            Transform model;
            if (!models.TryGetValue(name, out model) || model == null) models[name] = model = Build(name);
            result = model;
            return false;
        }

        [HarmonyPriority(Priority.First)]
        public static bool Prefix(string ___modelNameWithPath, ref Transform __result)
        {
            return Use(___modelNameWithPath, ref __result);
        }

        static Transform Build(string name)
        {
            if (shelf == null)
            {
                // Copies of something on a switched-off parent are switched on again, the original is never seen
                GameObject holder = new GameObject("SwampPlants");
                holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(holder);
                shelf = holder.transform;
            }
            GameObject plant = new GameObject(name);
            plant.transform.SetParent(shelf, false);
            plant.tag = "T_Block";
            BoxCollider box = plant.AddComponent<BoxCollider>();   // only for hitting it, one walks through
            box.center = new Vector3(0f, 0.8f, 0f);
            box.size = new Vector3(0.8f, 1.6f, 0.8f);
            if (GameManager.IsDedicatedServer) return plant.transform;
            try
            {
                if (meshes.Count == 0) SwampModels.LoadMeshes("SwampCattail.dat", meshes);
                if (look == null) look = MakeMaterial();
                Renderer near = AddMesh(plant.transform, name + "_0"), far = AddMesh(plant.transform, name + "_1");
                far.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                LODGroup group = plant.AddComponent<LODGroup>();
                group.SetLODs(new[] { new LOD(0.14f, new[] { near }), new LOD(0.02f, new[] { far }) });
                group.localReferencePoint = new Vector3(0f, 1.1f, 0f);
                group.size = 2.3f;
                Log.Out("[SwampsBiome] Model " + name + " ready, " + look.shader.name + ", works " + look.shader.isSupported);
            }
            catch (Exception e) { Log.Error("[SwampsBiome] Model " + name + " failed: " + e); }
            return plant.transform;
        }

        static Renderer AddMesh(Transform plant, string name)
        {
            GameObject part = new GameObject(name);
            part.transform.SetParent(plant, false);
            part.AddComponent<MeshFilter>().sharedMesh = meshes[name];
            MeshRenderer renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = look;
            return renderer;
        }

        static Material MakeMaterial()
        {
            Material leaf = DataLoader.LoadAsset<Material>(SwampModels.LeafMaterial);
            if (leaf == null) throw new Exception("leaf material not found");
            Material mat = new Material(leaf);
            Texture2D picture = new Texture2D(2, 2, TextureFormat.RGB24, true);
            if (!ImageConversion.LoadImage(picture, System.IO.File.ReadAllBytes(GroundTexture.Folder + "Cattail.jpg"), false)) throw new Exception("Cattail.jpg not readable");
            picture.Compress(true);
            picture.Apply(true, true);
            picture.anisoLevel = 4;
            picture.name = mat.name = "Cattail";
            foreach (string map in mat.GetTexturePropertyNames()) mat.SetTexture(map, null);
            mat.SetTexture("_MainTex", picture);
            mat.SetTextureScale("_MainTex", Vector2.one);
            mat.SetTextureOffset("_MainTex", Vector2.zero);
            foreach (string word in new[] { "_NORMALMAP", "_METALLICGLOSSMAP", "_SPECGLOSSMAP", "_PARALLAXMAP", "_DETAIL_MULX2" }) mat.DisableKeyword(word);
            mat.SetColor("_Color", Color.white);
            mat.SetFloat("_Glossiness", 0.8f);   // roughness in this shader
            mat.SetFloat("_Metallic", 0f);
            mat.hideFlags = picture.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return mat;
        }
    }

    // The game destroys every material made at runtime along with the first plant that it removes, and then all the
    // others would turn pink. So a plant lets go of the shared material first
    [HarmonyPatch(typeof(GameObjectPool), "DestroyObject")]
    public static class KeepCattailMaterial
    {
        public static void Prefix(GameObject obj)
        {
            if (obj == null || !obj.name.StartsWith(CattailModels.Name)) return;
            foreach (Renderer r in obj.GetComponentsInChildren<Renderer>(true))
                if (r.sharedMaterial == CattailModels.look) r.sharedMaterials = new Material[0];
        }
    }

    // Plants the shores, after the game has put its own trees and grass on a new piece of land
    [HarmonyPatch(typeof(WorldDecoratorBlocksFromBiome), "decorateSingleBlocks")]
    public static class SwampShores
    {
        static bool failed;

        public static void Postfix(World _world, Chunk _chunk, BiomeDefinition[] ___chunkBiomes)
        {
            if (failed) return;
            try { Plant(_world, _chunk, ___chunkBiomes); }
            catch (Exception e)
            {
                failed = true;
                Log.Error("[SwampsBiome] Planting the shores failed: " + e);
            }
        }

        static void Plant(World world, Chunk chunk, BiomeDefinition[] biomes)
        {
            IChunkProvider provider = world.ChunkCache.ChunkProvider;
            IBiomeProvider land = provider.GetBiomeProvider();
            if (land == null) return;
            int x0 = chunk.GetBlockWorldPosX(0), z0 = chunk.GetBlockWorldPosZ(0);
            if (!IsSwamp(land, x0, z0) && !IsSwamp(land, x0 + 15, z0) && !IsSwamp(land, x0, z0 + 15) && !IsSwamp(land, x0 + 15, z0 + 15) && !IsSwamp(land, x0 + 8, z0 + 8)) return;

            const int wide = 16 + 2 * Shores.Reach;
            bool[] water = new bool[wide * wide];
            bool any = false;
            for (int i = 0; i < water.Length; i++)
            {
                int id = provider.GetPOIBlockIdOverride(x0 + i % wide - Shores.Reach, z0 + i / wide - Shores.Reach);
                any |= water[i] = id > 0 && Block.list[id] != null && Block.list[id].blockMaterial.IsLiquid;
            }
            if (!any) return;

            BlockValue[] cattails = { Find("swampCattail1"), Find("swampCattail2"), Find("swampCattail3") };
            BlockValue tall = Find("treeTallGrassDiagonal"), green = Find("treeForestGrassDiagonal"), shrub = Find("plantShrub");
            // The same dice for the same place, so that everybody in a game and every reset gets the same plants
            GameRandom rnd = Utils.RandomFromSeedOnPos(chunk.X, chunk.Z, world.Seed + 7351);
            for (int z = 0; z < 16; z++)
                for (int x = 0; x < 16; x++)
                {
                    float dice = rnd.RandomFloat, kind = rnd.RandomFloat, turn = rnd.RandomFloat;
                    if (biomes[x + z * 16] == null) continue;   // buildings and roads
                    bool wet = water[x + Shores.Reach + (z + Shores.Reach) * wide];
                    float shore = Shores.Distance(water, wide, x + Shores.Reach, z + Shores.Reach);
                    if (shore > Shores.Reach || !IsSwamp(land, x0 + x, z0 + z)) continue;

                    int y = chunk.GetTerrainHeight(x, z) + 1;
                    if (y < 2 || y > 250) continue;
                    int deep = 0;
                    while (deep < 4 && chunk.IsWater(x, y + deep, z)) deep++;
                    EnumDecoAllowed allowed = chunk.GetDecoAllowedAt(x, z);
                    if (allowed.GetStreetOnly() || deep == 0 && allowed.IsNothing()) continue;
                    if (!chunk.GetBlock(x, y - 1, z).Block.shape.IsTerrain() || !chunk.GetBlock(x, y + 1, z).isair) continue;
                    BlockValue old = chunk.GetBlock(x, y, z);
                    bool grass = old.Block is BlockTallgrass || old.Block is BlockDeadgrass;
                    if (!old.isair && !grass) continue;

                    BlockValue plant;
                    switch (Shores.Choose(x0 + x, z0 + z, wet, deep, shore, dice))
                    {
                        case Shores.Cattail:
                            plant = cattails[Math.Min(2, (int)(kind * 3f))];
                            plant.rotation = BiomeBlockDecoration.GetRandomRotation(turn, 7);
                            break;
                        case Shores.Shrub:
                            plant = shrub;
                            plant.rotation = BiomeBlockDecoration.GetRandomRotation(turn, 7);
                            break;
                        case Shores.Grass:
                            if (grass) continue;
                            plant = kind < 0.6f ? tall : green;
                            break;
                        default: continue;
                    }
                    if (plant.isair) continue;
                    if (plant.Block is BlockTallgrass) plant = plant.Block.OnBlockPlaced(world, new Vector3i(x0 + x, y, z0 + z), plant, rnd);
                    chunk.SetBlock(world, x, y, z, plant);
                }
            GameRandomManager.Instance.FreeGameRandom(rnd);
        }

        static BlockValue Find(string name) { return Block.GetBlockValue(name); }

        static bool IsSwamp(IBiomeProvider land, int x, int z)
        {
            BiomeDefinition b = land.GetBiomeAt(x, z);
            return b != null && b.m_sBiomeName == Settings.BiomeName;
        }
    }

    // Which plant goes where. No game code in here, so it can be tested on its own
    public static class Shores
    {
        public const int Reach = 6, Nothing = 0, Cattail = 1, Shrub = 2, Grass = 3;

        // Distance to the nearest place of the other kind: from land to water, from water to land
        public static float Distance(bool[] water, int wide, int x, int z)
        {
            bool here = water[x + z * wide];
            int best = int.MaxValue;
            for (int dz = -Reach; dz <= Reach; dz++)
                for (int dx = -Reach; dx <= Reach; dx++)
                {
                    int px = x + dx, pz = z + dz;
                    if (px < 0 || pz < 0 || px >= wide || pz >= wide || water[px + pz * wide] == here) continue;
                    best = Math.Min(best, dx * dx + dz * dz);
                }
            return best == int.MaxValue ? 99f : (float)Math.Sqrt(best);
        }

        public static int Choose(int x, int z, bool wet, int deep, float shore, float dice)
        {
            float reeds = Shapes.Reeds(x, z), chance;   // 0 to 1.7, so they stand in groups with open shore in between
            if (wet || deep > 0)
            {
                if (deep > 1) return Nothing;
                chance = shore <= 1.5f ? 0.34f : shore <= 2.5f ? 0.24f : shore <= 4f ? 0.1f : 0f;
                return dice < chance * reeds ? Cattail : Nothing;
            }
            chance = (shore <= 1.5f ? 0.38f : shore <= 2.5f ? 0.24f : shore <= 3.5f ? 0.11f : shore <= 5f ? 0.03f : 0f) * reeds;
            if (dice < chance) return Cattail;
            if (dice < chance + 0.045f) return Shrub;
            return dice < chance + 0.045f + (shore <= 4f ? 0.8f : 0.5f) ? Grass : Nothing;
        }
    }
}
