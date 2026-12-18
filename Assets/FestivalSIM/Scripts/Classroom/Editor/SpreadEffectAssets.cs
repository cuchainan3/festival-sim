using System;
using FestivalSIM.Flow.EditorTools;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FestivalSIM.Classroom.EditorTools
{
    /// <summary>
    /// 过渡的默认素材和参数：波前的金色光点、挥手时手掌处的一团光（各一份材质和预制体），切换效果设置资产
    /// 不在才建，已有的不覆盖（在 Editor 里调过的保留）；材质要找 URP 的粒子着色器，在带显卡的批处理或 Editor 里跑
    /// 用普通的透明混合，不用叠加：教室的墙面、地面很亮，叠加的光点在上面几乎看不出来
    /// </summary>
    public static class SpreadEffectAssets
    {
        public const string FrontMaterialPath = "Assets/FestivalSIM/Materials/Classroom/FrontSparkle.mat";
        public const string BurstMaterialPath = "Assets/FestivalSIM/Materials/Classroom/PalmBurst.mat";
        public const string FrontPrefabPath = "Assets/FestivalSIM/Prefabs/Classroom/FrontSparkle.prefab";
        public const string BurstPrefabPath = "Assets/FestivalSIM/Prefabs/Classroom/PalmBurst.prefab";
        public const string SettingsPath = "Assets/FestivalSIM/ScriptableObjects/SpreadSettings.asset";

        /// <summary>
        /// 手掌处的光也画在两份教室之上（手和眼睛之间基本没有别的东西）
        /// </summary>
        public const int BurstRenderQueue = 3003;

        const string ParticleShaderName = "Universal Render Pipeline/Particles/Unlit";
        const string ParticleTextureName = "Default-Particle.psd";
        const float AlphaBlend = 0f;

        static readonly Color Gold = new Color(1f, 0.74f, 0.16f, 1f);
        static readonly Color Amber = new Color(1f, 0.5f, 0.12f, 1f);
        static readonly Color WarmWhite = new Color(1f, 0.95f, 0.8f, 1f);

        public static ParticleSystem FrontSparkle()
        {
            return EnsurePrefab(FrontPrefabPath, () => BuildFront(EnsureMaterial(FrontMaterialPath, SpreadFrontEffect.RenderQueue)));
        }

        public static ParticleSystem PalmBurst()
        {
            return EnsurePrefab(BurstPrefabPath, () => BuildBurst(EnsureMaterial(BurstMaterialPath, BurstRenderQueue)));
        }

        /// <summary>
        /// 切换效果设置资产：不在才建（接上默认光点和手掌处的光），已有的原样返回，人改过的值不动
        /// </summary>
        public static SpreadSettings Settings()
        {
            SpreadSettings existing = AssetDatabase.LoadAssetAtPath<SpreadSettings>(SettingsPath);
            if (existing != null)
            {
                return existing;
            }

            SpreadSettings settings = ScriptableObject.CreateInstance<SpreadSettings>();
            SceneBuildUtility.EnsureFolder(System.IO.Path.GetDirectoryName(SettingsPath).Replace('\\', '/'));
            AssetDatabase.CreateAsset(settings, SettingsPath);
            SceneBuildUtility.SetReference(settings, "_defaultFrontEffect", FrontSparkle());
            SceneBuildUtility.SetReference(settings, "_palmBurst", PalmBurst());
            AssetDatabase.SaveAssets();
            return settings;
        }

        static ParticleSystem EnsurePrefab(string path, Func<GameObject> build)
        {
            ParticleSystem existing = AssetDatabase.LoadAssetAtPath<ParticleSystem>(path);
            if (existing != null)
            {
                return existing;
            }

            SceneBuildUtility.EnsureFolder(System.IO.Path.GetDirectoryName(path).Replace('\\', '/'));
            GameObject built = build();
            try
            {
                PrefabUtility.SaveAsPrefabAsset(built, path);
            }
            finally
            {
                Object.DestroyImmediate(built);
            }

            return AssetDatabase.LoadAssetAtPath<ParticleSystem>(path);
        }

        // 透明混合、不写深度；队列用 URP 的 _QueueOffset 定，在材质面板里改别的设置也不丢
        static Material EnsureMaterial(string path, int renderQueue)
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                return existing;
            }

            Shader shader = Shader.Find(ParticleShaderName);
            if (shader == null)
            {
                throw new InvalidOperationException("找不到 URP 的粒子着色器 " + ParticleShaderName);
            }

            Material material = new Material(shader);
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", AlphaBlend);
            material.SetFloat("_QueueOffset", renderQueue - 3000);
            material.SetColor("_BaseColor", Color.white);
            Texture2D texture = AssetDatabase.GetBuiltinExtraResource<Texture2D>(ParticleTextureName);
            if (texture == null)
            {
                Debug.LogWarning("[SpreadEffectAssets] 找不到内置的粒子贴图 " + ParticleTextureName + "，光点会是方的");
            }

            material.SetTexture("_BaseMap", texture);
            BaseShaderGUI.SetMaterialKeywords(material);
            SceneBuildUtility.EnsureFolder(System.IO.Path.GetDirectoryName(path).Replace('\\', '/'));
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        // 波前光点：由 SpreadFrontEffect 逐个发射，自己不发；慢慢往上飘、变小、淡出
        static GameObject BuildFront(Material material)
        {
            GameObject root = new GameObject("FrontSparkle");
            ParticleSystem system = root.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = system.main;
            main.duration = 1f;
            main.loop = true;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.12f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.08f);
            main.startColor = new ParticleSystem.MinMaxGradient(Gold, Amber);
            main.gravityModifier = -0.03f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 6000;
            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = false;
            FadeAndShrink(system, 0.3f);
            SetRenderer(root, material);
            return root;
        }

        // 手掌处的一团光：一圈向外飞的光点，加中间一下闪光（子物体）
        static GameObject BuildBurst(Material material)
        {
            GameObject root = new GameObject("PalmBurst");
            ParticleSystem sparks = root.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = sparks.main;
            main.duration = 0.6f;
            main.loop = false;
            main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 1.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.04f);
            main.startColor = new ParticleSystem.MinMaxGradient(Gold, WarmWhite);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 200;
            ParticleSystem.EmissionModule emission = sparks.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 60) });
            ParticleSystem.ShapeModule shape = sparks.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.03f;
            FadeAndShrink(sparks, 0.2f);
            SetRenderer(root, material);

            GameObject flashObject = new GameObject("Flash");
            flashObject.transform.SetParent(root.transform, false);
            ParticleSystem flash = flashObject.AddComponent<ParticleSystem>();
            ParticleSystem.MainModule flashMain = flash.main;
            flashMain.duration = 0.3f;
            flashMain.loop = false;
            flashMain.playOnAwake = false;
            flashMain.startLifetime = 0.25f;
            flashMain.startSpeed = 0f;
            flashMain.startSize = 0.2f;
            flashMain.startColor = new Color(WarmWhite.r, WarmWhite.g, WarmWhite.b, 0.8f);
            flashMain.simulationSpace = ParticleSystemSimulationSpace.World;
            flashMain.maxParticles = 1;
            ParticleSystem.EmissionModule flashEmission = flash.emission;
            flashEmission.rateOverTime = 0f;
            flashEmission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
            ParticleSystem.ShapeModule flashShape = flash.shape;
            flashShape.enabled = false;
            FadeAndShrink(flash, 1.4f);
            SetRenderer(flashObject, material);
            return root;
        }

        // 透明度先升后降，大小从 1 变到 endSize
        static void FadeAndShrink(ParticleSystem system, float endSize)
        {
            Gradient fade = new Gradient();
            fade.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.1f), new GradientAlphaKey(0.8f, 0.6f), new GradientAlphaKey(0f, 1f) });
            ParticleSystem.ColorOverLifetimeModule color = system.colorOverLifetime;
            color.enabled = true;
            color.color = new ParticleSystem.MinMaxGradient(fade);
            ParticleSystem.SizeOverLifetimeModule size = system.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, endSize));
        }

        static void SetRenderer(GameObject owner, Material material)
        {
            ParticleSystemRenderer renderer = owner.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }
}
