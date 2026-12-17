using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace FestivalSIM.Flow.EditorTools
{
    /// <summary>
    /// 两个起步用的节日：Daily（只有根物体和灯，教室由上层的 Classroom.EditorTools 放）、
    /// Sample（演示怎样拿数据、怎样暂时不让切走；开发用，在 Scenes/Dev/、不在顺序里）
    /// 生成入口（菜单、批处理）在 Classroom.EditorTools.ClassroomSceneTools
    /// </summary>
    public static class StarterFestivalBuilder
    {
        public const string DailyName = "Daily";
        public const string SampleName = "Sample";
        public const string SampleScenePath = "Assets/FestivalSIM/Scenes/Dev/Sample.unity";

        // Sample 的组件按类型名找：Flow.EditorTools 不引用节日的程序集
        const string StatusDisplayType = "FestivalSIM.Sample.SampleStatusDisplay, FestivalSIM.Sample";
        const string LeaveLockType = "FestivalSIM.Sample.SampleLeaveLock, FestivalSIM.Sample";

        const int StatusFontSize = 36;

        static readonly Color BarBackColor = new Color(0.25f, 0.25f, 0.25f, 1f);
        static readonly Color BarColor = new Color(0.3f, 0.85f, 0.4f, 1f);

        /// <summary>
        /// 新开 Daily 场景：只有根物体和灯（Daily 暂时没有代码，不建程序集）；还没存盘，
        /// 上层放好教室后用 FestivalSceneCreator.SaveFestivalScene 存
        /// </summary>
        public static Scene CreateDaily(out Transform root)
        {
            return FestivalSceneCreator.NewFestivalScene(DailyName, out root);
        }

        /// <summary>
        /// 生成 Scenes/Dev/Sample.unity 并存盘；原来在 Scenes/Festivals/ 的先挪过来（保留 GUID）、移出顺序
        /// Sample 不放教室，留着占位的地面
        /// </summary>
        public static void BuildSample()
        {
            string oldPath = FestivalSceneCreator.ScenePathFor(SampleName);
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(oldPath) != null)
            {
                string error = AssetDatabase.MoveAsset(oldPath, SampleScenePath);
                if (!string.IsNullOrEmpty(error))
                {
                    throw new InvalidOperationException("挪 Sample 场景失败：" + error);
                }
            }

            FestivalSceneCreator.RemoveFromSequence(oldPath);
            FestivalSceneCreator.EnsureModule(SampleName);
            Type statusType = SceneBuildUtility.FindFestivalType(StatusDisplayType);
            Type leaveLockType = SceneBuildUtility.FindFestivalType(LeaveLockType);

            Scene scene = FestivalSceneCreator.NewFestivalScene(SampleName, out Transform root);
            FestivalScene festival = root.GetComponent<FestivalScene>();
            Material material = PlaceholderContent.DefaultMaterial();
            PlaceholderContent.CreatePrimitive(PrimitiveType.Plane, "Floor", root, Vector3.zero, Vector3.one, material);
            PlaceholderContent.CreatePrimitive(PrimitiveType.Sphere, "Ball", root, new Vector3(-0.8f, 1f, 2f), Vector3.one * 0.3f, material);
            PlaceholderContent.CreatePrimitive(PrimitiveType.Sphere, "Ball", root, new Vector3(0f, 1.2f, 2.3f), Vector3.one * 0.3f, material);
            PlaceholderContent.CreatePrimitive(PrimitiveType.Sphere, "Ball", root, new Vector3(0.8f, 1f, 2f), Vector3.one * 0.3f, material);
            PlaceholderContent.CreateLabel(root, "Name Label", "示例节日", new Vector3(0f, 2.2f, 3f));
            CreateStatusPanel(root, statusType, festival);

            GameObject lockObject = new GameObject("Leave Lock");
            lockObject.transform.SetParent(root, false);
            Component leaveLock = lockObject.AddComponent(leaveLockType);
            SceneBuildUtility.SetReference(leaveLock, "_festival", festival);

            if (!EditorSceneManager.SaveScene(scene, SampleScenePath))
            {
                throw new InvalidOperationException("保存场景失败：" + SampleScenePath);
            }

            Debug.Log("[StarterFestivalBuilder] 已生成 " + SampleScenePath);
        }

        // 状态牌：上面是文字，下面是麦克风电平条（SampleStatusDisplay 横向缩放 Bar）
        static void CreateStatusPanel(Transform root, Type statusType, FestivalScene festival)
        {
            RectTransform canvas = PlaceholderContent.CreateCanvas(root, "Status Panel", new Vector3(0f, 1.3f, 1.5f), new Vector2(700f, 260f));
            Text text = PlaceholderContent.CreateText(canvas, StatusFontSize, new Vector2(0f, 0.35f), Vector2.one);
            text.text = "状态";
            RectTransform barBack = PlaceholderContent.CreateImage(canvas, "Level Bar Back", BarBackColor, new Vector2(0.05f, 0.1f), new Vector2(0.95f, 0.25f));
            RectTransform bar = PlaceholderContent.CreateImage(barBack, "Level Bar", BarColor, Vector2.zero, Vector2.one);
            bar.pivot = new Vector2(0f, 0.5f);
            bar.localScale = new Vector3(0f, 1f, 1f);

            Component display = canvas.gameObject.AddComponent(statusType);
            SceneBuildUtility.SetReference(display, "_text", text);
            SceneBuildUtility.SetReference(display, "_levelBar", bar);
            SceneBuildUtility.SetReference(display, "_festival", festival);
        }
    }
}
