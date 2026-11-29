using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Emberwatch
{
    /// <summary>
    /// 兵团渲染器。
    /// 每个格位上的"一支部队"实际绘制成一个由若干士兵组成的方阵，
    /// 敌人在模拟层是单个个体，视觉上同样展开成一支小队。
    ///
    /// 所有士兵网格在初始化时烘焙成单一网格（顶点色），运行时用
    /// Graphics.DrawMeshInstanced 批量提交，几百个士兵也只有个位数 Draw Call。
    /// </summary>
    public sealed class CrowdArt : System.IDisposable
    {
        private const int MaxInstancesPerBatch = 1023;

        // 士兵网格本身约 0.6 世界单位高；乘上这个系数后单个士兵约 1.5 单位，
        // 在正交俯视下才有清晰的轮廓，同时一个兵团能铺满一个格位。
        private const float SoldierScale = 1.85f;

        private readonly Transform root;
        private readonly List<Object> owned = new List<Object>();
        private readonly Dictionary<int, Variant> variants = new Dictionary<int, Variant>();
        private readonly Dictionary<int, Texture2D> portraits = new Dictionary<int, Texture2D>();
        private readonly Dictionary<int, List<Matrix4x4>> batches = new Dictionary<int, List<Matrix4x4>>();
        private readonly List<int> activeKeys = new List<int>();
        private Material material;
        private Balance roster;

        private sealed class Variant
        {
            public Mesh mesh;
            public float height;
        }

        public CrowdArt(Transform parent)
        {
            root = parent;
            Shader shader = Resources.Load<Shader>("ToonCrowd");
            if (shader == null)
                shader = Shader.Find("Standard");
            material = new Material(shader) { name = "Regiment uniform", enableInstancing = true };
            material.SetFloat("_Ambient", 0.34f);
            material.SetFloat("_RimPower", 2.4f);
        }

        public void SetRoster(Balance balance)
        {
            roster = balance;
            foreach (Variant variant in variants.Values)
            {
                if (variant.mesh != null)
                    Object.Destroy(variant.mesh);
            }
            variants.Clear();
            portraits.Clear();

            for (int unit = 0; unit < balance.units.Length; unit++)
            {
                string body = UnitRules.BodyFor(balance.units[unit]);
                Color tint = TintColor(balance.units[unit].tint);
                for (int rank = 1; rank <= RunState.MaxRank; rank++)
                    variants[FriendlyKey(unit, rank)] = new Variant
                    {
                        mesh = Own(BuildFriendly(body, tint, rank)),
                        height = body == UnitRules.BodySiege ? 0.62f : 0.72f
                    };
            }

            foreach (EnemyKind kind in System.Enum.GetValues(typeof(EnemyKind)))
                variants[EnemyKey(kind)] = new Variant { mesh = Own(BuildEnemy(kind)), height = EnemyHeight(kind) };

            if (variants.Count > 0)
            {
                Variant probe = variants[FriendlyKey(0, 1)];
                Debug.Log($"CrowdArt roster: variants={variants.Count} " +
                          $"probeVerts={probe.mesh.vertexCount} probeTris={probe.mesh.triangles.Length / 3} " +
                          $"bounds={probe.mesh.bounds.size}");


            }
        }

        public static int FriendlyKey(int unitIndex, int rank) => unitIndex * 4 + Mathf.Clamp(rank, 1, 3);

        public static int EnemyKey(EnemyKind kind) => 1000 + (int)kind;

        private static float EnemyHeight(EnemyKind kind)
        {
            switch (kind)
            {
                case EnemyKind.Brute: return 1.02f;
                case EnemyKind.Splitter: return 0.82f;
                case EnemyKind.Volatile: return 0.66f;
                default: return 0.70f;
            }
        }

        /// <summary>每个兵团/小队一次绘制调用，内部展开成方阵。</summary>
        public void DrawRegiment(int variantKey, Vector3 center, Quaternion facing, int count, int seed, float spread)
        {
            if (!variants.TryGetValue(variantKey, out Variant variant))
            {
                if (Time.frameCount % 90 == 0)
                    Debug.LogWarning($"CrowdArt key miss: {variantKey} (variants={variants.Count})");
                return;
            }
            if (count <= 0)
            {
                if (Time.frameCount % 90 == 0)
                    Debug.LogWarning($"CrowdArt empty regiment: {variantKey}");
                return;
            }

            float scale = variant.height * SoldierScale;
            int files = Mathf.CeilToInt(Mathf.Sqrt(count * 1.6f));
            int ranks = Mathf.CeilToInt(count / (float)files);
            var random = new System.Random(seed);

            for (int i = 0; i < count; i++)
            {
                int file = i % files;
                int rank = i / files;
                float x = (file - (files - 1) * 0.5f) * spread;
                float z = (rank - (ranks - 1) * 0.5f) * spread * 0.82f;
                // 轻微散乱，避免整齐得像棋盘
                x += ((float)random.NextDouble() - 0.5f) * spread * 0.22f;
                z += ((float)random.NextDouble() - 0.5f) * spread * 0.22f;
                Vector3 offset = facing * new Vector3(x, 0f, z);
                float bob = Mathf.Sin(Time.time * 2.4f + i * 1.7f + seed) * 0.012f;
                float yaw = facing.eulerAngles.y + ((float)random.NextDouble() - 0.5f) * 18f;
                Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
                float squash = 0.94f + (float)random.NextDouble() * 0.12f;
                Add(variantKey, center + offset + Vector3.up * bob, rotation, scale * squash);
            }
        }

        private void Add(int key, Vector3 position, Quaternion rotation, float scale)
        {
            if (!batches.TryGetValue(key, out List<Matrix4x4> list))
            {
                list = new List<Matrix4x4>(64);
                batches[key] = list;
            }
            // 批次列表会在 Flush 后保留并复用，因此必须按"本帧是否已登记"判断，
            // 不能只在新建列表时登记，否则从第二帧起就再也画不出人。
            if (list.Count == 0)
                activeKeys.Add(key);
            list.Add(Matrix4x4.TRS(position, rotation, Vector3.one * scale));
        }

        /// <summary>把本帧累积的士兵全部提交，然后清空批次。</summary>
        public void Flush()
        {
            int total = 0;
            foreach (int key in activeKeys)
            {
                List<Matrix4x4> list = batches[key];
                Variant variant = variants[key];
                total += list.Count;
                // 注意：本工程的 ToonCrowd 着色器在 RenderMeshInstanced 下不出图
                // （已确认网格与材质本身正常），因此暂用逐士兵 RenderMesh。
                // 单帧约 150 个 Draw Call，百人级没问题；千人级需要再攻实例化。
                for (int i = 0; i < list.Count; i++)
                {
                    var renderParams = new RenderParams(material)
                    {
                        worldBounds = new Bounds(list[i].GetColumn(3), Vector3.one * 4f),
                        shadowCastingMode = ShadowCastingMode.On,
                        receiveShadows = true
                    };
                    Graphics.RenderMesh(renderParams, variant.mesh, 0, list[i]);
                }
                list.Clear();
            }
            activeKeys.Clear();

            if (Time.frameCount % 300 == 0 && total > 0)
                Debug.Log($"CrowdArt flush: soldiers={total}");
        }

        public Texture2D Portrait(int unitIndex)
        {
            int key = FriendlyKey(unitIndex, 1);
            if (portraits.TryGetValue(unitIndex, out Texture2D cached))
                return cached;
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return null;
            if (!variants.TryGetValue(key, out Variant variant))
                return null;

            const int width = 192;
            const int height = 128;
            Vector3 origin = new Vector3(256f, 0f, 256f);
            var model = new GameObject("Card illustration model");
            model.transform.position = origin;
            model.AddComponent<MeshFilter>().sharedMesh = variant.mesh;
            var renderer = model.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;

            var cameraObject = new GameObject("Card illustration camera");
            Camera illustration = cameraObject.AddComponent<Camera>();
            illustration.enabled = false;
            illustration.orthographic = true;
            illustration.orthographicSize = variant.height * 0.62f;
            illustration.farClipPlane = 20f;
            illustration.allowHDR = false;
            illustration.clearFlags = CameraClearFlags.SolidColor;
            illustration.backgroundColor = Color.clear;
            illustration.transform.position = origin + new Vector3(1.5f, 1.15f, 2.4f);
            illustration.transform.LookAt(origin + Vector3.up * variant.height * 0.5f);

            RenderTexture target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            try
            {
                illustration.targetTexture = target;
                illustration.Render();
                RenderTexture.active = target;
                Texture2D portrait = Own(new Texture2D(width, height, TextureFormat.RGBA32, false));
                portrait.name = "Regiment portrait " + unitIndex;
                portrait.wrapMode = TextureWrapMode.Clamp;
                portrait.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                portrait.Apply(false, true);
                portraits[unitIndex] = portrait;
                return portrait;
            }
            finally
            {
                illustration.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(model);
                Object.Destroy(cameraObject);
            }
        }

        public void Dispose()
        {
            foreach (Variant variant in variants.Values)
            {
                if (variant.mesh != null)
                    Object.Destroy(variant.mesh);
            }
            variants.Clear();
            foreach (Object asset in owned)
            {
                if (asset != null)
                    Object.Destroy(asset);
            }
            owned.Clear();
            batches.Clear();
            activeKeys.Clear();
            if (material != null)
                Object.Destroy(material);
            material = null;
            if (root != null)
            {
                // 仅清理本组件创建的对象，不触碰场景
            }
        }

        private T Own<T>(T asset) where T : Object
        {
            owned.Add(asset);
            return asset;
        }

        // ─── 造型 ───────────────────────────────────────────────

        private static Mesh BuildFriendly(string body, Color tint, int rank)
        {
            var builder = new MeshBuilder();
            Color cloth = tint;
            Color dark = new Color32(37, 52, 61, 255);
            Color steel = new Color32(154, 177, 175, 255);
            Color gold = new Color32(222, 165, 82, 255);
            Color skin = new Color32(201, 140, 104, 255);

            switch (body)
            {
                case UnitRules.BodyRanger:
                    // 弓手：斗篷 + 弓
                    builder.AddPrism(new Vector3(0f, 0.30f, 0f), new Vector3(0.26f, 0.44f, 0.22f), cloth, 6, 0.78f);
                    builder.AddGem(new Vector3(0f, 0.54f, 0.01f), new Vector3(0.16f, 0.17f, 0.16f), skin);
                    builder.AddPrism(new Vector3(0f, 0.62f, 0f), new Vector3(0.19f, 0.11f, 0.19f), cloth, 6, 0.8f);
                    builder.AddRod(new Vector3(0.14f, 0.28f, 0.10f), new Vector3(0.20f, 0.66f, 0.16f), 0.03f, gold);
                    break;
                case UnitRules.BodySiege:
                    // 器械：车架 + 炮管 + 轮
                    builder.AddBox(new Vector3(0f, 0.16f, 0f), new Vector3(0.46f, 0.12f, 0.46f), new Color32(88, 61, 49, 255));
                    for (int side = -1; side <= 1; side += 2)
                        builder.AddPrism(new Vector3(side * 0.21f, 0.12f, 0f), new Vector3(0.16f, 0.16f, 0.16f),
                            dark, 6, 1f, Quaternion.Euler(0f, 0f, 90f));
                    builder.AddRod(new Vector3(0f, 0.24f, -0.10f), new Vector3(0f, 0.42f, 0.20f), 0.13f, dark);
                    builder.AddPrism(new Vector3(0f, 0.24f, -0.02f), new Vector3(0.24f, 0.14f, 0.26f), cloth, 4, 1f);
                    break;
                case UnitRules.BodyCaster:
                    // 施法者：长袍 + 兜帽 + 法杖
                    builder.AddPrism(new Vector3(0f, 0.28f, 0f), new Vector3(0.30f, 0.46f, 0.26f), dark, 6, 0.46f);
                    builder.AddPrism(new Vector3(0f, 0.50f, 0f), new Vector3(0.22f, 0.18f, 0.20f), cloth, 6, 0.72f);
                    builder.AddRod(new Vector3(0.12f, 0.10f, 0.06f), new Vector3(0.16f, 0.62f, 0.10f), 0.025f,
                        new Color32(222, 165, 82, 255));
                    builder.AddGem(new Vector3(0.16f, 0.66f, 0.10f), new Vector3(0.10f, 0.12f, 0.10f), cloth);
                    break;
                default:
                    // 步兵：躯干 + 头 + 盾 + 矛
                    builder.AddBox(new Vector3(0f, 0.14f, 0f), new Vector3(0.17f, 0.26f, 0.15f), dark);
                    builder.AddPrism(new Vector3(0f, 0.36f, 0f), new Vector3(0.30f, 0.30f, 0.24f), cloth, 6, 0.74f);
                    builder.AddGem(new Vector3(0f, 0.56f, 0.01f), new Vector3(0.15f, 0.16f, 0.15f), skin);
                    builder.AddBox(new Vector3(-0.15f, 0.34f, 0.10f), new Vector3(0.16f, 0.24f, 0.04f), steel,
                        Quaternion.Euler(0f, -12f, 0f));
                    builder.AddRod(new Vector3(0.15f, 0.12f, 0.02f), new Vector3(0.20f, 0.62f, 0.06f), 0.026f, gold);
                    break;
            }

            // 阶位标识：肩部的金色小方块，一阶一块
            for (int pip = 0; pip < rank - 1; pip++)
                builder.AddBox(new Vector3((pip - 0.25f) * 0.11f, 0.47f, -0.11f),
                    new Vector3(0.055f, 0.055f, 0.055f), gold);

            return builder.Build("Regiment soldier");
        }

        private static Mesh BuildEnemy(EnemyKind kind)
        {
            var builder = new MeshBuilder();
            Color hide = new Color32(121, 71, 54, 255);
            Color cloth = new Color32(178, 71, 52, 255);
            Color deadSkin = new Color32(162, 165, 116, 255);
            Color ember = new Color32(244, 113, 52, 255);
            Color bone = new Color32(225, 207, 159, 255);

            // 所有敌人共用的躯干，再按种类加特征
            builder.AddBox(new Vector3(-0.09f, 0.12f, 0.03f), new Vector3(0.10f, 0.24f, 0.13f), hide);
            builder.AddBox(new Vector3(0.09f, 0.12f, -0.02f), new Vector3(0.10f, 0.24f, 0.13f), hide);
            builder.AddPrism(new Vector3(0f, 0.36f, 0f), new Vector3(0.29f, 0.30f, 0.25f), cloth, 6, 0.76f);
            builder.AddGem(new Vector3(0f, 0.58f, -0.04f), new Vector3(0.17f, 0.17f, 0.17f), deadSkin);
            builder.AddRod(new Vector3(-0.13f, 0.44f, -0.02f), new Vector3(-0.20f, 0.30f, -0.16f), 0.06f, deadSkin);
            builder.AddRod(new Vector3(0.13f, 0.44f, -0.02f), new Vector3(0.20f, 0.30f, -0.16f), 0.06f, deadSkin);

            switch (kind)
            {
                case EnemyKind.Brute:
                    builder.AddGem(new Vector3(-0.16f, 0.46f, 0f), new Vector3(0.17f, 0.17f, 0.19f), new Color32(50, 62, 67, 255));
                    builder.AddGem(new Vector3(0.16f, 0.46f, 0f), new Vector3(0.17f, 0.17f, 0.19f), new Color32(50, 62, 67, 255));
                    builder.AddRod(new Vector3(-0.07f, 0.64f, -0.05f), new Vector3(-0.17f, 0.86f, -0.10f), 0.07f, bone);
                    builder.AddRod(new Vector3(0.07f, 0.64f, -0.05f), new Vector3(0.17f, 0.86f, -0.10f), 0.07f, bone);
                    builder.AddGem(new Vector3(0f, 0.40f, -0.16f), new Vector3(0.14f, 0.16f, 0.09f), ember);
                    break;
                case EnemyKind.Charger:
                    builder.AddPrism(new Vector3(0f, 0.20f, -0.12f), new Vector3(0.42f, 0.24f, 0.46f), hide, 6, 0.9f);
                    builder.AddPrism(new Vector3(0f, 0.42f, -0.22f), new Vector3(0.12f, 0.22f, 0.26f), ember, 6, 0.05f,
                        Quaternion.Euler(-20f, 0f, 0f));
                    break;
                case EnemyKind.Volatile:
                    builder.AddGem(new Vector3(0f, 0.30f, 0.10f), new Vector3(0.40f, 0.38f, 0.34f), ember);
                    builder.AddGem(new Vector3(0f, 0.30f, 0.16f), new Vector3(0.24f, 0.24f, 0.20f), new Color32(255, 204, 108, 255));
                    break;
                case EnemyKind.Splitter:
                    builder.AddGem(new Vector3(-0.18f, 0.32f, -0.02f), new Vector3(0.18f, 0.20f, 0.18f), deadSkin);
                    builder.AddGem(new Vector3(0.18f, 0.32f, -0.02f), new Vector3(0.18f, 0.20f, 0.18f), deadSkin);
                    break;
                case EnemyKind.Spitter:
                    builder.AddPrism(new Vector3(0f, 0.66f, 0f), new Vector3(0.22f, 0.26f, 0.22f), new Color32(37, 52, 61, 255), 6, 0.3f);
                    builder.AddRod(new Vector3(0.16f, 0.16f, 0.10f), new Vector3(0.20f, 0.56f, 0.14f), 0.03f,
                        new Color32(222, 165, 82, 255));
                    builder.AddGem(new Vector3(0.20f, 0.60f, 0.14f), new Vector3(0.09f, 0.11f, 0.09f), ember);
                    break;
            }

            return builder.Build("Mire fighter " + kind);
        }

        private static Color TintColor(string tint)
        {
            switch (tint)
            {
                case "ochre": return new Color32(0xC3, 0x8B, 0x48, 255);
                case "vermilion": return new Color32(0xC8, 0x66, 0x36, 255);
                case "ivory": return new Color32(0xE1, 0xCF, 0x9F, 255);
                case "mint": return new Color32(0x83, 0xD5, 0xBC, 255);
                case "violet": return new Color32(0xB8, 0xA0, 0xDF, 255);
                default: return new Color32(0x35, 0x9D, 0x94, 255);
            }
        }
    }
}







