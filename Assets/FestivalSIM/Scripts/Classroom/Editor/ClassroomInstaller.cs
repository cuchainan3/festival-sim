using System;
using FestivalSIM.Flow;
using FestivalSIM.Flow.EditorTools;
using FestivalSIM.Splat.EditorTools;
using Gsplat;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FestivalSIM.Classroom.EditorTools
{
    /// <summary>
    /// 给节日场景放教室：根物体下一个 Classroom 物体，挂这个节日那份教室的 GsplatRenderer 和 FestivalClassroom
    /// 节日名配资产名：Daily 配日常版 B311，别的节日配 B311 后接节日名；资产没导入时不放
    /// </summary>
    public static class ClassroomInstaller
    {
        public const string ObjectName = "Classroom";

        /// <summary>
        /// 节日用哪份教室：Daily 用 B311，Christmas 用 B311Christmas
        /// </summary>
        public static string AssetNameFor(string festivalName)
        {
            if (festivalName == StarterFestivalBuilder.DailyName)
            {
                return SplatNames.Daily;
            }

            return SplatNames.AssetName(festivalName);
        }

        /// <summary>
        /// 这个节日的教室资产；没导入时是 null
        /// </summary>
        public static GsplatAsset FindAsset(string festivalName)
        {
            return AssetDatabase.LoadAssetAtPath<GsplatAsset>(SplatImportCommand.PlyPath(AssetNameFor(festivalName)));
        }

        /// <summary>
        /// 在节日根物体下建教室物体，已有的先删掉再建；资产没导入时什么都不改，返回 false
        /// 教室在世界原点、不转不缩放（各版本训练前已对齐到教室的世界坐标）
        /// </summary>
        public static bool Install(Transform root, string festivalName)
        {
            GsplatAsset asset = FindAsset(festivalName);
            if (asset == null)
            {
                Debug.LogWarning("[ClassroomInstaller] " + festivalName + " 的教室 " + AssetNameFor(festivalName)
                    + " 还没导入，先不放；导入后运行 InstallBatch -festivalName " + festivalName);
                return false;
            }

            // 组员在旧教室物体上配的光点和声音，换教室时带过去
            ParticleSystem frontEffect = null;
            AudioClip startClip = null;
            Transform old = root.Find(ObjectName);
            if (old != null)
            {
                FestivalClassroom oldClassroom = old.GetComponent<FestivalClassroom>();
                if (oldClassroom != null)
                {
                    frontEffect = oldClassroom.FrontEffect;
                    startClip = oldClassroom.StartClip;
                }

                UnityEngine.Object.DestroyImmediate(old.gameObject);
            }

            GsplatRenderer renderer = SplatSceneUtility.CreateSplat(root.gameObject.scene, ObjectName, asset, Vector3.zero, Quaternion.identity, 1f);
            renderer.transform.SetParent(root, true);
            renderer.transform.SetSiblingIndex(0);
            FestivalClassroom.Configure(renderer);
            FestivalClassroom classroom = renderer.gameObject.AddComponent<FestivalClassroom>();
            classroom.FrontEffect = frontEffect;
            classroom.StartClip = startClip;
            Debug.Log("[ClassroomInstaller] " + festivalName + " 放了教室 " + asset.name + "（" + asset.SplatCount + " 个高斯）");
            return true;
        }

        [MenuItem("FestivalSIM/给当前节日场景放教室")]
        public static void InstallIntoActiveScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            Transform root = FindFestivalRoot(scene);
            if (Install(root, scene.name))
            {
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
        }

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Classroom.EditorTools.ClassroomInstaller.InstallBatch -festivalName 名字
        /// 打开 Scenes/Festivals/名字.unity 放教室并存盘；资产没导入算失败，退出码 1
        /// </summary>
        public static void InstallBatch()
        {
            SceneBuildUtility.RunBatch(() =>
            {
                string festivalName = SceneBuildUtility.GetCommandLineValue(FestivalSceneCreator.NameArgument);
                if (string.IsNullOrEmpty(festivalName))
                {
                    throw new InvalidOperationException("没有给节日名（" + FestivalSceneCreator.NameArgument + " 名字）");
                }

                Scene scene = EditorSceneManager.OpenScene(FestivalSceneCreator.ScenePathFor(festivalName), OpenSceneMode.Single);
                if (!Install(FindFestivalRoot(scene), festivalName))
                {
                    throw new InvalidOperationException(festivalName + " 的教室还没导入");
                }

                if (!EditorSceneManager.SaveScene(scene))
                {
                    throw new InvalidOperationException("保存场景失败：" + scene.path);
                }
            });
        }

        /// <summary>
        /// 节日场景唯一挂 FestivalScene 的根物体
        /// </summary>
        public static Transform FindFestivalRoot(Scene scene)
        {
            foreach (GameObject candidate in scene.GetRootGameObjects())
            {
                if (candidate.GetComponent<FestivalScene>() != null)
                {
                    return candidate.transform;
                }
            }

            throw new InvalidOperationException(scene.path + " 里没有挂 FestivalScene 的根物体，不是节日场景");
        }
    }
}
