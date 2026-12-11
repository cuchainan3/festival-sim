using System;
using System.IO;
using FestivalSIM.Interaction;
using FestivalSIM.Interaction.EditorTools;
using Gsplat;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FestivalSIM.Splat.EditorTools
{
    /// <summary>
    /// 生成查看场景 Scenes/Dev/B311Viewer.unity：XR Origin（不能移动，只靠真走）和 B311 教室都在原点
    /// 训练数据在训练前已对齐到教室的世界坐标（米、地面 0、原点是地上的记号、+Z 朝标志物），所以不转不缩放
    /// 节日版本（如 B311Christmas）同样摆，生成 Scenes/Dev/B311Viewer_Christmas.unity；要先用 SplatImportCommand 导入
    /// </summary>
    public static class B311ViewerSceneBuilder
    {
        const string SceneFolder = "Assets/FestivalSIM/Scenes/Dev/";
        const string SceneStem = "B311Viewer";
        public const string ScenePath = SceneFolder + SceneStem + ".unity";
        public const string SplatName = "B311";

        // XRI 示例里的 XR Interaction Simulator 预制体，和主场景用的同一个
        const string SimulatorPrefabGuid = "58d0a4ac86f2348deb02f3880c71378e";
        const string SimulatorPrefabField = "_simulatorPrefab";
        const string EditorOnlyTag = "EditorOnly";

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Splat.EditorTools.B311ViewerSceneBuilder.BuildBatch [-splatName 名字]
        /// 不给名字时生成日常版的 B311Viewer.unity；成功打印 B311_VIEWER_SCENE_DONE，以退出码 0 结束
        /// </summary>
        public static void BuildBatch()
        {
            int exitCode = 1;
            try
            {
                string splatName;
                if (!SplatImportCommand.TryGetArgument(SplatImportCommand.NameArgument, out splatName))
                {
                    splatName = SplatName;
                }

                Build(splatName);
                Debug.Log("B311_VIEWER_SCENE_DONE");
                exitCode = 0;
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

        public static void Build()
        {
            Build(SplatName);
        }

        /// <summary>
        /// 按导入的资产名生成查看场景：B311 是日常版，B311Christmas 这类节日版本的场景名后面接节日名
        /// </summary>
        public static void Build(string splatName)
        {
            string scenePath = ScenePathFor(splatName);
            GsplatAsset asset = SplatSceneUtility.LoadAsset(splatName);
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            XROrigin origin = XrRigBuilder.Create(SplatViewerSceneBuilder.XrOriginPrefabGuid, scene);
            SplatSceneUtility.UseBlackBackground(origin.Camera);
            SplatSceneUtility.CreateSplat(scene, splatName, asset, Vector3.zero, Quaternion.identity, 1f);
            CreateSimulatorFallback(scene);

            if (!EditorSceneManager.SaveScene(scene, scenePath))
            {
                throw new IOException("场景保存失败：" + scenePath);
            }

            Debug.Log("[B311Viewer] " + splatName + "：" + asset.SplatCount + " 个高斯，场景 " + scenePath);
        }

        /// <summary>
        /// B311 → B311Viewer.unity；B311Christmas → B311Viewer_Christmas.unity；不是 B311 开头的名字不认
        /// </summary>
        public static string ScenePathFor(string splatName)
        {
            if (splatName == SplatName)
            {
                return ScenePath;
            }

            if (!splatName.StartsWith(SplatName, StringComparison.Ordinal) || splatName.Length == SplatName.Length)
            {
                throw new ArgumentException("查看场景只给 B311 和它的节日版本（B311 后面接节日名）生成：" + splatName);
            }

            return SceneFolder + SceneStem + "_" + splatName.Substring(SplatName.Length) + ".unity";
        }

        // 标了 EditorOnly 的物体打包时被去掉，对模拟器预制体的引用也就不进包；查看场景不用吹气，麦克风不接
        static void CreateSimulatorFallback(Scene scene)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(SimulatorPrefabGuid));
            if (prefab == null)
            {
                throw new InvalidOperationException("找不到模拟器预制体，GUID " + SimulatorPrefabGuid);
            }

            GameObject fallbackObject = new GameObject("Simulator Fallback (Editor only)");
            fallbackObject.tag = EditorOnlyTag;
            SceneManager.MoveGameObjectToScene(fallbackObject, scene);
            SimulatorFallback fallback = fallbackObject.AddComponent<SimulatorFallback>();

            SerializedObject serialized = new SerializedObject(fallback);
            serialized.FindProperty(SimulatorPrefabField).objectReferenceValue = prefab;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
