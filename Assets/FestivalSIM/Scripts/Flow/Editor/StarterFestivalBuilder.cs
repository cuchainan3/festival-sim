using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace FestivalSIM.Flow.EditorTools
{
    /// <summary>
    /// 生成两个起步用的节日：Daily（占位的地面和课桌，以后放 B311 教室）、Sample（演示怎样拿数据、怎样暂时不让切走）
    /// 只覆盖这两个场景；模块和顺序里没有它们时由新建节日的步骤补上，已有的不动
    /// </summary>
    public static class StarterFestivalBuilder
    {
        public const string DailyName = "Daily";
        public const string SampleName = "Sample";

        // Sample 的组件按类型名找：Flow.EditorTools 不引用节日的程序集
        const string StatusDisplayType = "FestivalSIM.Sample.SampleStatusDisplay, FestivalSIM.Sample";
        const string LeaveLockType = "FestivalSIM.Sample.SampleLeaveLock, FestivalSIM.Sample";

        const string BuiltinFontName = "LegacyRuntime.ttf";
        const float CanvasUnit = 0.002f;
        const int LabelFontSize = 80;
        const int StatusFontSize = 36;

        static readonly Color PanelColor = new Color(0f, 0f, 0f, 0.6f);
        static readonly Color BarBackColor = new Color(0.25f, 0.25f, 0.25f, 1f);
        static readonly Color BarColor = new Color(0.3f, 0.85f, 0.4f, 1f);

        [MenuItem("FestivalSIM/生成起步节日（Daily、Sample）")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            BuildAll();
        }

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Flow.EditorTools.StarterFestivalBuilder.BuildBatch，退出码 0 成功、1 失败
        /// </summary>
        public static void BuildBatch()
        {
            SceneBuildUtility.RunBatch(BuildAll);
        }

        static void BuildAll()
        {
            BuildDaily();
            BuildSample();
            Debug.Log("[StarterFestivalBuilder] 已生成 " + FestivalSceneCreator.ScenePathFor(DailyName)
                + "、" + FestivalSceneCreator.ScenePathFor(SampleName));
        }

        static void BuildDaily()
        {
            FestivalSceneCreator.EnsureModule(DailyName);
            Scene scene = FestivalSceneCreator.NewFestivalScene(DailyName, out Transform root);
            Material material = DefaultMaterial();
            CreatePrimitive(PrimitiveType.Plane, "Floor", root, Vector3.zero, Vector3.one, material);

            // 两排占位的课桌（桌面高 0.75 米），B311 教室接进来后换掉
            for (int row = 0; row < 2; row++)
            {
                for (int column = -1; column <= 1; column++)
                {
                    Vector3 position = new Vector3(column * 1.6f, 0.375f, 2f + row * 1.5f);
                    CreatePrimitive(PrimitiveType.Cube, "Desk", root, position, new Vector3(1.2f, 0.75f, 0.6f), material);
                }
            }

            CreateLabel(root, "Name Label", "日常（占位）", new Vector3(0f, 2.2f, 4.5f));
            FestivalSceneCreator.SaveFestivalScene(scene, DailyName);
        }

        static void BuildSample()
        {
            FestivalSceneCreator.EnsureModule(SampleName);
            Type statusType = FindSampleType(StatusDisplayType);
            Type leaveLockType = FindSampleType(LeaveLockType);

            Scene scene = FestivalSceneCreator.NewFestivalScene(SampleName, out Transform root);
            FestivalScene festival = root.GetComponent<FestivalScene>();
            Material material = DefaultMaterial();
            CreatePrimitive(PrimitiveType.Plane, "Floor", root, Vector3.zero, Vector3.one, material);
            CreatePrimitive(PrimitiveType.Sphere, "Ball", root, new Vector3(-0.8f, 1f, 2f), Vector3.one * 0.3f, material);
            CreatePrimitive(PrimitiveType.Sphere, "Ball", root, new Vector3(0f, 1.2f, 2.3f), Vector3.one * 0.3f, material);
            CreatePrimitive(PrimitiveType.Sphere, "Ball", root, new Vector3(0.8f, 1f, 2f), Vector3.one * 0.3f, material);
            CreateLabel(root, "Name Label", "示例节日", new Vector3(0f, 2.2f, 3f));
            CreateStatusPanel(root, statusType, festival);

            GameObject lockObject = new GameObject("Leave Lock");
            lockObject.transform.SetParent(root, false);
            Component leaveLock = lockObject.AddComponent(leaveLockType);
            SceneBuildUtility.SetReference(leaveLock, "_festival", festival);

            FestivalSceneCreator.SaveFestivalScene(scene, SampleName);
        }

        static Type FindSampleType(string typeName)
        {
            Type type = Type.GetType(typeName);
            if (type == null)
            {
                throw new InvalidOperationException("找不到 " + typeName + "：Scripts/Sample/ 的脚本要先编译好");
            }

            return type;
        }

        // 状态牌：上面是文字，下面是麦克风电平条（SampleStatusDisplay 横向缩放 Bar）
        static void CreateStatusPanel(Transform root, Type statusType, FestivalScene festival)
        {
            RectTransform canvas = CreateCanvas(root, "Status Panel", new Vector3(0f, 1.3f, 1.5f), new Vector2(700f, 260f));
            Text text = CreateText(canvas, StatusFontSize, new Vector2(0f, 0.35f), Vector2.one);
            text.text = "状态";
            RectTransform barBack = CreateImage(canvas, "Level Bar Back", BarBackColor, new Vector2(0.05f, 0.1f), new Vector2(0.95f, 0.25f));
            RectTransform bar = CreateImage(barBack, "Level Bar", BarColor, Vector2.zero, Vector2.one);
            bar.pivot = new Vector2(0f, 0.5f);
            bar.localScale = new Vector3(0f, 1f, 1f);

            Component display = canvas.gameObject.AddComponent(statusType);
            SceneBuildUtility.SetReference(display, "_text", text);
            SceneBuildUtility.SetReference(display, "_levelBar", bar);
            SceneBuildUtility.SetReference(display, "_festival", festival);
        }

        static void CreateLabel(Transform root, string name, string content, Vector3 position)
        {
            RectTransform canvas = CreateCanvas(root, name, position, new Vector2(900f, 160f));
            Text text = CreateText(canvas, LabelFontSize, Vector2.zero, Vector2.one);
            text.text = content;
        }

        // 世界空间的画布，朝 +z（人在原点朝前看时正对着读）；底下垫一块深色半透明底，亮背景上也看得清
        static RectTransform CreateCanvas(Transform root, string name, Vector3 position, Vector2 size)
        {
            GameObject canvasObject = new GameObject(name, typeof(RectTransform), typeof(Canvas));
            RectTransform canvas = canvasObject.GetComponent<RectTransform>();
            canvas.SetParent(root, false);
            canvas.localPosition = position;
            canvas.localScale = Vector3.one * CanvasUnit;
            canvas.sizeDelta = size;
            canvasObject.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            CreateImage(canvas, "Background", PanelColor, Vector2.zero, Vector2.one);
            return canvas;
        }

        static Text CreateText(RectTransform parent, int fontSize, Vector2 anchorMin, Vector2 anchorMax)
        {
            RectTransform rect = CreateUiChild(parent, "Text", anchorMin, anchorMax);
            Text text = rect.gameObject.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>(BuiltinFontName);
            text.fontSize = fontSize;
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.color = Color.white;
            text.raycastTarget = false;
            return text;
        }

        static RectTransform CreateImage(RectTransform parent, string name, Color color, Vector2 anchorMin, Vector2 anchorMax)
        {
            RectTransform rect = CreateUiChild(parent, name, anchorMin, anchorMax);
            Image image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return rect;
        }

        static RectTransform CreateUiChild(RectTransform parent, string name, Vector2 anchorMin, Vector2 anchorMax)
        {
            GameObject child = new GameObject(name, typeof(RectTransform));
            RectTransform rect = child.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            return rect;
        }

        static GameObject CreatePrimitive(PrimitiveType type, string name, Transform parent, Vector3 position, Vector3 scale, Material material)
        {
            GameObject primitive = GameObject.CreatePrimitive(type);
            primitive.name = name;
            primitive.transform.SetParent(parent, false);
            primitive.transform.localPosition = position;
            primitive.transform.localScale = scale;
            if (material != null)
            {
                primitive.GetComponent<Renderer>().sharedMaterial = material;
            }

            return primitive;
        }

        // 照录制场景工具的做法，占位物体显式用 URP 的默认材质
        static Material DefaultMaterial()
        {
            return GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.defaultMaterial : null;
        }
    }
}
