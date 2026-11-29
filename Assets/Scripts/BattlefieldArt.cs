using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Emberwatch
{
    public sealed class BattlefieldArt : System.IDisposable
    {
        private const float LaneSpacing = 2.25f;
        private const float Entrance = 10f;
        private const float Gate = -8.2f;
        private readonly Transform root;
        private readonly List<Object> artAssets = new List<Object>();
        private readonly Mesh box;
        private readonly Mesh hex;
        private readonly Mesh cone;
        private readonly Mesh taper;
        private readonly Mesh gem;
        private readonly Material water;
        private readonly Material grass;
        private readonly Material moss;
        private readonly Material darkGrass;
        private readonly Material earth;
        private readonly Material path;
        private readonly Material stone;
        private readonly Material stoneLight;
        private readonly Material darkStone;
        private readonly Material tileRim;
        private readonly Material tileFace;
        private readonly Material wood;
        private readonly Material teal;
        private readonly Material ochre;
        private readonly Material vermilion;
        private readonly Material gold;
        private readonly Material steel;
        private readonly Material ivory;
        private readonly Material clothDark;
        private readonly Material skin;
        private readonly Material deadSkin;
        private readonly Material rust;
        private readonly Material fire;
        private readonly Material spark;
        private readonly Material cyan;
        private readonly Material warCloth;
        private readonly Material enemyGlow;
        private readonly Material mint;
        private readonly Material violet;
        private readonly Dictionary<int, Texture2D> portraits = new Dictionary<int, Texture2D>();
        private readonly Dictionary<string, Material> tintMaterials = new Dictionary<string, Material>();
        private string[] bodyLookup;
        private string[] tintLookup;
        private Shader shaderCache;

        private static readonly UnitTint[] TintTable =
        {
            new UnitTint("teal", 0x359D94),
            new UnitTint("ochre", 0xC38B48),
            new UnitTint("vermilion", 0xC86636),
            new UnitTint("ivory", 0xE1CF9F),
            new UnitTint("mint", 0x83D5BC),
            new UnitTint("violet", 0xB8A0DF)
        };

        private readonly struct UnitTint
        {
            public readonly string id;
            public readonly int rgb;

            public UnitTint(string id, int rgb)
            {
                this.id = id;
                this.rgb = rgb;
            }
        }

        public Camera Camera { get; }

        /// <summary>镜头未震动时的位置，表现层每帧以此为基础叠加抖动。</summary>
        public Vector3 CameraRestPosition { get; private set; }

        public BattlefieldArt(Transform root)
        {
            this.root = root;
            box = Own(Prism(4, 1f));
            hex = Own(Prism(6, 1f));
            cone = Own(Prism(6, 0.03f));
            taper = Own(Prism(6, 0.64f));
            gem = Own(Gem());
            Material surface = Resources.Load<Material>("EmberwatchSurface");
            Shader shader = surface != null ? surface.shader : Shader.Find("Standard");
            if (shader == null)
                shader = Resources.GetBuiltinResource<Material>("Default-Material.mat").shader;

            water = MakeMaterial(shader, "Reservoir", 0x193942, false, 0.28f);
            grass = MakeMaterial(shader, "Meadow", 0x52624C);
            moss = MakeMaterial(shader, "Moss", 0x657453);
            darkGrass = MakeMaterial(shader, "Spruce", 0x293E37);
            earth = MakeMaterial(shader, "Bank", 0x495148);
            path = MakeMaterial(shader, "Arena gravel", 0x797761);
            stone = MakeMaterial(shader, "Palisade stone", 0x596365);
            stoneLight = MakeMaterial(shader, "Weathered slate", 0x7B8580);
            darkStone = MakeMaterial(shader, "Basalt", 0x323E43);
            tileRim = MakeMaterial(shader, "Foundry bronze", 0xA7864F);
            tileFace = MakeMaterial(shader, "Deployment slate", 0x354955);
            wood = MakeMaterial(shader, "Oiled timber", 0x583D31);
            teal = MakeMaterial(shader, "Shield company", 0x359D94);
            ochre = MakeMaterial(shader, "Foresters", 0xC38B48);
            vermilion = MakeMaterial(shader, "Cinder coat", 0xC86636);
            gold = MakeMaterial(shader, "Brass", 0xDEA552);
            steel = MakeMaterial(shader, "Bright iron", 0x9AB1AF);
            ivory = MakeMaterial(shader, "Bone", 0xE1CF9F);
            clothDark = MakeMaterial(shader, "Dyed cloth", 0x25343D);
            skin = MakeMaterial(shader, "Guard face", 0xC98C68);
            deadSkin = MakeMaterial(shader, "Mire skin", 0xA2A574);
            rust = MakeMaterial(shader, "Mire leather", 0x794736);
            fire = MakeMaterial(shader, "Ember", 0xF47134, true);
            spark = MakeMaterial(shader, "Flame heart", 0xFFCC6C, true);
            cyan = MakeMaterial(shader, "River glass", 0x81CFC1, true);
            warCloth = MakeMaterial(shader, "Mire standard", 0xB24734);
            enemyGlow = MakeMaterial(shader, "Mire strike", 0xF05D49, true);
            mint = MakeMaterial(shader, "Ember herb", 0x83D5BC, true);
            violet = MakeMaterial(shader, "Oath violet", 0xB8A0DF, true);
            shaderCache = shader;

            Camera = SetCameraAndLight();
            BuildWater();
            BuildGround();
            BuildArena();
            BuildGate();
            BuildEnemyCamp();
            BuildBanks();
        }

        public static Vector3 LanePoint(float lane, float progress)
        {
            return new Vector3((lane - 2) * LaneSpacing, 0f, Mathf.LerpUnclamped(Entrance, Gate, progress));
        }

        public static Vector3 SlotPoint(int slot)
        {
            return LanePoint(slot % RunState.Columns, RunState.RowProgress(slot / RunState.Columns));
        }

        public void Dispose()
        {
            foreach (Object asset in artAssets)
            {
                if (Application.isPlaying)
                    Object.Destroy(asset);
                else
                    Object.DestroyImmediate(asset);
            }

            artAssets.Clear();
        }

        public GameObject CreateDefender(int unitIndex, int rank)
        {
            Material color = TintOf(unitIndex);
            string body = BodyOf(unitIndex);
            Transform unit = Group("Defender model", root);
            unit.position = Vector3.zero;
            Part(unit, hex, tileFace, V(0f, 0.095f, 0f), V(0.91f, 0.07f, 0.9f));
            Part(unit, hex, rank > 1 ? gold : color, V(0f, 0.139f, 0f), V(0.79f, 0.037f, 0.78f));

            if (body == UnitRules.BodySiege)
            {
                BuildMortar(unit, color);
            }
            else if (body == UnitRules.BodyCaster)
            {
                BuildCaster(unit, color, unitIndex);
            }
            else
            {
                Part(unit, box, clothDark, V(-0.17f, 0.35f, 0f), V(0.19f, 0.37f, 0.26f), 5f);
                Part(unit, box, clothDark, V(0.17f, 0.35f, 0f), V(0.19f, 0.37f, 0.26f), -5f);
                Part(unit, taper, color, V(0f, 0.65f, 0f), V(0.63f, 0.46f, 0.42f));
                Part(unit, box, wood, V(0f, 0.49f, 0f), V(0.49f, 0.085f, 0.4f));
                Part(unit, box, gold, V(0f, 0.49f, -0.21f), V(0.14f, 0.10f, 0.036f));
                Part(unit, hex, skin, V(0f, 0.98f, 0.02f), V(0.36f, 0.31f, 0.35f));
                if (body == UnitRules.BodyRanger)
                    BuildRanger(unit, color);
                else
                    BuildShieldGuard(unit, color);
            }

            if (rank > 1)
            {
                int pips = Mathf.Min(3, rank - 1);
                for (int i = 0; i < pips; i++)
                {
                    Part(unit, gem, spark, V((i - 0.5f * (pips - 1)) * 0.16f, 1.54f, 0f),
                        V(0.10f, 0.15f, 0.1f), 22f, false);
                }
            }

            return unit.gameObject;
        }

        public Texture2D UnitPortrait(int unitIndex)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                return null;

            if (portraits.TryGetValue(unitIndex, out Texture2D cached))
                return cached;

            const int width = 192;
            const int height = 128;
            Vector3 origin = new Vector3(128f, 0f, 128f);
            GameObject model = CreateDefender(unitIndex, 1);
            model.transform.position = origin;
            var cameraObject = new GameObject("Card illustration camera");
            Camera illustration = cameraObject.AddComponent<Camera>();
            illustration.enabled = false;
            illustration.orthographic = true;
            illustration.orthographicSize = 0.84f;
            illustration.farClipPlane = 10f;
            illustration.allowHDR = false;
            illustration.clearFlags = CameraClearFlags.SolidColor;
            illustration.backgroundColor = Color.clear;
            illustration.transform.position = origin + new Vector3(2.7f, 2.13f, 4.4f);
            illustration.transform.LookAt(origin + Vector3.up * 0.73f);

            RenderTexture target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            try
            {
                illustration.targetTexture = target;
                illustration.Render();
                RenderTexture.active = target;
                Texture2D portrait = Own(new Texture2D(width, height, TextureFormat.RGBA32, false));
                portrait.name = "Defender card " + unitIndex;
                portrait.wrapMode = TextureWrapMode.Clamp;
                portrait.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                portrait.Apply(false, true);
                portraits.Add(unitIndex, portrait);
                return portrait;
            }
            finally
            {
                illustration.targetTexture = null;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                model.SetActive(false);
                Object.Destroy(model);
                Object.Destroy(cameraObject);
            }
        }

        private string BodyOf(int unitIndex)
        {
            return bodyLookup != null && unitIndex >= 0 && unitIndex < bodyLookup.Length
                ? bodyLookup[unitIndex]
                : UnitRules.BodyGuard;
        }

        private Material TintOf(int unitIndex)
        {
            string tint = tintLookup != null && unitIndex >= 0 && unitIndex < tintLookup.Length ? tintLookup[unitIndex] : "teal";
            int rgb = 0x359D94;
            foreach (UnitTint entry in TintTable)
            {
                if (entry.id == tint)
                {
                    rgb = entry.rgb;
                    break;
                }
            }
            return MakeTintMaterial(tint, rgb);
        }

        private Material MakeTintMaterial(string tint, int rgb)
        {
            if (tintMaterials.TryGetValue(tint, out Material material))
                return material;
            material = MakeMaterial(shaderCache, "Company " + tint, rgb);
            tintMaterials[tint] = material;
            return material;
        }

        public void SetUnitLooks(string[] bodies, string[] tints)
        {
            bodyLookup = bodies;
            tintLookup = tints;
        }

        public GameObject CreateEnemy(EnemyKind kind)
        {
            switch (kind)
            {
                case EnemyKind.Charger: return BuildCharger();
                case EnemyKind.Brute: return BuildBrute();
                case EnemyKind.Volatile: return BuildVolatile();
                case EnemyKind.Splitter: return BuildSplitter();
                case EnemyKind.Spitter: return BuildSpitter();
                default: return BuildRunner();
            }
        }

        private Transform NewEnemy(string name, float scale)
        {
            Transform enemy = Group(name, root);
            enemy.position = Vector3.zero;
            Transform body = Group("Body", enemy);
            body.localScale = V(scale, scale, scale);
            Part(body, box, rust, V(-0.17f, 0.23f, 0.06f), V(0.19f, 0.43f, 0.27f), 11f);
            Part(body, box, rust, V(0.17f, 0.23f, -0.05f), V(0.19f, 0.43f, 0.27f), -11f);
            Part(body, hex, warCloth, V(0f, 0.050f, 0f), V(0.68f, 0.061f, 0.64f), 0f, false);
            Part(body, hex, warCloth, V(0f, 0.62f, 0f), V(0.62f, 0.50f, 0.44f));
            Part(body, gem, deadSkin, V(0f, 0.97f, -0.09f), V(0.39f, 0.38f, 0.38f), 15f);
            Rod(body, hex, deadSkin, V(-0.30f, 0.73f, -0.03f), V(-0.40f, 0.52f, -0.34f), 0.18f);
            Rod(body, hex, deadSkin, V(0.30f, 0.73f, -0.03f), V(0.40f, 0.52f, -0.34f), 0.18f);
            Part(body, box, spark, V(-0.08f, 0.986f, -0.254f), V(0.055f, 0.049f, 0.035f), 0f, false);
            Part(body, box, spark, V(0.08f, 0.986f, -0.254f), V(0.055f, 0.049f, 0.035f), 0f, false);
            return body;
        }

        private GameObject BuildRunner()
        {
            return NewEnemy("Mire runner model", 1f).parent.gameObject;
        }

        private GameObject BuildCharger()
        {
            Transform body = NewEnemy("Cinder rider model", 0.92f);
            // 骑手：低伏的坐骑轮廓与背后的火鬃。
            Part(body, gem, rust, V(0f, 0.34f, -0.16f), V(0.72f, 0.42f, 0.86f), 9f);
            Part(body, cone, fire, V(0f, 0.66f, -0.34f), V(0.18f, 0.36f, 0.46f), -18f, false);
            Part(body, cone, spark, V(0f, 0.58f, -0.52f), V(0.11f, 0.24f, 0.30f), -18f, false);
            Rod(body, cone, ivory, V(-0.20f, 1.04f, -0.14f), V(-0.34f, 1.30f, -0.22f), 0.12f);
            Rod(body, cone, ivory, V(0.20f, 1.04f, -0.14f), V(0.34f, 1.30f, -0.22f), 0.12f);
            return body.parent.gameObject;
        }

        private GameObject BuildBrute()
        {
            Transform body = NewEnemy("Mire hornbeast model", 1.5f);
            Part(body, gem, darkStone, V(-0.32f, 0.77f, 0f), V(0.34f, 0.35f, 0.39f), 17f);
            Part(body, gem, darkStone, V(0.32f, 0.77f, 0f), V(0.34f, 0.35f, 0.39f), -17f);
            Rod(body, cone, ivory, V(-0.14f, 1.05f, -0.10f), V(-0.31f, 1.34f, -0.19f), 0.14f);
            Rod(body, cone, ivory, V(0.14f, 1.05f, -0.10f), V(0.31f, 1.34f, -0.19f), 0.14f);
            Part(body, gem, fire, V(0f, 0.68f, -0.23f), V(0.25f, 0.29f, 0.15f), 0f, false);
            return body.parent.gameObject;
        }

        private GameObject BuildVolatile()
        {
            Transform body = NewEnemy("Burst grub model", 0.95f);
            // 爆囊：鼓胀的躯体加一圈不稳定火核。
            Part(body, gem, fire, V(0f, 0.44f, 0.16f), V(0.82f, 0.78f, 0.70f), 0f, false);
            Part(body, gem, spark, V(0f, 0.44f, 0.24f), V(0.52f, 0.50f, 0.44f), 0f, false);
            Part(body, cone, warCloth, V(0f, 0.82f, -0.04f), V(0.36f, 0.44f, 0.28f), 22f);
            return body.parent.gameObject;
        }

        private GameObject BuildSplitter()
        {
            Transform body = NewEnemy("Rift husk model", 1.22f);
            // 裂体：两侧各挂一颗将裂开的囊体。
            Part(body, gem, deadSkin, V(-0.34f, 0.58f, -0.04f), V(0.34f, 0.38f, 0.34f), 0f);
            Part(body, gem, deadSkin, V(0.34f, 0.58f, -0.04f), V(0.34f, 0.38f, 0.34f), 0f);
            Part(body, box, spark, V(0f, 0.70f, -0.22f), V(0.10f, 0.30f, 0.06f), 0f, false);
            return body.parent.gameObject;
        }

        private GameObject BuildSpitter()
        {
            Transform body = NewEnemy("Flame chanter model", 1f);
            // 巫祝：高帽与手中的火盆，明显区别于近战杂兵。
            Part(body, cone, clothDark, V(0f, 1.22f, 0f), V(0.46f, 0.52f, 0.46f), 12f);
            Part(body, gem, fire, V(0f, 1.52f, 0f), V(0.20f, 0.24f, 0.20f), 0f, false);
            Part(body, box, wood, V(0.34f, 0.50f, 0.20f), V(0.07f, 1.05f, 0.07f), -8f);
            Part(body, hex, gold, V(0.40f, 1.06f, 0.24f), V(0.26f, 0.16f, 0.26f), 0f);
            Part(body, gem, spark, V(0.40f, 1.16f, 0.24f), V(0.16f, 0.24f, 0.16f), 0f, false);
            return body.parent.gameObject;
        }

        public GameObject CreateShot(int unitIndex)
        {
            Transform shot = Group("Projectile model", root);
            shot.position = Vector3.zero;
            string body = BodyOf(unitIndex);
            if (body == UnitRules.BodySiege)
            {
                Part(shot, gem, fire, Vector3.zero, V(0.36f, 0.34f, 0.41f), 15f, false);
                Part(shot, gem, spark, V(0f, 0f, 0.10f), V(0.26f, 0.24f, 0.34f), 0f, false);
            }
            else if (body == UnitRules.BodyCaster)
            {
                Part(shot, gem, mint, Vector3.zero, V(0.30f, 0.30f, 0.34f), 0f, false);
                Part(shot, gem, spark, V(0f, 0f, 0.12f), V(0.18f, 0.18f, 0.26f), 0f, false);
            }
            else
            {
                Material streak = body == UnitRules.BodyGuard ? cyan : spark;
                Part(shot, box, streak, V(0f, 0f, -0.11f), V(0.07f, 0.07f, 0.47f), 0f, false);
                Part(shot, gem, streak, V(0f, 0f, 0.15f), V(0.17f, 0.14f, 0.25f), 0f, false);
            }

            return shot.gameObject;
        }

        public GameObject CreateEnemyStrike(EnemyKind kind)
        {
            bool heavy = kind == EnemyKind.Brute;
            bool magical = kind == EnemyKind.Spitter;
            Transform strike = Group("Mire strike model", root);
            Part(strike, gem, magical ? mint : enemyGlow, V(0f, 0f, -0.06f),
                heavy ? V(0.33f, 0.23f, 0.60f) : V(0.16f, 0.13f, 0.42f), 0f, false);
            Part(strike, gem, spark, V(0f, 0f, 0.14f),
                heavy ? V(0.14f, 0.14f, 0.24f) : V(0.09f, 0.08f, 0.15f), 0f, false);
            return strike.gameObject;
        }

        /// <summary>敌人被击溃时的碎屑几何体，按体型区分大小。</summary>
        public GameObject CreateBurst(EnemyKind kind)
        {
            Transform burst = Group("Ember burst", root);
            float scale = kind == EnemyKind.Brute ? 1.35f : kind == EnemyKind.Volatile ? 1.25f : 0.9f;
            Part(burst, gem, spark, V(0f, 0f, 0f), V(0.55f, 0.55f, 0.55f) * scale, 0f, false);
            Part(burst, gem, fire, V(0f, 0.10f, 0f), V(0.34f, 0.34f, 0.34f) * scale, 22f, false);
            for (int i = 0; i < 4; i++)
            {
                float angle = Mathf.PI * 0.5f * i;
                Part(burst, box, warCloth, V(Mathf.Cos(angle) * 0.32f * scale, 0.12f, Mathf.Sin(angle) * 0.32f * scale),
                    V(0.09f, 0.09f, 0.09f) * scale, 0f, false);
            }
            return burst.gameObject;
        }

        /// <summary>治疗命中的柔和光点。</summary>
        public GameObject CreateHealBurst()
        {
            Transform burst = Group("Ember relief", root);
            Part(burst, gem, mint, V(0f, 0f, 0f), V(0.36f, 0.36f, 0.36f), 0f, false);
            Part(burst, gem, spark, V(0f, 0.12f, 0f), V(0.20f, 0.20f, 0.20f), 18f, false);
            return burst.gameObject;
        }

        private Camera SetCameraAndLight()
        {
            Transform cameraTransform = Group("Diorama camera", root);
            // 战场已经按兵团规模铺开，镜头改为居中俯视并把视野放宽，
            // 让两军阵列同时入画。
            Vector3 target = V(0f, 0f, 0.4f);
            cameraTransform.position = target + V(6.5f, 20.5f, -25.5f);
            cameraTransform.LookAt(target);
            Camera camera = cameraTransform.gameObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 11.1f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 105f;
            camera.depth = 10f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = HexColor(0x193942);
            camera.allowHDR = false;
            cameraTransform.gameObject.tag = "MainCamera";
            CameraRestPosition = cameraTransform.position;

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = HexColor(0x899CAA);
            Transform key = Group("Late afternoon light", root);
            key.rotation = Quaternion.Euler(48f, -30f, 0f);
            Light sunlight = key.gameObject.AddComponent<Light>();
            sunlight.type = LightType.Directional;
            sunlight.color = HexColor(0xFFE1B2);
            sunlight.intensity = 1.25f;
            sunlight.shadows = LightShadows.Soft;
            sunlight.shadowStrength = 0.65f;
            RenderSettings.sun = sunlight;
            return camera;
        }

        private void BuildWater()
        {
            Transform waterRoot = Group("Reservoir", root);
            Part(waterRoot, box, water, V(0f, -0.91f, 0f), V(110f, 0.12f, 104f), 0f, false);
            Material current = MakeMaterial(water.shader, "Shallow current", 0x28505A, false, 0.18f);
            Material ripple = MakeMaterial(water.shader, "Ripple glints", 0x37616A);
            var random = new System.Random(62204);
            for (int i = 0; i < 52; i++)
            {
                float x = Between(random, -21f, 20f);
                float z = Between(random, -16f, 21f);
                if (Mathf.Abs(x) < 6.6f && z > -12.3f && z < 12.3f)
                    continue;

                Part(waterRoot, hex, i % 7 == 0 ? ripple : current, V(x, -0.835f, z),
                    V(Between(random, 0.44f, 2.5f), 0.014f, Between(random, 0.09f, 0.26f)),
                    Between(random, -22f, 13f), false);
            }
        }

        private void BuildGround()
        {
            Transform ground = Group("Raised causeway", root);
            var rim = new[]
            {
                new Vector2(-5.8f, -12.05f), new Vector2(-6.35f, -10.75f), new Vector2(-6.45f, -3.6f),
                new Vector2(-6.25f, 3.35f), new Vector2(-6.2f, 10.0f), new Vector2(-5.48f, 11.78f),
                new Vector2(-1.6f, 12.22f), new Vector2(2.5f, 12.28f), new Vector2(5.58f, 11.53f),
                new Vector2(6.35f, 9.72f), new Vector2(6.45f, 3.3f), new Vector2(6.3f, -5.1f),
                new Vector2(6.38f, -10.25f), new Vector2(5.38f, -12.35f), new Vector2(-0.66f, -12.48f)
            };
            BuildIsland(ground, rim, -0.83f, -0.08f, grass);

            var random = new System.Random(302);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 15; i++)
                {
                    float z = -9.15f + i * 1.29f;
                    Vector3 center = V(side * Between(random, 6.04f, 6.30f), -0.02f, z);
                    Part(ground, gem, i % 3 == 0 ? stoneLight : stone, center,
                        V(Between(random, 0.4f, 0.73f), Between(random, 0.27f, 0.60f), Between(random, 0.35f, 0.9f)),
                        Between(random, 0f, 70f));
                }
            }
        }

        private void BuildArena()
        {
            Transform arena = Group("Shared battlefield", root);
            Part(arena, box, earth, V(0f, -0.047f, 0.75f), V(11.87f, 0.061f, 19.10f), 0f, false);
            Part(arena, box, path, V(0f, -0.016f, 0.75f), V(11.40f, 0.035f, 18.75f), 0f, false);

            var random = new System.Random(7041);
            for (int i = 0; i < 22; i++)
            {
                Vector3 scuff = V(Between(random, -5.35f, 5.35f), 0.003f, Between(random, 0.55f, 7.15f));
                Part(arena, hex, i % 3 == 0 ? moss : earth, scuff,
                    V(Between(random, 0.22f, 0.89f), 0.006f, Between(random, 0.15f, 0.40f)),
                    Between(random, 0f, 180f), false);
            }

            for (int lane = 0; lane < RunState.Columns; lane++)
            {
                float x = LanePoint(lane, 0f).x;
                Part(arena, box, tileRim, V(x, 0.009f, -7.9f), V(1.44f, 0.022f, 0.14f), 0f, false);
                Part(arena, box, warCloth, V(x, 0.009f, 8.45f), V(1.44f, 0.022f, 0.14f), 0f, false);

                for (int row = 0; row < RunState.Rows; row++)
                {
                    Transform slot = Group("Formation mark", arena);
                    slot.localPosition = SlotPoint(row * RunState.Columns + lane);
                    Part(slot, box, earth, V(0f, 0.009f, 0f), V(1.50f, 0.014f, 1.40f), 0f, false);
                    Part(slot, box, tileFace, V(0f, 0.019f, 0f), V(0.23f, 0.015f, 0.23f), 45f, false);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Part(slot, box, tileRim, V(side * 0.58f, 0.016f, -0.52f), V(0.27f, 0.018f, 0.06f), 0f, false);
                        Part(slot, box, tileRim, V(side * 0.68f, 0.016f, -0.41f), V(0.06f, 0.018f, 0.24f), 0f, false);
                    }
                }
            }
        }

        private void BuildEnemyCamp()
        {
            Transform camp = Group("Mire host field camp", root);
            Part(camp, box, earth, V(0f, -0.060f, 10.82f), V(10.60f, 0.069f, 1.80f), 0f, false);
            Part(camp, box, darkStone, V(0f, 0.075f, 11.01f), V(2.03f, 0.30f, 1.18f));
            Part(camp, hex, warCloth, V(0f, 0.255f, 11.01f), V(1.60f, 0.12f, 0.87f), 0f, false);
            Part(camp, gem, enemyGlow, V(0f, 0.46f, 10.84f), V(0.30f, 0.46f, 0.33f), 17f, false);
            for (int side = -1; side <= 1; side += 2)
            {
                Transform shelter = Group("Mire shelter", camp);
                shelter.localPosition = V(side * 3.65f, 0f, 11.0f);
                Part(shelter, box, wood, V(0f, 0.035f, 0f), V(1.98f, 0.17f, 1.35f));
                Part(shelter, cone, warCloth, V(0f, 0.72f, 0f), V(2.30f, 1.33f, 1.59f), 30f);
                Part(shelter, taper, clothDark, V(0f, 0.25f, -0.57f), V(0.53f, 0.56f, 0.05f), 0f, false);
                Banner(camp, V(side * 1.58f, 0f, 10.69f), warCloth);
                Banner(camp, V(side * 5.12f, 0f, 10.49f), warCloth);
                Torch(camp, V(side * 4.55f, 0f, 9.93f));
            }
        }

        private void BuildGate()
        {
            Transform gate = Group("Emberwatch lock", root);
            Part(gate, box, darkStone, V(0f, -0.115f, -9.89f), V(11.45f, 0.53f, 2.76f));
            Part(gate, box, stone, V(0f, 0.53f, -9.83f), V(10.95f, 1.16f, 0.92f));
            Part(gate, box, stoneLight, V(0f, 1.11f, -9.83f), V(11.15f, 0.19f, 1.12f));

            for (int i = 0; i < 15; i++)
            {
                float x = (i - 7) * 0.72f;
                if (Mathf.Abs(x) > 0.92f)
                    Part(gate, box, i % 3 == 0 ? stoneLight : stone, V(x, 1.27f, -9.81f), V(0.42f, 0.24f, 0.87f));
            }

            Part(gate, box, darkStone, V(0f, 0.7f, -10.46f), V(2.28f, 1.70f, 1.05f));
            Part(gate, box, wood, V(0f, 0.56f, -11.02f), V(1.41f, 1.12f, 0.11f));
            for (int i = -2; i <= 2; i++)
                Part(gate, box, stone, V(i * 0.23f, 0.56f, -11.10f), V(0.044f, 1.12f, 0.055f));

            Part(gate, box, gold, V(0f, 1.46f, -10.88f), V(1.5f, 0.13f, 0.14f));
            Part(gate, hex, stone, V(0f, 1.82f, -10.39f), V(0.92f, 0.36f, 0.83f));
            Part(gate, gem, fire, V(0f, 2.22f, -10.39f), V(0.63f, 0.78f, 0.62f), 22f, false);
            Part(gate, gem, spark, V(0f, 2.28f, -10.53f), V(0.41f, 0.64f, 0.46f), 8f, false);

            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 5.12f;
                Part(gate, hex, darkStone, V(x, 0.35f, -10.15f), V(1.74f, 0.86f, 1.8f));
                Part(gate, hex, stone, V(x, 1.01f, -10.15f), V(1.59f, 1.37f, 1.66f));
                Part(gate, hex, stoneLight, V(x, 1.69f, -10.15f), V(1.71f, 0.16f, 1.78f));
                Part(gate, cone, tileFace, V(x, 2.11f, -10.15f), V(1.82f, 0.75f, 1.89f));
                Part(gate, gem, gold, V(x, 2.54f, -10.15f), V(0.22f, 0.35f, 0.21f));
                Part(gate, box, wood, V(x, 1.25f, -10.92f), V(0.16f, 0.49f, 0.12f));
                Part(gate, box, spark, V(x, 1.27f, -10.98f), V(0.10f, 0.22f, 0.025f), 0f, false);
                Torch(gate, V(side * 2.95f, 0f, -9.06f));
                Banner(gate, V(side * 3.87f, 0f, -9.25f), teal);
            }
        }

        private void BuildBanks()
        {
            Transform banks = Group("Spruce banks and outcrops", root);
            var rightBank = new[]
            {
                new Vector2(9.15f, -15.5f), new Vector2(8.04f, -9.5f), new Vector2(8.55f, -5.32f),
                new Vector2(9.75f, -1.15f), new Vector2(8.88f, 3.11f), new Vector2(9.14f, 9.07f),
                new Vector2(9.92f, 12.62f), new Vector2(12.58f, 17.9f), new Vector2(21f, 21f),
                new Vector2(25f, -15f)
            };
            var leftBank = new[]
            {
                new Vector2(-27f, -15f), new Vector2(-24f, 24f), new Vector2(-10.5f, 20f),
                new Vector2(-8.8f, 15.6f), new Vector2(-9.3f, 10f), new Vector2(-8.57f, 5.71f),
                new Vector2(-9.05f, 1.5f), new Vector2(-8.2f, -1.87f), new Vector2(-9.8f, -6.4f),
                new Vector2(-9.22f, -11.3f), new Vector2(-11.93f, -16.2f)
            };
            BuildIsland(banks, rightBank, -0.86f, 0.11f, darkGrass);
            BuildIsland(banks, leftBank, -0.86f, -0.15f, darkGrass);

            var random = new System.Random(7354);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < 14; i++)
                {
                    float x = side * Between(random, 10.25f, 15.75f);
                    float z = Between(random, -12f, 17.2f);
                    float height = Between(random, 1.6f, 3.25f);
                    Fir(banks, V(x, 0.02f, z), height, Between(random, 0f, 90f));
                }
            }

            for (int i = 0; i < 16; i++)
            {
                float x = Between(random, -12.78f, 14.6f);
                float z = Between(random, 14.5f, 20.7f);
                Part(banks, gem, i % 4 == 0 ? stoneLight : darkStone, V(x, -0.24f, z),
                    V(Between(random, 1.6f, 3.8f), Between(random, 0.55f, 2.68f), Between(random, 0.91f, 2.1f)),
                    Between(random, 0f, 135f));
            }

            for (int i = 0; i < 6; i++)
            {
                Vector3 tuft = V(i % 2 == 0 ? -5.84f : 5.87f, -0.03f, 5f - i * 1.67f);
                Part(banks, cone, moss, tuft + V(0f, 0.18f, 0f), V(0.42f, 0.45f, 0.35f), 13f * i);
                Part(banks, cone, grass, tuft + V(0.18f, 0.12f, 0.11f), V(0.28f, 0.32f, 0.27f), 17f * i);
            }
        }

        private void BuildIsland(Transform parent, Vector2[] rim, float bottom, float top, Material surface)
        {
            var upper = new Vector3[rim.Length];
            var lower = new Vector3[rim.Length];
            Vector3 center = Vector3.zero;
            for (int i = 0; i < rim.Length; i++)
            {
                upper[i] = V(rim[i].x, top, rim[i].y);
                center += upper[i];
            }

            center /= rim.Length;
            for (int i = 0; i < rim.Length; i++)
            {
                Vector3 outward = Vector3.LerpUnclamped(center, upper[i], 1.04f);
                lower[i] = V(outward.x, bottom, outward.z);
            }

            var sides = new List<Vector3>();
            var topFaces = new List<Vector3>();
            var facets = new List<Vector3>();
            for (int i = 0; i < rim.Length; i++)
            {
                int next = (i + 1) % rim.Length;
                sides.Add(upper[i]);
                sides.Add(lower[i]);
                sides.Add(lower[next]);
                sides.Add(upper[i]);
                sides.Add(lower[next]);
                sides.Add(upper[next]);
                List<Vector3> face = i % 3 == 0 ? facets : topFaces;
                face.Add(center);
                face.Add(upper[i]);
                face.Add(upper[next]);
            }

            Part(parent, Own(Triangles("Bank sides", sides)), earth, Vector3.zero, Vector3.one);
            Part(parent, Own(Triangles("Bank top", topFaces)), surface, Vector3.zero, Vector3.one, 0f, false);
            Part(parent, Own(Triangles("Bank facets", facets)), surface == grass ? moss : grass, Vector3.zero,
                Vector3.one, 0f, false);
        }

        private void BuildShieldGuard(Transform unit, Material color)
        {
            Part(unit, taper, steel, V(0f, 1.08f, 0.02f), V(0.43f, 0.20f, 0.42f));
            Part(unit, gem, color, V(0f, 1.22f, 0f), V(0.14f, 0.27f, 0.27f), 20f);
            Part(unit, hex, steel, V(-0.29f, 0.83f, 0f), V(0.25f, 0.19f, 0.37f));
            Part(unit, hex, steel, V(0.29f, 0.83f, 0f), V(0.25f, 0.19f, 0.37f));
            Part(unit, hex, gold, V(-0.29f, 0.61f, 0.32f), V(0.51f, 0.37f, 0.105f), -9f);
            Part(unit, box, color, V(-0.29f, 0.61f, 0.38f), V(0.31f, 0.43f, 0.069f), -9f);
            Part(unit, box, gold, V(-0.29f, 0.61f, 0.427f), V(0.084f, 0.35f, 0.026f), -9f);
            Rod(unit, box, wood, V(0.31f, 0.23f, -0.04f), V(0.43f, 1.13f, 0.33f), 0.065f);
            Rod(unit, cone, steel, V(0.43f, 1.07f, 0.31f), V(0.47f, 1.43f, 0.47f), 0.16f);
        }

        private void BuildRanger(Transform unit, Material color)
        {
            Part(unit, gem, color, V(0f, 1.11f, -0.01f), V(0.50f, 0.53f, 0.43f), 0f);
            Part(unit, box, skin, V(0f, 0.99f, 0.20f), V(0.22f, 0.12f, 0.052f));
            Rod(unit, box, wood, V(-0.22f, 0.56f, -0.25f), V(0.29f, 1.04f, -0.27f), 0.19f);
            Rod(unit, hex, color, V(-0.23f, 0.76f, 0.05f), V(-0.37f, 0.72f, 0.29f), 0.14f);
            Rod(unit, hex, color, V(0.23f, 0.76f, 0.05f), V(0.34f, 0.70f, 0.26f), 0.14f);
            Vector3 low = V(0.23f, 0.43f, 0.22f);
            Vector3 mid = V(0.46f, 0.77f, 0.42f);
            Vector3 high = V(0.23f, 1.11f, 0.32f);
            Rod(unit, box, gold, low, mid, 0.069f);
            Rod(unit, box, gold, mid, high, 0.069f);
            Rod(unit, box, ivory, low, high, 0.021f);
        }

        private void BuildMortar(Transform unit, Material color)
        {
            Part(unit, box, wood, V(0f, 0.42f, -0.02f), V(0.7f, 0.1f, 0.72f));
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 0.39f;
                Rod(unit, hex, darkStone, V(x - 0.08f, 0.39f, -0.02f), V(x + 0.08f, 0.39f, -0.02f), 0.48f);
                Rod(unit, hex, gold, V(x - 0.095f, 0.39f, -0.02f), V(x + 0.095f, 0.39f, -0.02f), 0.27f);
                Part(unit, box, color, V(side * 0.27f, 0.54f, -0.02f), V(0.16f, 0.24f, 0.55f));
            }

            Rod(unit, hex, darkStone, V(0f, 0.61f, -0.18f), V(0f, 1.00f, 0.31f), 0.54f);
            Rod(unit, hex, gold, V(0f, 0.95f, 0.26f), V(0f, 1.03f, 0.37f), 0.57f);
            Rod(unit, hex, clothDark, V(0f, 1.03f, 0.37f), V(0f, 1.047f, 0.392f), 0.35f);
            Part(unit, gem, fire, V(0f, 1.09f, 0.16f), V(0.16f, 0.22f, 0.16f), 10f, false);
        }

        private void BuildCaster(Transform unit, Material color, int unitIndex)
        {
            // 施法者：长袍、兜帽与法杖，靠法球颜色区分医者与吟者。
            Part(unit, cone, clothDark, V(0f, 0.62f, 0f), V(0.62f, 0.92f, 0.56f));
            Part(unit, cone, color, V(0f, 0.94f, 0f), V(0.44f, 0.42f, 0.42f));
            Part(unit, hex, skin, V(0f, 1.06f, 0.04f), V(0.30f, 0.26f, 0.29f));
            Part(unit, cone, color, V(0f, 1.20f, -0.02f), V(0.34f, 0.36f, 0.34f));
            Part(unit, box, gold, V(0f, 0.72f, -0.26f), V(0.30f, 0.09f, 0.06f));
            Rod(unit, box, wood, V(0.34f, 0.12f, 0.16f), V(0.40f, 1.28f, 0.22f), 0.06f);
            Part(unit, gem, unitIndex == 4 ? mint : violet, V(0.40f, 1.36f, 0.22f), V(0.20f, 0.26f, 0.20f), 0f, false);
            Part(unit, gem, spark, V(0.40f, 1.36f, 0.22f), V(0.10f, 0.13f, 0.10f), 0f, false);
        }

        private void Torch(Transform parent, Vector3 position)
        {
            Transform torch = Group("Fire basket", parent);
            torch.localPosition = position;
            Part(torch, hex, darkStone, V(0f, 0.09f, 0f), V(0.39f, 0.26f, 0.39f));
            Part(torch, box, wood, V(0f, 0.44f, 0f), V(0.15f, 0.75f, 0.15f));
            Part(torch, taper, gold, V(0f, 0.84f, 0f), V(0.32f, 0.24f, 0.32f));
            Part(torch, gem, fire, V(0f, 1.05f, 0f), V(0.33f, 0.46f, 0.33f), 15f, false);
            Part(torch, gem, spark, V(0f, 1.06f, -0.04f), V(0.23f, 0.33f, 0.24f), 22f, false);
        }

        private void Banner(Transform parent, Vector3 position, Material color)
        {
            Transform banner = Group("Emberwatch pennant", parent);
            banner.localPosition = position;
            Rod(banner, box, wood, V(0f, 0f, 0f), V(0f, 2.01f, 0f), 0.09f);
            Part(banner, box, gold, V(0f, 1.85f, 0.01f), V(0.82f, 0.085f, 0.12f));
            Part(banner, box, color, V(0f, 1.54f, -0.03f), V(0.67f, 0.64f, 0.07f));
            Part(banner, box, color, V(0f, 1.25f, -0.03f), V(0.47f, 0.47f, 0.065f), 45f)
                .localRotation = Quaternion.Euler(0f, 0f, 45f);
            Part(banner, box, gold, V(0f, 1.51f, -0.081f), V(0.23f, 0.23f, 0.025f), 0f)
                .localRotation = Quaternion.Euler(0f, 0f, 45f);
        }

        private void Fir(Transform parent, Vector3 position, float height, float angle)
        {
            Transform tree = Group("Low-poly spruce", parent);
            tree.localPosition = position;
            Part(tree, hex, wood, V(0f, height * 0.24f, 0f), V(height * 0.12f, height * 0.51f, height * 0.12f));
            Part(tree, cone, darkGrass, V(0f, height * 0.46f, 0f), V(height * 0.62f, height * 0.61f, height * 0.62f), angle);
            Part(tree, cone, grass, V(0f, height * 0.67f, 0f), V(height * 0.49f, height * 0.58f, height * 0.49f), angle + 20f);
            Part(tree, cone, moss, V(0f, height * 0.82f, 0f), V(height * 0.32f, height * 0.42f, height * 0.32f), angle + 40f);
        }

        private static Transform Group(string name, Transform parent)
        {
            Transform group = new GameObject(name).transform;
            group.SetParent(parent, false);
            return group;
        }

        private static Transform Part(Transform parent, Mesh mesh, Material material, Vector3 position,
            Vector3 scale, float yaw = 0f, bool shadow = true)
        {
            Transform part = Group(material.name, parent);
            part.localPosition = position;
            part.localScale = scale;
            part.localRotation = Quaternion.Euler(0f, yaw, 0f);
            part.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = part.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = shadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return part;
        }

        private static void Rod(Transform parent, Mesh mesh, Material material, Vector3 from, Vector3 to, float width)
        {
            Vector3 direction = to - from;
            Transform segment = Part(parent, mesh, material, (from + to) * 0.5f, V(width, direction.magnitude, width));
            segment.localRotation = Quaternion.FromToRotation(Vector3.up, direction);
        }

        private static Mesh Prism(int count, float tipScale)
        {
            var vertices = new List<Vector3>();
            float radius = count == 4 ? 0.7071068f : 0.5f;
            float offset = count == 4 ? Mathf.PI * 0.25f : 0f;
            for (int side = 0; side < count; side++)
            {
                float firstAngle = offset + Mathf.PI * 2f * side / count;
                float secondAngle = offset + Mathf.PI * 2f * (side + 1) / count;
                Vector3 first = V(Mathf.Cos(firstAngle) * radius, -0.5f, Mathf.Sin(firstAngle) * radius);
                Vector3 second = V(Mathf.Cos(secondAngle) * radius, -0.5f, Mathf.Sin(secondAngle) * radius);
                Vector3 topFirst = V(first.x * tipScale, 0.5f, first.z * tipScale);
                Vector3 topSecond = V(second.x * tipScale, 0.5f, second.z * tipScale);
                vertices.AddRange(new[] { first, topFirst, topSecond, first, topSecond, second });
                vertices.AddRange(new[] { V(0f, 0.5f, 0f), topSecond, topFirst });
                vertices.AddRange(new[] { V(0f, -0.5f, 0f), first, second });
            }

            return Triangles("Low-poly prism", vertices);
        }

        private static Mesh Gem()
        {
            var vertices = new List<Vector3>();
            for (int side = 0; side < 6; side++)
            {
                float firstAngle = Mathf.PI * side / 3f;
                float secondAngle = Mathf.PI * (side + 1) / 3f;
                Vector3 first = V(Mathf.Cos(firstAngle) * 0.5f, 0f, Mathf.Sin(firstAngle) * 0.5f);
                Vector3 second = V(Mathf.Cos(secondAngle) * 0.5f, 0f, Mathf.Sin(secondAngle) * 0.5f);
                vertices.AddRange(new[] { V(0f, 0.5f, 0f), second, first });
                vertices.AddRange(new[] { V(0f, -0.5f, 0f), first, second });
            }

            return Triangles("Low-poly quartz", vertices);
        }

        private static Mesh Triangles(string name, List<Vector3> vertices)
        {
            var indices = new int[vertices.Count];
            for (int i = 0; i < indices.Length; i++)
                indices[i] = i;

            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private Material MakeMaterial(Shader shader, string name, int rgb, bool emission = false,
            float gloss = 0.075f)
        {
            var material = new Material(shader) { name = name, color = HexColor(rgb) };
            material.SetFloat("_Glossiness", gloss);
            if (emission)
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", HexColor(rgb) * 0.55f);
            }

            return Own(material);
        }

        private T Own<T>(T asset) where T : Object
        {
            artAssets.Add(asset);
            return asset;
        }

        private static Color HexColor(int rgb)
        {
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }

        private static float Between(System.Random random, float min, float max)
        {
            return Mathf.Lerp(min, max, (float)random.NextDouble());
        }

        private static Vector3 V(float x, float y, float z)
        {
            return new Vector3(x, y, z);
        }
    }
}
