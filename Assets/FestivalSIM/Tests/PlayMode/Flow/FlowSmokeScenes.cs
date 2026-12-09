#if UNITY_EDITOR
using System;
using FestivalSIM.Flow;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FestivalSIM.Tests.PlayMode
{
    /// <summary>
    /// 切换冒烟测试用的两个极简节日场景（只有挂 FestivalScene 的根物体），由这里生成后入库
    /// 批处理入口：-executeMethod FestivalSIM.Tests.PlayMode.FlowSmokeScenes.BuildBatch
    /// </summary>
    public static class FlowSmokeScenes
    {
        public const string Folder = "Assets/FestivalSIM/Tests/PlayMode/Flow/Scenes";
        public const string FirstName = "FlowSmokeFirst";
        public const string SecondName = "FlowSmokeSecond";

        public static string PathOf(string sceneName)
        {
            return Folder + "/" + sceneName + ".unity";
        }

        public static void BuildBatch()
        {
            int exitCode = 1;
            try
            {
                Build();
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

        static void Build()
        {
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets/FestivalSIM/Tests/PlayMode/Flow", "Scenes");
            }

            foreach (string sceneName in new[] { FirstName, SecondName })
            {
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                new GameObject(sceneName).AddComponent<FestivalScene>();
                if (!EditorSceneManager.SaveScene(scene, PathOf(sceneName)))
                {
                    throw new InvalidOperationException("保存场景失败：" + PathOf(sceneName));
                }
            }

            Debug.Log("[FlowSmokeScenes] 已生成 " + PathOf(FirstName) + "、" + PathOf(SecondName));
        }
    }
}
#endif
