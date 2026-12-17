using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace FestivalSIM.Build.EditorTools
{
    /// <summary>
    /// 管理全工程的渲染设置：Windows 只用 D3D12、Gamma 色彩空间、每个 URP 渲染器上恰好一个 3DGS 渲染功能
    /// 3DGS 插件（gsplat-unity）缺了其中任何一项都画不出高斯，而且不报错，所以打包前要检查
    /// 读设置（ReadSnapshot）和判断（FindProblems）分开，判断是纯函数，测试用手造的快照
    /// </summary>
    public static class RenderingSetup
    {
        /// <summary>
        /// gsplat-unity 的 URP 渲染功能；插件里是内部类，按类型全名找
        /// </summary>
        public const string GsplatFeatureTypeName = "Gsplat.GsplatURPFeature, Gsplat";

        /// <summary>
        /// gsplat-unity 的设置资产类型；插件第一次读设置时在 Assets/Gsplat/Settings/Resources/ 下建它
        /// </summary>
        public const string GsplatSettingsTypeName = "Gsplat.GsplatSettings, Gsplat";

        /// <summary>
        /// 3DGS 插件分几档绘制先后（GsplatSettings.MaxRenderOrder）：节日切换的过渡里旧教室 0 档、新教室 2 档，中间一档备用
        /// </summary>
        public const int RequiredGsplatRenderOrders = 3;

        const string GsplatRenderOrderField = "MaxRenderOrder";

        public const ColorSpace RequiredColorSpace = ColorSpace.Gamma;
        public static readonly GraphicsDeviceType[] RequiredWindowsGraphicsApis = { GraphicsDeviceType.Direct3D12 };

        const BuildTarget WindowsTarget = BuildTarget.StandaloneWindows64;
        const string RendererDataListProperty = "m_RendererDataList";
        const string RendererFeaturesProperty = "m_RendererFeatures";
        const string RendererFeatureMapProperty = "m_RendererFeatureMap";

        /// <summary>
        /// 一份管线资产的路径和 MSAA 采样数
        /// </summary>
        public sealed class PipelineInfo
        {
            public string Path;
            public int MsaaSampleCount;
        }

        /// <summary>
        /// 一个 URP 渲染器的路径和它上面 3DGS 渲染功能的个数
        /// </summary>
        public sealed class RendererInfo
        {
            public string Path;
            public int GsplatFeatureCount;
        }

        /// <summary>
        /// 判断要用到的全部设置，读一次存下来；测试里手造
        /// </summary>
        public sealed class Snapshot
        {
            public bool UsesDefaultWindowsGraphicsApis;
            public GraphicsDeviceType[] WindowsGraphicsApis = Array.Empty<GraphicsDeviceType>();
            public ColorSpace ColorSpace;
            public bool GsplatFeatureTypeFound;
            public bool GsplatSettingsExists;
            public int GsplatMaxRenderOrder;
            public List<PipelineInfo> Pipelines = new List<PipelineInfo>();
            public List<RendererInfo> Renderers = new List<RendererInfo>();
        }

        /// <summary>
        /// 读出当前工程的渲染设置
        /// </summary>
        public static Snapshot ReadSnapshot()
        {
            Type featureType = FindGsplatFeatureType();
            Snapshot snapshot = new Snapshot
            {
                UsesDefaultWindowsGraphicsApis = PlayerSettings.GetUseDefaultGraphicsAPIs(WindowsTarget),
                WindowsGraphicsApis = PlayerSettings.GetGraphicsAPIs(WindowsTarget),
                ColorSpace = PlayerSettings.colorSpace,
                GsplatFeatureTypeFound = featureType != null,
                GsplatSettingsExists = GsplatSettingsExists(),
                GsplatMaxRenderOrder = ReadGsplatRenderOrders(),
            };

            foreach (UniversalRenderPipelineAsset pipeline in ProjectPipelines())
            {
                snapshot.Pipelines.Add(new PipelineInfo
                {
                    Path = AssetDatabase.GetAssetPath(pipeline),
                    MsaaSampleCount = pipeline.msaaSampleCount,
                });
            }

            foreach (ScriptableRendererData renderer in ProjectRenderers())
            {
                snapshot.Renderers.Add(new RendererInfo
                {
                    Path = AssetDatabase.GetAssetPath(renderer),
                    GsplatFeatureCount = CountFeatures(renderer, featureType),
                });
            }

            return snapshot;
        }

        /// <summary>
        /// 逐条列出不合格的设置；空表示全部合格
        /// </summary>
        public static List<string> FindProblems(Snapshot snapshot)
        {
            List<string> problems = new List<string>();

            if (snapshot.UsesDefaultWindowsGraphicsApis)
            {
                problems.Add("Windows 用的是自动图形接口（默认 DX11），要关掉自动、只用 Direct3D12");
            }
            else if (!snapshot.WindowsGraphicsApis.SequenceEqual(RequiredWindowsGraphicsApis))
            {
                problems.Add("Windows 的图形接口是 " + string.Join("、", snapshot.WindowsGraphicsApis) + "，要只用 Direct3D12");
            }

            if (snapshot.ColorSpace != RequiredColorSpace)
            {
                problems.Add("色彩空间是 " + snapshot.ColorSpace + "，要用 " + RequiredColorSpace + "（3DGS 按 Gamma 训练，Linear 下半透明混合不对）");
            }

            if (!snapshot.GsplatFeatureTypeFound)
            {
                problems.Add("找不到 3DGS 插件的渲染功能类型 " + GsplatFeatureTypeName + "；插件没装好或改了名字");
            }

            if (!snapshot.GsplatSettingsExists)
            {
                problems.Add("3DGS 插件的设置资产 GsplatSettings 不在；运行 RenderingSetup.ApplyBatch 让插件建出来");
            }
            else if (snapshot.GsplatMaxRenderOrder < RequiredGsplatRenderOrders)
            {
                problems.Add("3DGS 插件的绘制先后只有 " + snapshot.GsplatMaxRenderOrder + " 档，节日切换的过渡要 "
                    + RequiredGsplatRenderOrders + " 档（旧教室 0 档、新教室 2 档）；运行 RenderingSetup.ApplyBatch");
            }

            if (snapshot.Pipelines.Count == 0)
            {
                problems.Add("质量档和图形设置里都没有 URP 管线资产");
            }

            foreach (PipelineInfo pipeline in snapshot.Pipelines)
            {
                if (pipeline.MsaaSampleCount <= 1)
                {
                    problems.Add("管线资产 " + pipeline.Path + " 关了 MSAA；VR 里要开着");
                }
            }

            if (snapshot.Renderers.Count == 0)
            {
                problems.Add("管线资产里没有 URP 渲染器");
            }

            foreach (RendererInfo renderer in snapshot.Renderers)
            {
                if (renderer.GsplatFeatureCount != 1)
                {
                    problems.Add("渲染器 " + renderer.Path + " 上有 " + renderer.GsplatFeatureCount + " 个 3DGS 渲染功能，应为 1 个");
                }
            }

            return problems;
        }

        /// <summary>
        /// 当前工程的渲染设置有哪些不合格
        /// </summary>
        public static List<string> Check()
        {
            return FindProblems(ReadSnapshot());
        }

        /// <summary>
        /// 把渲染设置改到合格：Windows 只用 D3D12、Gamma、每个渲染器补上 3DGS 渲染功能、让插件建出设置资产并开到 3 档绘制先后；可以重复执行
        /// </summary>
        public static void Apply()
        {
            Type featureType = FindGsplatFeatureType();
            if (featureType == null)
            {
                throw new InvalidOperationException("找不到 3DGS 插件的渲染功能类型 " + GsplatFeatureTypeName);
            }

            PlayerSettings.SetUseDefaultGraphicsAPIs(WindowsTarget, false);
            PlayerSettings.SetGraphicsAPIs(WindowsTarget, RequiredWindowsGraphicsApis);
            PlayerSettings.colorSpace = RequiredColorSpace;

            foreach (ScriptableRendererData renderer in ProjectRenderers())
            {
                if (CountFeatures(renderer, featureType) == 0)
                {
                    AddFeature(renderer, featureType);
                }
            }

            CreateGsplatSettings();
            RaiseGsplatRenderOrders();
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Build.EditorTools.RenderingSetup.ApplyBatch
        /// 改完再检查一遍，全部合格以退出码 0 结束
        /// </summary>
        public static void ApplyBatch()
        {
            RunBatch(true);
        }

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Build.EditorTools.RenderingSetup.CheckBatch
        /// 全部合格以退出码 0 结束，并打印 RENDERING_CHECK_OK
        /// </summary>
        public static void CheckBatch()
        {
            RunBatch(false);
        }

        static void RunBatch(bool apply)
        {
            int exitCode = 1;
            try
            {
                if (apply)
                {
                    Apply();
                }

                List<string> problems = Check();
                foreach (string problem in problems)
                {
                    Debug.LogError("[RenderingSetup] " + problem);
                }

                if (problems.Count == 0)
                {
                    Debug.Log("RENDERING_CHECK_OK");
                    exitCode = 0;
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                EditorApplication.Exit(exitCode);
            }
        }

        /// <summary>
        /// 各质量档和图形设置里用到的 URP 管线资产，去重
        /// </summary>
        static List<UniversalRenderPipelineAsset> ProjectPipelines()
        {
            List<UniversalRenderPipelineAsset> pipelines = new List<UniversalRenderPipelineAsset>();
            for (int level = 0; level < QualitySettings.names.Length; level++)
            {
                AddPipeline(pipelines, QualitySettings.GetRenderPipelineAssetAt(level));
            }

            AddPipeline(pipelines, GraphicsSettings.defaultRenderPipeline);
            return pipelines;
        }

        static void AddPipeline(List<UniversalRenderPipelineAsset> pipelines, RenderPipelineAsset asset)
        {
            if (asset is UniversalRenderPipelineAsset pipeline && !pipelines.Contains(pipeline))
            {
                pipelines.Add(pipeline);
            }
        }

        /// <summary>
        /// 这些管线资产引用的渲染器，去重；渲染器列表是管线资产的序列化字段，接口不公开
        /// </summary>
        static List<ScriptableRendererData> ProjectRenderers()
        {
            List<ScriptableRendererData> renderers = new List<ScriptableRendererData>();
            foreach (UniversalRenderPipelineAsset pipeline in ProjectPipelines())
            {
                SerializedProperty list = new SerializedObject(pipeline).FindProperty(RendererDataListProperty);
                for (int i = 0; i < list.arraySize; i++)
                {
                    if (list.GetArrayElementAtIndex(i).objectReferenceValue is ScriptableRendererData renderer && !renderers.Contains(renderer))
                    {
                        renderers.Add(renderer);
                    }
                }
            }

            return renderers;
        }

        static int CountFeatures(ScriptableRendererData renderer, Type featureType)
        {
            if (featureType == null)
            {
                return 0;
            }

            return renderer.rendererFeatures.Count(feature => feature != null && feature.GetType() == featureType);
        }

        /// <summary>
        /// 照 URP 编辑器"Add Renderer Feature"的做法加：功能作为子资产存进渲染器资产，同时登记进功能列表和对照表
        /// </summary>
        static void AddFeature(ScriptableRendererData renderer, Type featureType)
        {
            ScriptableRendererFeature feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(featureType);
            feature.name = featureType.Name;
            AssetDatabase.AddObjectToAsset(feature, renderer);
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out string _, out long localId))
            {
                throw new InvalidOperationException("渲染功能没能存进渲染器资产 " + AssetDatabase.GetAssetPath(renderer));
            }

            SerializedObject serialized = new SerializedObject(renderer);
            SerializedProperty features = serialized.FindProperty(RendererFeaturesProperty);
            SerializedProperty map = serialized.FindProperty(RendererFeatureMapProperty);
            features.arraySize++;
            features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
            map.arraySize++;
            map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
            serialized.ApplyModifiedProperties();
            EditorUtility.SetDirty(renderer);
            Debug.Log("[RenderingSetup] 给 " + AssetDatabase.GetAssetPath(renderer) + " 加了 " + featureType.Name);
        }

        /// <summary>
        /// 读一次插件的设置实例，插件发现资产不在时会自己建；批处理不跑 PlayerLoop，不会自动建
        /// </summary>
        static void CreateGsplatSettings()
        {
            if (GsplatSettingsExists())
            {
                return;
            }

            Type settingsType = Type.GetType(GsplatSettingsTypeName);
            Object instance = settingsType?.GetProperty("Instance")?.GetValue(null) as Object;
            if (instance == null)
            {
                throw new InvalidOperationException("没能让 3DGS 插件建出设置资产 " + GsplatSettingsTypeName);
            }
        }

        // 设置资产按类型名找、按字段名读写，Build 不引用插件的程序集；只读时直接读资产文件的文本：
        // 载入资产会触发插件建排序器，没有显卡（-nographics）时报找不到计算着色器内核
        static int ReadGsplatRenderOrders()
        {
            string[] guids = AssetDatabase.FindAssets("t:GsplatSettings");
            if (guids.Length == 0)
            {
                return 0;
            }

            string prefix = GsplatRenderOrderField + ":";
            foreach (string line in File.ReadLines(AssetDatabase.GUIDToAssetPath(guids[0])))
            {
                string trimmed = line.Trim();
                if (trimmed.StartsWith(prefix, StringComparison.Ordinal)
                    && int.TryParse(trimmed.Substring(prefix.Length).Trim(), out int orders))
                {
                    return orders;
                }
            }

            return 0;
        }

        static void RaiseGsplatRenderOrders()
        {
            SerializedObject settings = LoadGsplatSettings();
            if (settings == null)
            {
                throw new InvalidOperationException("找不到 3DGS 插件的设置资产");
            }

            SerializedProperty orders = settings.FindProperty(GsplatRenderOrderField);
            if (orders.longValue < RequiredGsplatRenderOrders)
            {
                orders.longValue = RequiredGsplatRenderOrders;
                settings.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(settings.targetObject);
            }
        }

        static SerializedObject LoadGsplatSettings()
        {
            string[] guids = AssetDatabase.FindAssets("t:GsplatSettings");
            if (guids.Length == 0)
            {
                return null;
            }

            Object asset = AssetDatabase.LoadAssetAtPath<Object>(AssetDatabase.GUIDToAssetPath(guids[0]));
            return asset != null ? new SerializedObject(asset) : null;
        }

        static bool GsplatSettingsExists()
        {
            return AssetDatabase.FindAssets("t:GsplatSettings").Length > 0;
        }

        static Type FindGsplatFeatureType()
        {
            Type type = Type.GetType(GsplatFeatureTypeName);
            if (type == null || !typeof(ScriptableRendererFeature).IsAssignableFrom(type))
            {
                return null;
            }

            return type;
        }
    }
}
