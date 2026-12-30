// Random worlds of up to 22k.
//
// The game's own code copes with worlds of up to 16384 m, the sizes only have to be offered (Config/XUi_Menu/windows.xml).
// Beyond that the maps of the roads and the water no longer fit into a texture, which can be 16384 pixels wide at most.
// For those worlds this file writes and reads the maps itself, keeps what the game needs of them in ground_big.dat, and
// gives the graphics card maps of half the size, as the game itself does with a lower texture quality.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using HarmonyLib;
using Unity.Collections;
using UnityEngine;
using WorldGenerationEngineFinal;

namespace SwampsBiome
{
    public static class BigWorld
    {
        public const int MaxTexture = 16384, TunedFor = 10240;
        public const string GroundFile = "/ground_big.dat";

        public static bool IsBig(int size) { return size > MaxTexture; }

        // Runs work on another thread while the loading screen goes on
        public static IEnumerator Wait(Task task)
        {
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted) throw new Exception("[SwampsBiome] Big world: " + task.Exception.Flatten().InnerException, task.Exception);
        }
    }

    // The numbers of towns, lonely places, lakes and so on in rwgmixer.xml are meant for 10k. More land gets more of them
    [HarmonyPatch(typeof(WorldBuilder), "GetCount")]
    public static class MoreTowns
    {
        public static void Postfix(WorldBuilder __instance, ref int __result)
        {
            if (__result <= 0 || __instance.WorldSize <= BigWorld.TunedFor) return;
            float times = __instance.WorldSize / (float)BigWorld.TunedFor;
            __result = Mathf.RoundToInt(__result * times * times);
        }
    }

    // Writes splat3.png (roads) and splat4.png (water) of big worlds
    [HarmonyPatch(typeof(WorldBuilder), MethodType.Constructor, new[] { typeof(string), typeof(int), typeof(Platform.UserDataStorageType) })]
    public static class BigWorldMaps
    {
        public static void Postfix(WorldBuilder __instance)
        {
            WorldBuilder wb = __instance;
            if (!BigWorld.IsBig(wb.WorldSize)) return;
            for (int i = 0; i < wb.threadedSerializers.Length; i++)
            {
                string file = wb.threadedSerializers[i].fileName;
                if (file == "splat3.png") wb.threadedSerializers[i].serializer = s => WriteRoads(wb, s);
                else if (file == "splat4.png") wb.threadedSerializers[i].serializer = s => WriteWater(wb, s);
            }
            Log.Out("[SwampsBiome] Big world of " + wb.WorldSize + " m");
        }

        static void WriteRoads(WorldBuilder wb, Stream stream)
        {
            int size = wb.WorldSize;
            Color32[] roads = wb.roadDest;
            BigPng.Write(stream, size, size, (y, line) =>
            {
                for (int x = 0, at = y * size, to = 0; x < size; x++, at++)
                {
                    Color32 c = roads[at];
                    line[to++] = c.r; line[to++] = c.g; line[to++] = c.b; line[to++] = c.a;
                }
            });
        }

        static void WriteWater(WorldBuilder wb, Stream stream)
        {
            int size = wb.WorldSize;
            NativeArray<float> water = wb.data.waterDest;
            BigPng.Write(stream, size, size, (y, line) =>
            {
                for (int x = 0, at = y * size; x < size; x++, at++) line[x * 4 + 2] = (byte)water[at];
            });
        }
    }

    // The preview in the menu, with a picture of half the size
    [HarmonyPatch(typeof(XUiC_WorldGenerationPreview), "previewTextureInit")]
    public static class BigPreviewSetup
    {
        public static bool Prefix(XUiC_WorldGenerationPreview __instance)
        {
            XUiC_WorldGenerationPreview p = __instance;
            int size = p.uiWinGroup.WorldSize;
            if (!BigWorld.IsBig(size)) return true;
            p.previewTextureCleanup();
            if (p.uiWinGroup.PreviewQualityLevel == XUiC_WorldGenerationWindow.PreviewQuality.NoPreview) return false;
            if (p.previewColors == null || p.previewColors.Length != size * size) p.previewColors = new Color32[size * size];
            XUiC_WorldGenerationPreview.previewImage = new Texture2D(size / 2, size / 2) { filterMode = FilterMode.Point };
            return false;
        }

        public static void Show(XUiC_WorldGenerationPreview p)
        {
            Texture2D image = XUiC_WorldGenerationPreview.previewImage;
            if (!image || p.previewColors == null) return;
            int half = image.width, size = half * 2;
            if (p.previewColors.Length != size * size) return;
            Color32[] from = p.previewColors;
            NativeArray<Color32> to = image.GetPixelData<Color32>(0);
            for (int y = 0; y < half; y++)
                for (int x = 0, at = y * 2 * size; x < half; x++, at += 2) to[y * half + x] = from[at];
            image.Apply(true);
            WorldPreviewTerrain.SetTexture(image);
        }
    }

    [HarmonyPatch(typeof(XUiC_WorldGenerationPreview), "PreviewTextureDraw")]
    public static class BigPreviewDraw
    {
        public static bool Prefix(XUiC_WorldGenerationPreview __instance)
        {
            if (!BigWorld.IsBig(__instance.uiWinGroup.WorldSize)) return true;
            if (XUiC_WorldGenerationPreview.WorldBuilder != null) BigPreviewSetup.Show(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(XUiC_WorldGenerationPreview), "ShowPreview")]
    public static class BigPreviewSteps
    {
        public static bool Prefix(XUiC_WorldGenerationPreview __instance, XUiC_WorldGenerationPreview.PreviewStep _step, ref IEnumerator __result)
        {
            if (!BigWorld.IsBig(__instance.uiWinGroup.WorldSize)) return true;
            __result = Steps(__instance, _step);
            return false;
        }

        // Same steps as in the game
        static IEnumerator Steps(XUiC_WorldGenerationPreview p, XUiC_WorldGenerationPreview.PreviewStep step)
        {
            if (p.uiWinGroup.PreviewQualityLevel == XUiC_WorldGenerationWindow.PreviewQuality.NoPreview) yield break;
            WorldBuilder wb = XUiC_WorldGenerationPreview.WorldBuilder;
            if (step == XUiC_WorldGenerationPreview.PreviewStep.Biome)
            {
                p.PreviewInit();
                yield return wb.SetMessage(Localization.Get("xuiRwgCreatingPreview"), true);
                wb.PreviewTextureUpdateBiomes(p.previewColors);
                BigPreviewSetup.Show(p);
            }
            else if (step == XUiC_WorldGenerationPreview.PreviewStep.Terrain) p.TerrainUpdate();
            else if (step == XUiC_WorldGenerationPreview.PreviewStep.Done)
            {
                yield return wb.PreviewTextureUpdateFinal(p.previewColors);
                BigPreviewSetup.Show(p);
                p.TerrainUpdate();
            }
        }
    }

    // The first start of a new world: the game puts the ground of the buildings into the maps and saves the result.
    // This does the same for big worlds, see processFiles of the game
    [HarmonyPatch(typeof(ChunkProviderGenerateWorldFromRaw), "processFiles")]
    public static class BigWorldFirstStart
    {
        public static bool Prefix(ChunkProviderGenerateWorldFromRaw __instance, string _worldPath, ChunkProviderGenerateWorldFromRaw.ProcessFilesCallback _callback, ref IEnumerator __result)
        {
            if (!BigWorld.IsBig(__instance.heightMapWidth * __instance.heightMapScale)) return true;
            __result = Process(__instance, _worldPath, _callback);
            return false;
        }

        static IEnumerator Process(ChunkProviderGenerateWorldFromRaw p, string path, ChunkProviderGenerateWorldFromRaw.ProcessFilesCallback callback)
        {
            LocalPlayerUI ui = LocalPlayerUI.primaryUI;
            XUiC_ProgressWindow.SetText(ui, Localization.Get("uiLoadProcessWorldHeightmap"));
            MicroStopwatch time = new MicroStopwatch(true);
            int w = p.heightMapWidth, h = p.heightMapHeight;
            if (p.heightMapScale != 1) throw new Exception("[SwampsBiome] Big worlds need a height map with a scale of 1");
            Log.Out("[SwampsBiome] Preparing big world " + w + " x " + h);
            p.loadDTM(path + "/dtm");
            ushort[] top = new ushort[w * h];
            yield return p.GetDynamicPrefabDecorator().CopyWorldPrefabHeightsIntoHeightMap(w, h, p.heightData, 1, top);
            if (p.heightMap == null) p.heightMap = new HeightMap(w, h, 255f, p.heightData, w);

            XUiC_ProgressWindow.SetText(ui, Localization.Get("uiLoadProcessWorldSplats"));
            yield return BigWorld.Wait(Task.Run(() => HeightMapUtils.SaveHeightMapRAW(path + "/dtm_processed.raw", w, h, p.heightData)));

            Color32[] roads = new Color32[w / 2 * (h / 2)], water = new Color32[w / 2 * (h / 2)];
            yield return BigWorld.Wait(Task.Run(() => BigGround.Make(path, w, h, top, p.heightMap, roads, water)));
            top = null;
            yield return GCUtils.UnloadAndCollectCo();

            XUiC_ProgressWindow.SetText(ui, Localization.Get("uiLoadProcessWorldDecos"));
            WorldDecoratorPOIFromImage decorator = new WorldDecoratorPOIFromImage(p.levelName, path, p.GetDynamicPrefabDecorator(), w, h, null, false, 1, p.heightMap, null);
            p.m_Decorators.Add(decorator);
            yield return decorator.InitData();   // see BigWorldGround

            XUiC_ProgressWindow.SetText(ui, Localization.Get("uiLoadProcessWorldWriting"));
            Texture2D roads1 = Picture(roads, w / 2, h / 2), water1 = Picture(water, w / 2, h / 2);
            Texture2D roads2 = Picture(roads, w / 2, h / 2), water2 = Picture(water, w / 2, h / 2);
            yield return null;
            byte[] png = ImageConversion.EncodeToPNG(roads1);
            SdFile.WriteAllBytes(path + "/splat3_processed.png", png);
            SdFile.WriteAllBytes(path + "/splat3_half.png", png);
            yield return null;
            png = ImageConversion.EncodeToPNG(water1);
            SdFile.WriteAllBytes(path + "/splat4_processed.png", png);
            SdFile.WriteAllBytes(path + "/splat4_half.png", png);
            yield return p.calcWorldFileCrcs(path);
            p.saveFileHashes(path, p.worldFileCrcs);
            yield return GCUtils.UnloadAndCollectCo();
            Log.Out("[SwampsBiome] Preparing big world took " + time.ElapsedMilliseconds / 1000 + " s");
            callback(roads1, roads2, water1, water2, decorator);
        }

        // In the format that the game gets when it loads a png
        static Texture2D Picture(Color32[] from, int w, int h)
        {
            Texture2D t = new Texture2D(w, h, TextureFormat.ARGB32, false, false) { filterMode = FilterMode.Point };
            NativeArray<TextureUtils.ColorARGB32> to = t.GetPixelData<TextureUtils.ColorARGB32>(0);
            for (int i = 0; i < from.Length; i++)
            {
                Color32 c = from[i];
                TextureUtils.ColorARGB32 o = default(TextureUtils.ColorARGB32);
                o.a = c.a; o.r = c.r; o.g = c.g; o.b = c.b;
                to[i] = o;
            }
            t.Apply(false, false);
            return t;
        }
    }

    // Roads and water for the game, at the first and at every later start
    [HarmonyPatch(typeof(WorldDecoratorPOIFromImage), "InitData")]
    public static class BigWorldGround
    {
        public static bool Prefix(WorldDecoratorPOIFromImage __instance, ref IEnumerator __result)
        {
            if (!BigWorld.IsBig(__instance.worldSizeX * __instance.worldScale)) return true;
            __result = Load(__instance);
            return false;
        }

        static IEnumerator Load(WorldDecoratorPOIFromImage d)
        {
            int w = d.worldSizeX, h = d.worldSizeZ;
            BlockValue dirt = new BlockValue((uint)Block.GetBlockByName("terrDirt").blockID), water = new BlockValue((uint)Block.GetBlockByName("water").blockID);
            WorldBiomes.Instance.AddPoiMapElement(new PoiMapElement(BigGround.Sand, null, dirt, dirt, 0, -1, 0, 0));
            GridCompressedData<byte> grid = new GridCompressedData<byte>(w, h, 16, 16);
            byte[] chunks = new byte[w / 16 * (h / 16)];
            bool[] used = new bool[256];
            string file = d.worldPath + BigWorld.GroundFile;
            if (!SdFile.Exists(file)) throw new FileNotFoundException("[SwampsBiome] " + file + " is missing. Delete checksums.txt in that folder to have it made again");
            yield return BigWorld.Wait(Task.Run(() => BigGround.Load(file, w, h, used, chunks, (x, y, v) => grid.SetValue(x, y, v))));
            for (int v = BigGround.Sand + 1; v < 256; v++)
                if (used[v] && WorldBiomes.Instance.getPoiForColor((uint)v) == null)
                    WorldBiomes.Instance.AddPoiMapElement(new PoiMapElement((uint)v, null, water, dirt, 0, -1, v - BigGround.Sand + 1, 0));
            grid.CheckSameValues();
            d.m_Poi = new WorldGridCompressedData<byte>(grid);
            d.water16x16ChunksW = w / 16;
            d.water16x16Chunks = chunks;
            d.splat3Width = w;
            d.splat3Height = h;
            d.heightMap = null;
            d.splat3Tex = null;
            Log.Out("[SwampsBiome] Big world: roads and water ready");
        }
    }

    // ground_big.dat holds two bytes for each place: 0, 2 asphalt, 3 gravel, 4 blue, or 5 + height of the water; and that
    // height alone. The second one is needed where a road crosses water
    public static class BigGround
    {
        public const byte Sand = 5;

        public static void Make(string path, int w, int h, ushort[] top, HeightMap heights, Color32[] roads, Color32[] water)
        {
            using (Stream roadFile = SdFile.OpenRead(path + "/splat3.png"))
            using (Stream waterFile = SdFile.OpenRead(path + "/splat4.png"))
            using (Stream outFile = SdFile.Create(path + BigWorld.GroundFile))
                Convert(roadFile, waterFile, outFile, w, h, at => top[at], at => (int)Math.Floor(heights.GetAt(at)), roads, water);
        }

        // roads and water get the pictures for the graphics card, half the size
        public static void Convert(Stream roadPng, Stream waterPng, Stream ground, int w, int h, Func<int, int> top, Func<int, int> height, Color32[] roads, Color32[] water)
        {
            int[] sum3 = new int[w / 2 * 4], sum4 = new int[w / 2 * 4];
            byte[] row = new byte[w * 2];
            using (BigPng.Reader a = new BigPng.Reader(roadPng, w, h))
            using (BigPng.Reader b = new BigPng.Reader(waterPng, w, h))
            using (DeflateStream zip = new DeflateStream(ground, System.IO.Compression.CompressionLevel.Fastest, true))
                for (int n = 0; n < h; n++)
                {
                    int y = h - 1 - n;   // the first line of a picture is the last one of the world
                    byte[] r = a.Next(), t = b.Next();
                    for (int x = 0; x < w; x++)
                    {
                        int i = x * 4, at = y * w + x;
                        switch (top(at))
                        {
                            case 10: r[i] = 255; break;
                            case 11: r[i + 1] = 255; break;
                            case 8: r[i + 2] = 255; break;
                            case 185: r[i + 3] = 255; break;
                            case 200: t[i] = 255; break;
                            case 2: t[i + 1] = 255; break;
                        }
                        int level = t[i + 2];
                        byte kind = level > 0 ? (byte)Math.Min(255, Sand + level) : (byte)0;
                        if (r[i] > 127) kind = 2;
                        else if (r[i + 1] > 127) kind = 3;
                        else if (r[i + 2] > 127) kind = 4;
                        if (kind > Sand && height(at) <= kind - Sand + 1) t[i + 1] = 255;
                        row[x * 2] = kind;
                        row[x * 2 + 1] = (byte)level;
                        int to = x / 2 * 4;
                        for (int c = 0; c < 4; c++) { sum3[to + c] += r[i + c]; sum4[to + c] += t[i + c]; }
                    }
                    zip.Write(row, 0, row.Length);
                    if ((y & 1) != 0) continue;
                    for (int x = 0, at = y / 2 * (w / 2); x < w / 2; x++, at++)
                    {
                        int i = x * 4;
                        roads[at] = new Color32((byte)(sum3[i] / 4), (byte)(sum3[i + 1] / 4), (byte)(sum3[i + 2] / 4), (byte)(sum3[i + 3] / 4));
                        water[at] = new Color32((byte)(sum4[i] / 4), (byte)(sum4[i + 1] / 4), (byte)(sum4[i + 2] / 4), (byte)(sum4[i + 3] / 4));
                    }
                    Array.Clear(sum3, 0, sum3.Length);
                    Array.Clear(sum4, 0, sum4.Length);
                }
        }

        public static void Load(Stream ground, int w, int h, bool[] used, byte[] chunks, Action<int, int, byte> set)
        {
            byte[] row = new byte[w * 2];
            using (DeflateStream zip = new DeflateStream(ground, CompressionMode.Decompress))
                for (int y = h - 1; y >= 0; y--)
                {
                    BigPng.Fill(zip, row, row.Length);
                    for (int x = 0; x < w; x++)
                    {
                        byte kind = row[x * 2], level = row[x * 2 + 1];
                        if (level > 0) chunks[x / 16 + y / 16 * (w / 16)] = level;
                        if (kind == 0) continue;
                        used[kind] = true;
                        set(x, y, kind);
                    }
                }
        }

        public static void Load(string file, int w, int h, bool[] used, byte[] chunks, Action<int, int, byte> set)
        {
            using (Stream s = SdFile.OpenRead(file)) Load(s, w, h, used, chunks, set);
        }
    }

    // Plain 8 bit RGBA pictures of any size, line by line. No game code in here
    public static class BigPng
    {
        static readonly byte[] Start = { 137, 80, 78, 71, 13, 10, 26, 10 };
        static readonly uint[] table = MakeTable();

        static uint[] MakeTable()
        {
            uint[] t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[n] = c;
            }
            return t;
        }

        // line(y, bytes) fills in the line y of the world. The world counts from the bottom, a picture from the top
        public static void Write(Stream stream, int w, int h, Action<int, byte[]> line)
        {
            stream.Write(Start, 0, 8);
            byte[] head = new byte[13];
            Number(head, 0, (uint)w);
            Number(head, 4, (uint)h);
            head[8] = 8;
            head[9] = 6;
            Chunk(stream, "IHDR", head, 13);
            ChunkStream parts = new ChunkStream(stream);
            parts.Write(new byte[] { 0x78, 0x01 }, 0, 2);
            uint a = 1, b = 0;
            byte[] full = new byte[w * 4 + 1], plain = new byte[w * 4];
            using (DeflateStream zip = new DeflateStream(parts, System.IO.Compression.CompressionLevel.Fastest, true))
                for (int y = h - 1; y >= 0; y--)
                {
                    line(y, plain);
                    Buffer.BlockCopy(plain, 0, full, 1, plain.Length);
                    zip.Write(full, 0, full.Length);
                    for (int i = 0; i < full.Length;)
                    {
                        int end = Math.Min(full.Length, i + 3800);
                        for (; i < end; i++) { a += full[i]; b += a; }
                        a %= 65521;
                        b %= 65521;
                    }
                }
            byte[] sum = new byte[4];
            Number(sum, 0, b << 16 | a);
            parts.Write(sum, 0, 4);
            parts.Flush();
            Chunk(stream, "IEND", new byte[0], 0);
        }

        static void Number(byte[] to, int at, uint n)
        {
            to[at] = (byte)(n >> 24); to[at + 1] = (byte)(n >> 16); to[at + 2] = (byte)(n >> 8); to[at + 3] = (byte)n;
        }

        static uint Number(byte[] from, int at) { return (uint)(from[at] << 24 | from[at + 1] << 16 | from[at + 2] << 8 | from[at + 3]); }

        static void Chunk(Stream s, string name, byte[] data, int count)
        {
            byte[] head = new byte[8], sum = new byte[4];
            Number(head, 0, (uint)count);
            for (int i = 0; i < 4; i++) head[4 + i] = (byte)name[i];
            uint c = 0xFFFFFFFFu;
            for (int i = 4; i < 8; i++) c = table[(c ^ head[i]) & 255] ^ (c >> 8);
            for (int i = 0; i < count; i++) c = table[(c ^ data[i]) & 255] ^ (c >> 8);
            Number(sum, 0, c ^ 0xFFFFFFFFu);
            s.Write(head, 0, 8);
            s.Write(data, 0, count);
            s.Write(sum, 0, 4);
        }

        // Reads exactly count bytes
        public static void Fill(Stream s, byte[] to, int count)
        {
            for (int done = 0; done < count;)
            {
                int n = s.Read(to, done, count - done);
                if (n <= 0) throw new EndOfStreamException("The file ends too early");
                done += n;
            }
        }

        // Collects data and writes it as IDAT chunks
        sealed class ChunkStream : Stream
        {
            readonly Stream to;
            readonly byte[] buffer = new byte[1 << 18];
            int used;
            public ChunkStream(Stream to) { this.to = to; }
            public override void Write(byte[] data, int offset, int count)
            {
                while (count > 0)
                {
                    int n = Math.Min(count, buffer.Length - used);
                    Buffer.BlockCopy(data, offset, buffer, used, n);
                    used += n; offset += n; count -= n;
                    if (used == buffer.Length) Out();
                }
            }
            void Out() { if (used > 0) Chunk(to, "IDAT", buffer, used); used = 0; }
            // DeflateStream calls Flush in between, small chunks are no problem
            public override void Flush() { Out(); }
            public override bool CanRead { get { return false; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override int Read(byte[] b, int o, int c) { throw new NotSupportedException(); }
            public override long Seek(long o, SeekOrigin s) { throw new NotSupportedException(); }
            public override void SetLength(long v) { throw new NotSupportedException(); }
        }

        // The data of all IDAT chunks as one stream
        sealed class PartsStream : Stream
        {
            readonly Stream from;
            readonly byte[] head = new byte[8];
            uint left;
            bool open, end;
            public PartsStream(Stream from) { this.from = from; }
            public override int Read(byte[] b, int offset, int count)
            {
                while (left == 0)
                {
                    if (end) return 0;
                    if (open) Fill(from, head, 4);   // checksum of the last one
                    Fill(from, head, 8);
                    open = true;
                    left = Number(head, 0);
                    string name = "" + (char)head[4] + (char)head[5] + (char)head[6] + (char)head[7];
                    if (name == "IEND") { end = true; return 0; }
                    if (name == "IDAT") continue;
                    byte[] skip = new byte[left];
                    Fill(from, skip, skip.Length);
                    left = 0;
                }
                int n = from.Read(b, offset, (int)Math.Min((uint)count, left));
                if (n <= 0) throw new EndOfStreamException("The picture ends too early");
                left -= (uint)n;
                return n;
            }
            public override void Flush() { }
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Write(byte[] b, int o, int c) { throw new NotSupportedException(); }
            public override long Seek(long o, SeekOrigin s) { throw new NotSupportedException(); }
            public override void SetLength(long v) { throw new NotSupportedException(); }
        }

        public sealed class Reader : IDisposable
        {
            readonly DeflateStream zip;
            readonly byte[] kind = new byte[1];
            byte[] line, last;

            public Reader(Stream s, int w, int h)
            {
                byte[] head = new byte[33];   // start, IHDR
                Fill(s, head, 33);
                for (int i = 0; i < 8; i++) if (head[i] != Start[i]) throw new InvalidDataException("Not a png file");
                if (Number(head, 16) != w || Number(head, 20) != h || head[24] != 8 || head[25] != 6 || head[28] != 0)
                    throw new InvalidDataException("The picture has to be " + w + " x " + h + " with 8 bit RGBA, but is " + Number(head, 16) + " x " + Number(head, 20) + ", " + head[24] + " bit, type " + head[25]);
                PartsStream parts = new PartsStream(s);
                Fill(parts, new byte[2], 2);
                zip = new DeflateStream(parts, CompressionMode.Decompress);
                line = new byte[w * 4];
                last = new byte[w * 4];
            }

            // The next line from the top, as a copy that may be changed
            byte[] given;
            public byte[] Next()
            {
                byte[] t = last; last = line; line = t;
                Fill(zip, kind, 1);
                Fill(zip, line, line.Length);
                int f = kind[0];
                if (f != 0)
                    for (int i = 0; i < line.Length; i++)
                    {
                        int a = i >= 4 ? line[i - 4] : 0, b = last[i], c = i >= 4 ? last[i - 4] : 0;
                        int add = f == 1 ? a : f == 2 ? b : f == 3 ? (a + b) / 2 : Paeth(a, b, c);
                        line[i] = (byte)(line[i] + add);
                    }
                if (given == null) given = new byte[line.Length];
                Buffer.BlockCopy(line, 0, given, 0, line.Length);
                return given;
            }

            static int Paeth(int a, int b, int c)
            {
                int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
            }

            public void Dispose() { zip.Dispose(); }
        }
    }
}
