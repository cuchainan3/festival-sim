using System;
using FestivalSIM.Flow.EditorTools;
using FestivalSIM.Splat.EditorTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FestivalSIM.Classroom.EditorTools
{
    /// <summary>
    /// 主场景、起步节日、三个节日场景的生成入口：骨架由 Flow 的工具建，这里装上教室的部分
    /// 入口放在这一层，交互框架的工具就不用依赖 Classroom 和 Splat
    /// </summary>
    public static class ClassroomSceneTools
    {
        /// <summary>
        /// 顺序里 Daily 之后的三个节日，名字和教室资产名对应（B311Christmas 等）
        /// </summary>
        public static readonly string[] Festivals = { "Christmas", "Halloween", "SpringFestival" };

        [MenuItem("FestivalSIM/生成主场景")]
        public static void BuildMain()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            BuildMainScene();
        }

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Classroom.EditorTools.ClassroomSceneTools.BuildMainBatch，退出码 0 成功、1 失败
        /// </summary>
        public static void BuildMainBatch()
        {
            SceneBuildUtility.RunBatch(BuildMainScene);
        }

        [MenuItem("FestivalSIM/生成起步节日（Daily 放教室、Sample）")]
        public static void BuildStarter()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            BuildStarterFestivals();
        }

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Classroom.EditorTools.ClassroomSceneTools.BuildStarterBatch
        /// </summary>
        public static void BuildStarterBatch()
        {
            SceneBuildUtility.RunBatch(BuildStarterFestivals);
        }

        [MenuItem("FestivalSIM/新建圣诞、万圣、春节场景并放教室")]
        public static void CreateFestivals()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            CreateFestivalScenes();
        }

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Classroom.EditorTools.ClassroomSceneTools.CreateFestivalsBatch
        /// 已有的节日场景不动（组员在里面做东西）；教室没导入的先不放，导入后用 ClassroomInstaller.InstallBatch 补
        /// </summary>
        public static void CreateFestivalsBatch()
        {
            SceneBuildUtility.RunBatch(CreateFestivalScenes);
        }

        // 3DGS 和 ReGS 都在黑色背景上训练，教室的缝隙、窗外露出的也用黑色；切换时从手掌扩散的过渡接到 FestivalFlow 上，配默认的光点
        static void BuildMainScene()
        {
            Scene scene = MainSceneBuilder.CreateScene();
            SplatSceneUtility.UseBlackBackground(FindCamera(scene));
            GameObject spreadObject = new GameObject("Classroom Spread");
            SceneManager.MoveGameObjectToScene(spreadObject, scene);
            ClassroomSpread spread = spreadObject.AddComponent<ClassroomSpread>();
            SceneBuildUtility.SetReference(spread, "_defaultFrontEffect", SpreadEffectAssets.FrontSparkle());
            SceneBuildUtility.SetReference(spread, "_palmBurst", SpreadEffectAssets.PalmBurst());
            MainSceneBuilder.ConnectTransition(scene, spread, spread.TimeoutSeconds);
            MainSceneBuilder.Save(scene);
        }

        static void BuildStarterFestivals()
        {
            Scene daily = StarterFestivalBuilder.CreateDaily(out Transform root);
            ClassroomInstaller.Install(root, StarterFestivalBuilder.DailyName);
            string path = FestivalSceneCreator.SaveFestivalScene(daily, StarterFestivalBuilder.DailyName);
            Debug.Log("[ClassroomSceneTools] 已生成 " + path);
            StarterFestivalBuilder.BuildSample();
        }

        // 不建节日的程序集：还没有代码，空程序集每次编译都会警告（组员要写代码时用"新建节日"补）
        static void CreateFestivalScenes()
        {
            foreach (string festival in Festivals)
            {
                string path = FestivalSceneCreator.ScenePathFor(festival);
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null)
                {
                    Debug.Log("[ClassroomSceneTools] " + path + " 已有，不动");
                    continue;
                }

                Scene scene = FestivalSceneCreator.NewFestivalScene(festival, out Transform root);
                ClassroomInstaller.Install(root, festival);
                FestivalSceneCreator.SaveFestivalScene(scene, festival);
                Debug.Log("[ClassroomSceneTools] 已新建 " + path);
            }
        }

        static Camera FindCamera(Scene scene)
        {
            Camera found = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Camera camera in root.GetComponentsInChildren<Camera>(true))
                {
                    if (found != null)
                    {
                        throw new InvalidOperationException("主场景里不止一个相机");
                    }

                    found = camera;
                }
            }

            if (found == null)
            {
                throw new InvalidOperationException("主场景里没有相机");
            }

            return found;
        }
    }
}
