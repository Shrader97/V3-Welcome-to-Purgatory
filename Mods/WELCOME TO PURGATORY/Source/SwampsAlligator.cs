// The alligator, the snakes, the Infernal Dog, the Mutated Crawfish, the Bison, the Elk, the Pronghorn, the Honey Badger, the Horses, the Panda, the Fennec Fox and the Black Mamba. They don't use Unity prefabs. The model, hitboxes and animations
// are in Resources/SwampAlligator.dat, SwampSnake.dat, SwampDog.dat and so on, and this builds the prefabs from that and plays the animations.
// An entity class uses one when it has these properties (see entityclasses.xml):
//   SwampModel   Alligator, Snake, Dog, Crawfish, Bison, Elk, Pronghorn, HoneyBadger, Horse, Panda, FennecFox or BlackMamba
//   SwampSkin    Snake: pictures of the body and the eyes in Resources/Snakes, "Snake_3,Eyes_3"
//   SwampFriendly   true: turrets leave it alone
//   SwampGirth   Snake: how fat it is, 1 is the model as it came
//   SwampCoils   Snake: true when it lies coiled up while it rests
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace SwampsBiome
{
    // The skeleton, skin and animations from a .dat, shared by all animals of that kind
    public class SwampAnimal
    {
        public const string Property = "SwampModel", SkinProperty = "SwampSkin", GirthProperty = "SwampGirth", CoilsProperty = "SwampCoils";
        public static string DonorPrefab;    // its material is copied: a shader with normal map that is known to work in the game

        public class Clip
        {
            public string Name;
            public int Frames;               // 30 per second; there is one more pose than this
            public bool Loop;
            public Vector3[] Hips;
            public Quaternion[] Turns;       // pose after pose
            public float[] Tongue;           // snake: length of the tongue
            public float[] Mouth;            // black mamba: how far it is open, 0 to 1
            public float Length { get { return Frames / 30f; } }
        }

        // Something it does now and then while it has nothing else to do
        public class Pastime { public string Clip; public float Share, Least, Most; }

        class Hitbox { public int Bone; public string Tag; public Vector3 Center, Size; }

        class Look
        {
            public Transform Prefab;
            public Material[] Materials;
            public Mesh Mesh;
            public string[] Shaders;

            public bool Whole
            {
                get
                {
                    if (Prefab == null || Mesh == null) return false;
                    for (int i = 0; i < Materials.Length; i++)
                        if (Materials[i] == null || Materials[i].shader == null || Materials[i].shader.name != Shaders[i]) return false;
                    return true;
                }
            }
        }

        public string Name;
        public bool Opens { get { return opening != null; } }
        public bool Snake, Packed;                  // Packed: the newer .dat, 4 bones per point and the pictures in a folder
        public string[] Bites = { "Bite" }, Hits = { "GetHit" };
        public float RunFrom, RunUntil, SlowestRun; // metres per second
        public float WalkSpeed, RunSpeed, Snap;     // metres per second at which it doesn't slide; the jaws close after Snap seconds
        public float Radius, Height;                // for walking and swimming
        public Vector3 Blocker = new Vector3(0.34f, 0.27f, 2f);  // stops the player: height of the middle, radius, length
        public bool Tilts;                          // long and stiff: it leans with the ground
        public float Span = 1f;                     // how long the part of the ground is that it leans on, 1 is 2.2 m
        public float Gloss = 0.16f;                 // a bit wet
        public bool Fur;                            // drawn with the cutout material of the leaves; the second part of the model is the fur
        public string Threat;                       // what it does when it stands in front of an enemy
        public string Prop;                         // a bone that is only seen during the clip PropClip
        public string PropClip;
        public Pastime[] Pastimes = new Pastime[0];
        public int Glow = -1;                       // the part of the model that glows
        public readonly Dictionary<string, Clip> Clips = new Dictionary<string, Clip>();
        public string[] Bones;
        public Vector3[] Places;                    // of the bones, seen from their parent
        public int Tongue = -1;                     // first bone of the tongue; the ones after it belong to it too
        bool[] turned;                              // snake: the middle of the body carries both ends, so half of the joints work the other way round
        int[] parents;
        Quaternion[] turns;
        Vector3[] points, normals;
        Vector2[] uvs;
        BoneWeight[] weights;
        int[][] triangles;
        Hitbox[] boxes;
        Vector3[] opening;                          // black mamba: how the points move when the mouth opens
        byte[][] pictures;                          // alligator: colours and normals of each part
        bool loaded;

        static readonly Dictionary<string, SwampAnimal> kinds = new Dictionary<string, SwampAnimal>
        {
            { "Alligator", new SwampAnimal { Name = "Alligator", WalkSpeed = 0.517f, RunSpeed = 1.78f, RunFrom = 1.15f, RunUntil = 0.95f, SlowestRun = 0.65f, Snap = 0.38f, Radius = 0.35f, Height = 0.9f } },
            { "Snake", new SwampAnimal { Name = "Snake", Snake = true, Packed = true, WalkSpeed = 0.54f, RunSpeed = 0.54f, Snap = 0.5f, Radius = 0.25f, Height = 0.5f } },
            { "Dog", new SwampAnimal { Name = "Dog", Packed = true, WalkSpeed = 1.49f, RunSpeed = 11.5f, RunFrom = 3.2f, RunUntil = 2.6f, SlowestRun = 0.55f, Snap = 0.37f, Radius = 0.35f, Height = 1f,
                Bites = new[] { "Bite", "Bite2" }, Hits = new[] { "GetHit", "GetHitL", "GetHitR" }, Blocker = new Vector3(0.65f, 0.24f, 1.3f) } },
            { "Crawfish", new SwampAnimal { Name = "Crawfish", Packed = true, WalkSpeed = 0.55f, RunSpeed = 2f, RunFrom = 1.7f, RunUntil = 1.4f, SlowestRun = 0.6f, Snap = 0.38f, Radius = 0.45f, Height = 1.1f,
                Bites = new[] { "Bite", "Bite2" }, Blocker = new Vector3(0.62f, 0.3f, 1.7f), Tilts = true, Glow = 2 } },
            { "Bison", new SwampAnimal { Name = "Bison", Packed = true, WalkSpeed = 1.2f, RunSpeed = 5.6f, RunFrom = 2.4f, RunUntil = 2f, SlowestRun = 0.55f, Snap = 0.4f, Radius = 0.45f, Height = 1.6f,
                Hits = new[] { "GetHit", "GetHit2" }, Blocker = new Vector3(0.95f, 0.42f, 2.8f), Tilts = true, Gloss = 0.04f } },
            { "Elk", new SwampAnimal { Name = "Elk", Packed = true, WalkSpeed = 1.4f, RunSpeed = 7f, RunFrom = 3f, RunUntil = 2.5f, SlowestRun = 0.5f, Snap = 0.4f, Radius = 0.4f, Height = 1.6f,
                Bites = new[] { "Bite", "Bite2" }, Hits = new[] { "GetHit", "GetHit2" }, Blocker = new Vector3(1.05f, 0.29f, 1.8f), Tilts = true, Span = 0.8f, Gloss = 0.04f } },
            { "Pronghorn", new SwampAnimal { Name = "Pronghorn", Packed = true, WalkSpeed = 1.15f, RunSpeed = 9.5f, RunFrom = 2.7f, RunUntil = 2.2f, SlowestRun = 0.5f, Snap = 0.4f, Radius = 0.3f, Height = 1.1f,
                Bites = new[] { "Bite", "Bite2" }, Hits = new[] { "GetHit", "GetHit2" }, Blocker = new Vector3(0.72f, 0.17f, 1.1f), Tilts = true, Span = 0.6f, Gloss = 0.04f } },
            { "HoneyBadger", new SwampAnimal { Name = "HoneyBadger", Packed = true, WalkSpeed = 0.62f, RunSpeed = 4.4f, RunFrom = 1.5f, RunUntil = 1.2f, SlowestRun = 0.5f, Snap = 0.34f, Radius = 0.25f, Height = 0.5f,
                Bites = new[] { "Bite", "Bite2" }, Hits = new[] { "GetHit", "GetHit2" }, Blocker = new Vector3(0.28f, 0.14f, 0.7f), Tilts = true, Span = 0.35f, Gloss = 0.06f } },
            { "Horse", new SwampAnimal { Name = "Horse", Packed = true, WalkSpeed = 1.6f, RunSpeed = 8.5f, RunFrom = 3.4f, RunUntil = 2.8f, SlowestRun = 0.5f, Snap = 0.4f, Radius = 0.4f, Height = 1.7f,
                Bites = new[] { "Bite", "Bite2" }, Hits = new[] { "GetHit", "GetHit2" }, Blocker = new Vector3(1.12f, 0.3f, 1.9f), Tilts = true, Span = 0.8f, Gloss = 0.07f } },
            { "Panda", new SwampAnimal { Name = "Panda", Packed = true, Fur = true, WalkSpeed = 0.95f, RunSpeed = 4.5f, RunFrom = 2.1f, RunUntil = 1.7f, SlowestRun = 0.55f, Snap = 0.38f, Radius = 0.4f, Height = 1.2f,
                Bites = new[] { "Bite", "Bite2" }, Hits = new[] { "GetHit", "GetHit2" }, Blocker = new Vector3(0.62f, 0.36f, 1.7f), Tilts = true, Span = 0.7f, Prop = "prop_bamboo", PropClip = "Eat",
                Pastimes = new[] { new Pastime { Clip = "Eat", Share = 0.75f, Least = 20f, Most = 50f }, new Pastime { Clip = "Sleep", Share = 0.25f, Least = 25f, Most = 60f } } } },
            { "FennecFox", new SwampAnimal { Name = "FennecFox", Packed = true, Fur = true, WalkSpeed = 0.55f, RunSpeed = 1.9f, RunFrom = 1.3f, RunUntil = 1f, SlowestRun = 0.6f, Snap = 0.38f, Radius = 0.18f, Height = 0.4f,
                Bites = new[] { "Bite", "Bite2" }, Hits = new[] { "GetHit", "GetHit2" }, Blocker = new Vector3(0.2f, 0.09f, 0.5f), Tilts = true, Span = 0.25f,
                Pastimes = new[] { new Pastime { Clip = "Pounce", Share = 1f, Least = 3.5f, Most = 3.5f } } } },
            { "BlackMamba", new SwampAnimal { Name = "BlackMamba", Snake = true, Packed = true, WalkSpeed = 0.25f, RunSpeed = 1f, RunFrom = 0.8f, RunUntil = 0.6f, SlowestRun = 0.7f, Snap = 0.4f, Radius = 0.25f, Height = 0.5f, Threat = "Rear",
                Pastimes = new[] { new Pastime { Clip = "Coil", Share = 1f, Least = 20f, Most = 60f } } } }
        };
        static readonly Dictionary<string, Look> looks = new Dictionary<string, Look>();

        public static SwampAnimal Of(int entityClass)
        {
            EntityClass ec;
            return EntityClass.list.TryGetValue(entityClass, out ec) ? Of(ec) : null;
        }

        public static SwampAnimal Of(EntityClass ec)
        {
            SwampAnimal kind;
            return kinds.TryGetValue(Value(ec, Property), out kind) ? kind : null;
        }

        static string Value(EntityClass ec, string property)
        {
            if (ec == null || ec.Properties == null || !ec.Properties.Values.ContainsKey(property)) return "";
            return ec.Properties.Values[property].Trim();
        }

        public static bool Coils(int entityClass)
        {
            EntityClass ec;
            return EntityClass.list.TryGetValue(entityClass, out ec) && Value(ec, CoilsProperty).ToLowerInvariant() == "true";
        }

        // Built when the first one spawns, and again when the game has thrown away a part of it in between two worlds
        public Transform Prefab(EntityClass ec)
        {
            string skin = Value(ec, SkinProperty), girth = Value(ec, GirthProperty), key = skin + "|" + girth + "|" + Name;
            Look look;
            if (looks.TryGetValue(key, out look))
            {
                if (look.Whole) return look.Prefab;
                if (look.Prefab != null) UnityEngine.Object.Destroy(look.Prefab.gameObject);
                looks.Remove(key);
            }
            try
            {
                if (!loaded) Load(GroundTexture.Folder + "Swamp" + Name + ".dat");
                float g;
                if (!float.TryParse(girth, NumberStyles.Float, CultureInfo.InvariantCulture, out g)) g = 1f;
                look = Build(skin, Mathf.Clamp(g, 0.5f, 3f));
                looks[key] = look;
                return look.Prefab;
            }
            catch (Exception e)
            {
                Log.Error("[SwampsBiome] " + Name + " " + skin + " failed: " + e);
                return null;
            }
        }

        static string Text(BinaryReader r) { return Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte())); }
        static Vector3 V3(BinaryReader r) { return new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); }
        static Quaternion Turn(BinaryReader r) { return new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); }

        static Transform Child(Transform parent, string name)
        {
            Transform t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        static T Keep<T>(T thing) where T : UnityEngine.Object
        {
            thing.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return thing;
        }

        // GATR: alligator, 2 bones per point and pictures at the end. GAT2: the others, 4 bones per point and a tongue
        public void Load(string file)
        {
            using (BinaryReader r = new BinaryReader(File.OpenRead(file)))
            {
                if (Encoding.ASCII.GetString(r.ReadBytes(4)) != (Packed ? "GAT2" : "GATR")) throw new Exception(file + " is damaged");
                int n = r.ReadInt32();
                Bones = new string[n];
                parents = new int[n];
                turned = new bool[n];
                Places = new Vector3[n];
                turns = new Quaternion[n];
                for (int i = 0; i < n; i++)
                {
                    Bones[i] = Text(r);
                    parents[i] = r.ReadInt32();
                    Places[i] = V3(r);
                    turns[i] = Turn(r);
                    turned[i] = Packed && r.ReadByte() != 0;
                }
                if (Packed) Tongue = r.ReadInt32();

                int count = r.ReadInt32();
                points = new Vector3[count];
                normals = new Vector3[count];
                uvs = new Vector2[count];
                weights = new BoneWeight[count];
                for (int i = 0; i < count; i++)
                {
                    points[i] = V3(r);
                    normals[i] = V3(r);
                    uvs[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                    BoneWeight w = new BoneWeight();
                    w.boneIndex0 = r.ReadInt32();
                    w.weight0 = r.ReadSingle();
                    w.boneIndex1 = r.ReadInt32();
                    w.weight1 = r.ReadSingle();
                    if (Packed)
                    {
                        w.boneIndex2 = r.ReadInt32();
                        w.weight2 = r.ReadSingle();
                        w.boneIndex3 = r.ReadInt32();
                        w.weight3 = r.ReadSingle();
                    }
                    weights[i] = w;
                }
                triangles = new int[r.ReadInt32()][];
                for (int s = 0; s < triangles.Length; s++)
                {
                    triangles[s] = new int[r.ReadInt32()];
                    for (int i = 0; i < triangles[s].Length; i++) triangles[s][i] = r.ReadInt32();
                }

                boxes = new Hitbox[r.ReadInt32()];
                for (int i = 0; i < boxes.Length; i++)
                {
                    Hitbox b = boxes[i] = new Hitbox();
                    b.Bone = r.ReadInt32();
                    b.Tag = Text(r);
                    b.Center = V3(r);
                    b.Size = V3(r);
                }

                Clips.Clear();
                List<Clip> order = new List<Clip>();
                for (int c = r.ReadInt32(); c > 0; c--)
                {
                    Clip clip = new Clip();
                    clip.Name = Text(r);
                    clip.Frames = r.ReadInt32();
                    clip.Loop = r.ReadByte() != 0;
                    clip.Hips = new Vector3[clip.Frames + 1];
                    clip.Turns = new Quaternion[(clip.Frames + 1) * n];
                    if (Packed) clip.Tongue = new float[clip.Frames + 1];
                    for (int f = 0, q = 0; f <= clip.Frames; f++)
                    {
                        clip.Hips[f] = V3(r);
                        if (Packed) clip.Tongue[f] = r.ReadSingle();
                        for (int b = 0; b < n; b++) clip.Turns[q++] = Turn(r);
                    }
                    Clips[clip.Name] = clip;
                    order.Add(clip);
                }

                if (!Packed)
                {
                    pictures = new byte[triangles.Length * 2][];
                    for (int i = 0; i < pictures.Length; i++) pictures[i] = r.ReadBytes(r.ReadInt32());
                }
                // Black mamba: the skin is stored with the mouth closed, this opens it
                opening = null;
                if (r.BaseStream.Position < r.BaseStream.Length && Packed)
                {
                    if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "OPEN") throw new Exception(file + " is damaged");
                    opening = new Vector3[count];
                    for (int i = 0; i < count; i++) opening[i] = V3(r);
                    foreach (Clip clip in order)
                    {
                        clip.Mouth = new float[clip.Frames + 1];
                        for (int f = 0; f <= clip.Frames; f++) clip.Mouth[f] = r.ReadSingle();
                    }
                }
                loaded = true;
            }
        }

        public Vector3 Place(int bone, Quaternion turn) { return turned[bone] ? turn * Places[bone] : Places[bone]; }

        // The body gets thicker from the ground up, the head stays as it is
        static float Thick(float z, float girth)
        {
            float back = Mathf.Clamp01((-0.07f - z) / 0.28f);
            return Mathf.Lerp(1f, girth, back * back * (3f - 2f * back));
        }

        Look Build(string skinName, float girth)
        {
            GameObject top = new GameObject("Swamp" + Name);
            top.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(top);
            Transform root = top.transform, skin = Child(root, "LOD"), origin = Child(root, "Origin");
            origin.tag = "E_BP_BipedRoot";
            Child(root, "IconTag").localPosition = Snake ? new Vector3(0f, 0.5f, 0.4f) : new Vector3(0f, 0.9f, 0.6f);

            // Bones, in the pose that the skin was made for
            Transform[] bones = new Transform[Bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i] = Child(parents[i] < 0 ? origin : bones[parents[i]], Bones[i]);
                bones[i].localRotation = turns[i];
                bones[i].localPosition = Place(i, turns[i]);
            }
            Matrix4x4[] binds = new Matrix4x4[bones.Length];
            for (int i = 0; i < bones.Length; i++) binds[i] = bones[i].worldToLocalMatrix * skin.localToWorldMatrix;

            Vector3[] body = points;
            if (Snake)
            {
                body = (Vector3[])points.Clone();
                for (int i = 0; i < body.Length; i++)
                {
                    float t = Thick(body[i].z, girth);
                    body[i] = new Vector3(body[i].x * t, body[i].y * t, body[i].z);
                }
            }
            Mesh mesh = Keep(new Mesh());
            mesh.name = "Swamp" + Name;
            mesh.vertices = body;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.boneWeights = weights;
            mesh.bindposes = binds;
            mesh.subMeshCount = triangles.Length;
            for (int s = 0; s < triangles.Length; s++) mesh.SetTriangles(triangles[s], s);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            if (opening != null) mesh.AddBlendShapeFrame("Open", 100f, opening, null, null);

            // Hitboxes. Config/physicsbodies.xml has to list the same bones
            foreach (Hitbox b in boxes)
            {
                bones[b.Bone].tag = b.Tag;
                BoxCollider box = bones[b.Bone].gameObject.AddComponent<BoxCollider>();
                box.center = b.Center;
                box.size = b.Size;
            }
            if (!Snake)
            {
                // Stops the player from walking through it
                Transform blocker = Child(root, "Collider");
                blocker.tag = "LargeEntityBlocker";
                blocker.gameObject.layer = 19;
                CapsuleCollider capsule = blocker.gameObject.AddComponent<CapsuleCollider>();
                capsule.direction = 2;
                capsule.center = new Vector3(0f, Blocker.x, Packed ? 0f : 0.2f);
                capsule.radius = Blocker.y;
                capsule.height = Blocker.z;
            }

            Material[] materials = new Material[triangles.Length];
            Material original;
            if (Fur)
            {
                original = DataLoader.LoadAsset<Material>(SwampModels.LeafMaterial);
                if (original == null) throw new Exception("no material, " + SwampModels.LeafMaterial + " not found");
            }
            else
            {
                GameObject donor = DataLoader.LoadAsset<GameObject>(DonorPrefab);
                Renderer donorSkin = donor == null ? null : donor.GetComponentInChildren<Renderer>(true);
                if (donorSkin == null) throw new Exception("no material, " + DonorPrefab + " not found");
                original = donorSkin.sharedMaterial;
            }
            string[] skins = skinName.Split(',');
            for (int i = 0; i < materials.Length; i++)
            {
                byte[] colours, bumps;
                if (Fur)
                {
                    materials[i] = FurMaterial(original, GroundTexture.Folder + skins[i].Trim(), i);
                    continue;
                }
                if (Snake && !skinName.Contains("/"))
                {
                    string folder = GroundTexture.Folder + "Snakes/";
                    colours = File.ReadAllBytes(folder + skins[i].Trim() + ".jpg");
                    bumps = File.ReadAllBytes(folder + (i == 0 ? "Snake_normal.jpg" : "Eyes_normal.jpg"));
                }
                else if (Packed)
                {
                    string file = GroundTexture.Folder + skins[i].Trim();
                    colours = File.ReadAllBytes(file + ".jpg");
                    string bump = file + "_normal.jpg";   // the horses share one
                    bumps = File.ReadAllBytes(File.Exists(bump) ? bump : Path.Combine(Path.GetDirectoryName(file), "normal.jpg"));
                }
                else
                {
                    colours = pictures[i * 2];
                    bumps = pictures[i * 2 + 1];
                }
                Material m = materials[i] = Keep(new Material(original));
                m.name = "Swamp" + Name + i;
                m.SetTexture("_MainTex", Picture(colours, false));
                m.SetTexture("_BumpMap", Picture(bumps, true));
                m.SetColor("_Color", Color.white);
                float shine = !Snake ? Gloss : i == 0 ? 0.2f : 0.5f;   // skin, scales, eyes
                m.SetColor("_SpecColor", new Color(shine, shine, shine, 1f));
                m.SetFloat("_Shininess", Snake ? 0.4f : 0.35f);
                if (i == Glow) Shine(m, bones[0]);
            }

            SkinnedMeshRenderer renderer = skin.gameObject.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = bones;
            renderer.rootBone = bones[0];
            if (Packed) renderer.quality = SkinQuality.Bone4;
            renderer.sharedMaterials = materials;
            renderer.localBounds = new Bounds(Vector3.zero, Vector3.one * (Snake ? 3.4f : 6f));

            Clip idle = Clips["Idle"];
            bones[0].localPosition = idle.Hips[0];
            for (int b = 0; b < bones.Length; b++) 
            {
                bones[b].localRotation = idle.Turns[b];
                if (b > 0) bones[b].localPosition = Place(b, idle.Turns[b]);
            }
            Look look = new Look { Prefab = root, Materials = materials, Mesh = mesh, Shaders = Array.ConvertAll(materials, m => m.shader.name) };
            Log.Out("[SwampsBiome] " + (Name + " " + skinName).Trim() + " ready: " + bones.Length + " bones, " + points.Length + " points, " + Clips.Count + " animations, shader " + string.Join(" + ", look.Shaders) + ", works " + materials[0].shader.isSupported);
            return look;
        }

        // The body, or thin cards with a picture of hair on them. Where the picture has no hair one sees through
        Material FurMaterial(Material leaf, string file, int part)
        {
            Material m = Keep(new Material(leaf));
            m.name = "Swamp" + Name + part;
            bool hair = File.Exists(file + ".png");
            Texture2D colours = Picture(File.ReadAllBytes(file + (hair ? ".png" : ".jpg")), false, hair);
            m.SetTexture("_MainTex", colours);
            string bump = file + "_normal.jpg";
            if (!hair && !File.Exists(bump)) bump = Path.Combine(Path.GetDirectoryName(file), Name + "_normal.jpg");   // the pandas share one
            m.SetTexture("_BumpMap", File.Exists(bump) ? Picture(File.ReadAllBytes(bump), true) : null);
            m.SetTextureScale("_MainTex", Vector2.one);
            m.SetTextureOffset("_MainTex", Vector2.zero);
            m.SetColor("_Color", Color.white);
            m.SetFloat("_Cutoff", 0.35f);
            m.SetFloat("_Glossiness", 0.85f);   // roughness in this shader
            m.SetFloat("_Metallic", 0f);
            return m;
        }

        // Bright in the dark too, and it throws some light around
        static void Shine(Material m, Transform bone)
        {
            Shader shader = Shader.Find("Legacy Shaders/Self-Illumin/Diffuse") ?? Shader.Find("Unlit/Texture");
            if (shader != null && shader.isSupported) m.shader = shader;
            else m.SetColor("_Color", new Color(2f, 2f, 2f, 1f));
            Light light = Child(bone, "Glow").gameObject.AddComponent<Light>();
            light.transform.position = bone.position + new Vector3(0f, 0.75f, 0.2f);
            light.type = LightType.Point;
            light.color = new Color(0.45f, 1f, 0.2f);
            light.range = 4f;
            light.intensity = 0.8f;
            light.shadows = LightShadows.None;
        }

        static Texture2D Picture(byte[] jpg, bool linear, bool compress = false)
        {
            Texture2D t = Keep(new Texture2D(2, 2, compress ? TextureFormat.RGBA32 : TextureFormat.RGB24, true, linear));
            if (!ImageConversion.LoadImage(t, jpg, false)) throw new Exception("a texture could not be read");
            t.wrapMode = TextureWrapMode.Repeat;
            t.anisoLevel = 4;
            if (compress) t.Compress(true);
            t.Apply(!compress, true);
            return t;
        }
    }

    // The Kind Panda is no danger to anybody: the player's turrets don't shoot at it
    public static class SwampFriendly
    {
        public static bool Is(Entity e)
        {
            EntityAlive alive = e as EntityAlive;
            EntityClass ec = alive == null ? null : alive.EntityClass;
            return ec != null && ec.Properties != null && ec.Properties.GetBool("SwampFriendly");
        }
    }

    [HarmonyPatch(typeof(AutoTurretFireController), "shouldIgnoreTarget")]
    public static class SwampFriendlyAutoTurret
    {
        public static void Postfix(Entity _target, ref bool __result) { if (!__result && SwampFriendly.Is(_target)) __result = true; }
    }

    [HarmonyPatch(typeof(MiniTurretFireController), "shouldIgnoreTarget")]
    public static class SwampFriendlyMiniTurret
    {
        public static void Postfix(Entity _target, ref bool __result) { if (!__result && SwampFriendly.Is(_target)) __result = true; }
    }

    [HarmonyPatch(typeof(EModelInstanceAssets), "Load")]
    public static class SwampAnimalModel
    {
        public static void Postfix(EModelInstanceAssets __instance, EntityClass _ec)
        {
            SwampAnimal kind = SwampAnimal.Of(_ec);
            if (kind != null) __instance.Mesh = kind.Prefab(_ec);
        }
    }

    [HarmonyPatch(typeof(EModelBase), "createAvatarController")]
    public static class SwampAnimalAnimator
    {
        public static bool Prefix(EModelBase __instance, EntityClass _ec)
        {
            if (SwampAnimal.Of(_ec) == null) return true;
            __instance.avatarController = __instance.gameObject.GetComponent<SwampAnimalController>() ?? __instance.gameObject.AddComponent<SwampAnimalController>();
            return false;
        }
    }

    // Without this they would be as tall as a human when they walk and swim
    [HarmonyPatch(typeof(Entity), "AddCharacterController")]
    public static class SwampAnimalSize
    {
        public static void Prefix(Entity __instance)
        {
            SwampAnimal kind = SwampAnimal.Of(__instance.entityClass);
            if (kind == null || __instance.PhysicsTransform == null) return;
            CapsuleCollider capsule = __instance.PhysicsTransform.GetComponent<CapsuleCollider>();
            if (capsule == null) capsule = __instance.PhysicsTransform.gameObject.AddComponent<CapsuleCollider>();
            capsule.radius = kind.Radius;
            capsule.height = kind.Height;
            capsule.center = new Vector3(0f, kind.Height * 0.5f, 0f);
        }
    }

    // The game lets an animal without root motion walk where its nose points. The nose turns slower than the path does, so a fast
    // animal went past every point of its path and kept running circles around it. These go straight to the point instead, like
    // the game's own animals, while the body turns along
    [HarmonyPatch(typeof(EntityMoveHelper), "UpdateMoveHelper")]
    public static class SwampAnimalSteering
    {
        public static void Postfix(EntityMoveHelper __instance)
        {
            EntityAlive entity = __instance.entity;
            if (!__instance.IsActive || entity == null || entity.RootMotion || entity.Jumping || entity.moveDirection == Vector3.zero) return;
            if (SwampAnimal.Of(entity.entityClass) == null) return;
            Vector3 way = (__instance.isTempMove ? __instance.tempMoveToPos : __instance.moveToPos) - entity.position;
            way.y = 0f;
            if (__instance.SideStepAngle != 0f || way.sqrMagnitude > 0.4225f)
            {
                float turn = (__instance.moveToDir + __instance.SideStepAngle) * Mathf.Deg2Rad;
                way = new Vector3(Mathf.Sin(turn), 0f, Mathf.Cos(turn));
            }
            else if (way.sqrMagnitude < 0.0001f) return;
            entity.moveDirection = way.normalized;
            entity.isMoveDirAbsolute = true;
        }
    }

    // Takes the place of the game's animator
    public class SwampAnimalController : AvatarController
    {
        SwampAnimal kind;
        bool coils;
        Transform model, stand;
        Transform[] bones;
        Quaternion[] from;          // the pose at the start of the current clip, to blend from
        Vector3 fromHips, hips;
        float fromTongue = 1f, fromMouth, mouth;
        SkinnedMeshRenderer face;   // black mamba: its mouth
        int prop = -1;
        SwampAnimal.Pastime pastime;
        float pastimeEnds, nextPastime;
        SwampAnimal.Clip clip;
        float time, blend, blendLength, speed, turning, lastYaw;
        Vector3 lastPlace;
        bool dead, swimming, placed, visible = true;

        const int Feelers = 7;      // snake: the ground is felt at this many places along the body
        const float Tail = -1.15f, Reach = 2.2f;
        readonly float[] ground = new float[Feelers], groundNow = new float[Feelers];
        float nextFeel;
        bool felt;
        Vector3[] lifted;

        public override void SwitchModelAndView(string _modelName, bool _bFPV, bool _bMale)
        {
            Transform t = entity.emodel.GetModelTransform();
            kind = SwampAnimal.Of(entity.entityClass);
            if (t == null || t == model || kind == null || kind.Bones == null) return;
            Transform origin = t.Find("Origin");
            if (origin == null) return;
            Dictionary<string, Transform> found = new Dictionary<string, Transform>();
            foreach (Transform b in origin.GetComponentsInChildren<Transform>(true)) found[b.name] = b;
            bones = new Transform[kind.Bones.Length];
            for (int i = 0; i < bones.Length; i++) bones[i] = found[kind.Bones[i]];
            from = new Quaternion[bones.Length];
            lifted = new Vector3[bones.Length];
            face = kind.Opens ? t.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
            prop = kind.Prop == null ? -1 : Array.IndexOf(kind.Bones, kind.Prop);
            pastime = null;
            nextPastime = Time.time + UnityEngine.Random.Range(4f, 25f);
            coils = kind.Snake && SwampAnimal.Coils(entity.entityClass);
            felt = false;
            model = t;
            stand = origin;
            dead = entity.IsDead();
            clip = null;
            Play(dead ? "Death" : Rest, 0f);
            if (dead) time = clip.Length;
        }

        string Rest { get { return coils ? "IdleCoil" : "Idle"; } }
        bool Coiled { get { return clip != null && clip.Name.EndsWith("Coil"); } }
        bool Biting { get { return clip != null && clip.Name.StartsWith("Bite"); } }
        bool Hurting { get { return clip != null && clip.Name.StartsWith("GetHit"); } }

        void Play(string name, float fade)
        {
            SwampAnimal.Clip next;
            if (bones == null || !kind.Clips.TryGetValue(name, out next)) return;
            for (int i = 0; i < bones.Length; i++) from[i] = bones[i].localRotation;
            fromHips = hips;
            fromMouth = mouth;
            if (kind.Snake) fromTongue = bones[kind.Tongue].localScale.x;
            clip = next;
            time = 0f;
            blend = 0f;
            blendLength = fade;
        }

        bool Playing(string name) { return clip != null && clip.Name == name; }

        void Loop(string name, float fade)
        {
            if (!Playing(name)) Play(name, pastime != null && Playing(pastime.Clip) ? Mathf.Max(fade, 0.5f) : fade);   // it has to get up first
        }

        // Nobody around: a panda sits down and eats, a mamba coils up
        void Relax(string rest, float fade)
        {
            if (kind.Threat != null && entity.GetAttackTarget() != null)
            {
                pastime = null;
                nextPastime = Time.time + 20f;
                Loop(kind.Threat, 0.35f);
                return;
            }
            if (pastime != null && Time.time > pastimeEnds)
            {
                Loop(rest, 0.8f);
                pastime = null;
                nextPastime = Time.time + UnityEngine.Random.Range(10f, 35f);
            }
            if (pastime == null && Time.time > nextPastime && kind.Pastimes.Length > 0 && Playing(rest))
            {
                if (entity.GetAttackTarget() != null || entity.GetRevengeTarget() != null) nextPastime = Time.time + 15f;
                else
                {
                    float dice = UnityEngine.Random.value;
                    foreach (SwampAnimal.Pastime p in kind.Pastimes)
                    {
                        pastime = p;
                        if ((dice -= p.Share) < 0f) break;
                    }
                    pastimeEnds = Time.time + UnityEngine.Random.Range(pastime.Least, pastime.Most);
                }
            }
            if (pastime != null) Loop(pastime.Clip, 0.8f);
            else Loop(rest, fade);
        }

        // It moves: whatever it was doing is over
        void Up()
        {
            if (pastime == null || Playing(pastime.Clip)) return;
            pastime = null;
            nextPastime = Time.time + UnityEngine.Random.Range(8f, 30f);
        }

        void Die()
        {
            dead = true;
            string name = Coiled ? "DeathCoil" : Playing("Run") && kind.Clips.ContainsKey("DeathRun") ? "DeathRun" : "Death";
            Play(name, 0.1f);
        }

        public override void Update()
        {
            base.Update();
            if (bones == null || clip == null || model == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            Measure(dt);
            if (kind.Snake || kind.Tilts) Feel(dt);
            if (entity.IsDead() != dead)
            {
                if (!dead) Die();
                else dead = false;
            }

            float rate = 1f;
            bool busy = (Biting || Hurting) && time < clip.Length;
            if (!dead && !busy) rate = kind.Snake ? Slither() : Step();
            if (electrocuteTime > 0.3f && !dead) rate = 0f;

            Up();
            time += dt * rate;
            blend += dt;
            if (clip.Loop) time = Mathf.Repeat(time, clip.Length);
            else if (time > clip.Length) time = clip.Length;
        }

        float Step()
        {
            if (swimming || entity.isSwimming)
            {
                Loop("Swim", 0.3f);
                return Mathf.Clamp(0.55f + speed * 0.5f, 0.55f, 1.8f);
            }
            if (speed > (Playing("Run") ? kind.RunUntil : kind.RunFrom))
            {
                Loop("Run", 0.18f);
                return Mathf.Clamp(speed / kind.RunSpeed, kind.SlowestRun, 2.2f);
            }
            if (speed > (Playing("Walk") ? 0.05f : 0.1f) || turning > 40f)
            {
                Loop("Walk", 0.2f);
                return Mathf.Clamp(speed / kind.WalkSpeed, 0.6f, 2.2f);
            }
            Relax("Idle", 0.35f);
            return 1f;
        }

        // It swims the same way as it crawls
        float Slither()
        {
            bool swims = swimming || entity.isSwimming;
            if (swims || speed > (Playing("Walk") ? 0.04f : 0.1f) || turning > 40f)
            {
                if (swims && kind.Clips.ContainsKey("Swim"))
                {
                    Loop("Swim", 0.3f);
                    return Mathf.Clamp(speed, 0.8f, 3f);
                }
                if (kind.RunFrom > 0f && speed > (Playing("Run") ? kind.RunUntil : kind.RunFrom))
                {
                    Loop("Run", 0.25f);
                    return Mathf.Clamp(speed / (kind.RunSpeed * Size), kind.SlowestRun, 4f);
                }
                Loop("Walk", Coiled ? 0.45f : 0.3f);
                return Mathf.Clamp(speed / (kind.WalkSpeed * Size), swims ? 0.8f : 0.6f, 4f);
            }
            Relax(Rest, coils ? 0.7f : 0.45f);
            return 1f;
        }

        float Size { get { return Mathf.Max(0.1f, model.lossyScale.y); } }

        // The speed over the ground, whatever moves the animal
        void Measure(float dt)
        {
            Vector3 place = entity.transform.position + Origin.position;
            float yaw = entity.transform.eulerAngles.y;
            if (placed)
            {
                Vector3 moved = place - lastPlace;
                moved.y = 0f;
                float now = moved.magnitude / dt, turn = Mathf.Abs(Mathf.DeltaAngle(lastYaw, yaw)) / dt, share = 1f - Mathf.Exp(-9f * dt);
                if (now > 25f) now = 0f;   // teleported
                speed += (now - speed) * share;
                turning += (Mathf.Min(turn, 400f) - turning) * share;
            }
            placed = true;
            lastPlace = place;
            lastYaw = yaw;
        }

        // Snake: how much higher or lower the ground is along the body than under the middle
        void Feel(float dt)
        {
            if (Time.time >= nextFeel && (visible || !felt))
            {
                nextFeel = Time.time + 0.12f;
                float size = Size, above = 0.45f + 0.3f * size;
                Vector3 middle = model.position, ahead = model.forward;
                bool swims = !dead && (swimming || entity.isSwimming);
                for (int i = 0; i < Feelers; i++)
                {
                    Vector3 place = middle + ahead * ((Tail + Reach * i / (Feelers - 1f)) * size * kind.Span);
                    RaycastHit hit;
                    groundNow[i] = 0f;
                    if (!swims && Physics.Raycast(place + Vector3.up * above, Vector3.down, out hit, above + 0.9f * size, 1073807360)) groundNow[i] = hit.point.y - middle.y;
                }
            }
            float share = felt ? 1f - Mathf.Exp(-8f * dt) : 1f;
            felt = true;
            for (int i = 0; i < Feelers; i++) ground[i] += (groundNow[i] - ground[i]) * share;
        }

        public void LateUpdate()
        {
            if (bones == null || clip == null || model == null || (!visible && !dead && !Biting)) return;
            float at = time * 30f;
            int a = Mathf.Clamp((int)at, 0, clip.Frames), b = Mathf.Min(a + 1, clip.Frames), n = bones.Length;
            float between = at - a, share = blendLength <= 0f ? 1f : Mathf.Clamp01(blend / blendLength);
            share = share * share * (3f - 2f * share);
            hips = Vector3.LerpUnclamped(clip.Hips[a], clip.Hips[b], between);
            if (share < 1f) hips = Vector3.LerpUnclamped(fromHips, hips, share);
            bones[0].localPosition = hips;
            for (int i = 0; i < n; i++)
            {
                Quaternion q = Quaternion.SlerpUnclamped(clip.Turns[a * n + i], clip.Turns[b * n + i], between);
                bones[i].localRotation = share >= 1f ? q : Quaternion.Slerp(from[i], q, share);
            }
            if (kind.Tilts) Lean();
            if (prop >= 0) bones[prop].localScale = clip.Name == kind.PropClip && share > 0.6f ? Vector3.one : Vector3.zero;
            if (face != null && clip.Mouth != null)
            {
                mouth = Mathf.LerpUnclamped(clip.Mouth[a], clip.Mouth[b], between);
                if (share < 1f) mouth = Mathf.Lerp(fromMouth, mouth, share);
                face.SetBlendShapeWeight(0, mouth * 100f);
            }
            if (kind.Snake) LayDown(Mathf.Lerp(fromTongue, Mathf.LerpUnclamped(clip.Tongue[a], clip.Tongue[b], between), share));
        }

        void Lean()
        {
            float front = (ground[4] + ground[5]) * 0.5f, back = (ground[1] + ground[2]) * 0.5f, apart = Reach * 3f / (Feelers - 1f) * Size * kind.Span;
            float up = Mathf.Clamp(Mathf.Atan2(front - back, apart) * Mathf.Rad2Deg, -35f, 35f);
            stand.localRotation = Quaternion.Euler(-up, 0f, 0f);
            stand.localPosition = new Vector3(0f, Mathf.Clamp((front + back) * 0.5f, -0.25f, 0.25f), 0f);
        }

        // Every bone goes up or down with the ground below it. The tongue goes with the head
        void LayDown(float tongue)
        {
            bones[kind.Tongue].localScale = kind.Opens ? Vector3.one * Mathf.Max(tongue, 0.01f) : new Vector3(tongue, 1f, 1f);
            for (int i = 1; i < kind.Tongue; i++) bones[i].localPosition = kind.Place(i, bones[i].localRotation);
            Vector3 middle = model.position, ahead = model.forward;
            float size = Size;
            for (int i = 0; i < kind.Tongue; i++)
            {
                Vector3 p = bones[i].position;
                float where = Mathf.Clamp((Vector3.Dot(p - middle, ahead) / size - Tail) / Reach * (Feelers - 1), 0f, Feelers - 1.001f);
                int k = (int)where;
                p.y += Mathf.Lerp(ground[k], ground[k + 1], where - k);
                lifted[i] = p;
            }
            for (int i = 0; i < kind.Tongue; i++) bones[i].position = lifted[i];
        }

        // A dog that comes running jumps at you, a bison rams you without slowing down
        string PickBite()
        {
            if (Coiled) return "BiteCoil";
            if (speed > kind.RunUntil && kind.Clips.ContainsKey("BiteLeap")) return "BiteLeap";
            return kind.Bites[UnityEngine.Random.Range(0, kind.Bites.Length)];
        }

        // The base class needs an animator for these. The ones that matter are passed on to the other players
        public override void _setTrigger(int _pid, bool _netsync = true)
        {
            bool snake = kind != null && kind.Snake;
            if (_pid == attackTriggerHash) { if (!dead && kind != null) Play(PickBite(), snake ? 0.15f : 0.08f); }
            else if (_pid == painTriggerHash) { if (!dead && kind != null && !IsAnimationAttackPlaying()) Play(kind.Hits[UnityEngine.Random.Range(0, kind.Hits.Length)], snake ? 0.14f : 0.06f); }
            else return;
            if (!entity.isEntityRemote && _netsync) changedAnimationParameters.Add(new AnimParamData(_pid, AnimParamData.ValueTypes.Trigger, true));
        }

        public override void SetDataFloat(DataTypes _type, float _value, bool _netsync = true) { }
        public override string GetParameterName(int _nameHash) { return "?"; }

        public override void StartAnimationAttack() { _setTrigger(attackTriggerHash); }
        public override bool IsAnimationAttackPlaying() { return Biting && time < clip.Length - 0.05f; }
        public override bool IsAttackImpact() { return !Biting || time >= kind.Snap; }

        public override void StartAnimationHit(EnumBodyPartHit _bodyPart, int _dir, int _hitDamage, bool _criticalHit, int _movementState, float _random, float _duration)
        {
            _setTrigger(painTriggerHash);
        }

        public override bool IsAnimationHitRunning() { return Hurting && time < 0.3f; }

        public override void StartDeathAnimation(EnumBodyPartHit _bodyPart, int _movementState, float _random)
        {
            if (!dead) Die();
        }

        public override void SetAlive() { dead = entity.IsDead(); }
        public override void SetSwim(bool _enable) { swimming = _enable; }
        public override Transform GetActiveModelRoot() { return model; }

        public override void SetVisible(bool _b)
        {
            visible = _b;
            if (model == null) return;
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true)) r.enabled = _b;
        }
    }
}
