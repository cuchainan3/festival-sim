using System;
using FestivalSIM.Interaction.Toolkit;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace FestivalSIM.Flow.EditorTools
{
    /// <summary>
    /// 生成工具箱的检查场景 Scenes/Dev/InteractionCheck.unity：一个开发用的节日（不在顺序里），桌上有碰了变色的方块、
    /// 能捏起的小球、手靠近会发光的圆柱、对着吹会熄灭的蜡烛和提示文字；代码模块 Scripts/InteractionCheck/ 由这里补建
    /// </summary>
    public static class InteractionCheckSceneBuilder
    {
        public const string FestivalName = "InteractionCheck";
        public const string ScenePath = "Assets/FestivalSIM/Scenes/Dev/InteractionCheck.unity";

        const string DevFolder = "Assets/FestivalSIM/Scenes/Dev";

        // 检查场景的组件按类型名找：Flow.EditorTools 不引用节日的程序集
        const string TouchCheckType = "FestivalSIM.InteractionCheck.TouchColorCheck, FestivalSIM.InteractionCheck";
        const string BlowCheckType = "FestivalSIM.InteractionCheck.BlowOutCheck, FestivalSIM.InteractionCheck";

        // 模拟器里头在 (0, 1.36, 0)、朝 +z，两只手掌在 (±0.1, 1.31, 0.36)（PlayMode 测试量的）；
        // 桌面比头低 0.3 米，东西摆在手掌下方一二十厘米，手挪一点就够得着
        const float HeadHeight = 1.36f;
        const float TableTop = HeadHeight - 0.3f;
        const float ItemDepth = 0.38f;
        const int HintFontSize = 36;
        const int BoardFontSize = 30;

        [MenuItem("FestivalSIM/生成工具箱检查场景")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            BuildScene();
        }

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Flow.EditorTools.InteractionCheckSceneBuilder.BuildBatch，退出码 0 成功、1 失败
        /// </summary>
        public static void BuildBatch()
        {
            SceneBuildUtility.RunBatch(BuildScene);
        }

        static void BuildScene()
        {
            FestivalSceneCreator.EnsureModule(FestivalName);
            Type touchType = SceneBuildUtility.FindFestivalType(TouchCheckType);
            Type blowType = SceneBuildUtility.FindFestivalType(BlowCheckType);

            Scene scene = FestivalSceneCreator.NewFestivalScene(FestivalName, out Transform root);
            Material material = PlaceholderContent.DefaultMaterial();
            PlaceholderContent.CreatePrimitive(PrimitiveType.Plane, "Floor", root, Vector3.zero, Vector3.one, material);
            PlaceholderContent.CreatePrimitive(PrimitiveType.Cube, "Table", root,
                new Vector3(0f, TableTop * 0.5f, 0.45f), new Vector3(1f, TableTop, 0.4f), material);
            CreateBoard(root);

            GameObject collidersObject = new GameObject("Hand Colliders");
            collidersObject.transform.SetParent(root, false);
            collidersObject.AddComponent<HandColliders>();

            CreateTouchCube(root, touchType, material);
            CreateGrabBall(root, material);
            CreateHighlightCylinder(root, material);
            CreateCandle(root, blowType, material);

            SceneBuildUtility.EnsureFolder(DevFolder);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                throw new InvalidOperationException("保存场景失败：" + ScenePath);
            }

            Debug.Log("[InteractionCheckSceneBuilder] 已生成 " + ScenePath);
        }

        static void CreateBoard(Transform root)
        {
            string content = "工具箱检查\n"
                + "碰方块：变色，上方显示哪只手的哪个部位\n"
                + "手靠近圆柱：发光\n"
                + "捏起小球：手到小球旁，换成 Pinch 手型（模拟器按 M）\n"
                + "对蜡烛吹气（模拟：按住 PageUp）：熄灭，几秒后重新点亮\n"
                + "手张开举高、左右挥几下：切到下一个节日";
            PlaceholderContent.CreateLabel(root, "Instructions", content,
                new Vector3(0f, HeadHeight + 0.2f, 1.3f), new Vector2(900f, 330f), BoardFontSize);
        }

        // 方块和它上方的提示：碰到时 TouchColorCheck 变色并显示是哪只手的哪个部位
        static void CreateTouchCube(Transform root, Type touchType, Material material)
        {
            GameObject cube = PlaceholderContent.CreatePrimitive(PrimitiveType.Cube, "Touch Cube", root,
                new Vector3(-0.3f, TableTop + 0.05f, ItemDepth), Vector3.one * 0.1f, material);

            RectTransform canvas = PlaceholderContent.CreateCanvas(root, "Touch Hint",
                new Vector3(-0.3f, TableTop + 0.22f, ItemDepth), new Vector2(320f, 60f));
            Text text = PlaceholderContent.CreateText(canvas, HintFontSize, Vector2.zero, Vector2.one);
            text.text = "用手碰方块";
            InteractionHint hint = canvas.gameObject.AddComponent<InteractionHint>();
            SceneBuildUtility.SetReference(hint, "_text", text);

            Component check = cube.AddComponent(touchType);
            SceneBuildUtility.SetReference(check, "_hint", hint);
        }

        // 能捏起的小球：XRI 的 XRGrabInteractable，主场景里手的"选中"读捏合
        static void CreateGrabBall(Transform root, Material material)
        {
            const float diameter = 0.06f;
            GameObject ball = PlaceholderContent.CreatePrimitive(PrimitiveType.Sphere, "Grab Ball", root,
                new Vector3(-0.1f, TableTop + diameter * 0.5f, ItemDepth - 0.05f), Vector3.one * diameter, material);
            ball.AddComponent<Rigidbody>();
            ball.AddComponent<XRGrabInteractable>();
        }

        static void CreateHighlightCylinder(Transform root, Material material)
        {
            // 内置圆柱高 2 个单位，缩放 0.08 后高 0.16 米
            GameObject cylinder = PlaceholderContent.CreatePrimitive(PrimitiveType.Cylinder, "Highlight Cylinder", root,
                new Vector3(0.3f, TableTop + 0.08f, ItemDepth), Vector3.one * 0.08f, material);
            cylinder.AddComponent<ProximityHighlight>();
        }

        // 蜡烛放在正中靠后，在头的正前方偏下：BlowDetector 只认对着它吹
        static void CreateCandle(Transform root, Type blowType, Material material)
        {
            const float depth = 0.55f;
            PlaceholderContent.CreatePrimitive(PrimitiveType.Cylinder, "Candle", root,
                new Vector3(0f, TableTop + 0.1f, depth), new Vector3(0.04f, 0.1f, 0.04f), material);
            GameObject flame = PlaceholderContent.CreatePrimitive(PrimitiveType.Sphere, "Flame", root,
                new Vector3(0f, TableTop + 0.23f, depth), Vector3.one * 0.04f, material);
            UnityEngine.Object.DestroyImmediate(flame.GetComponent<Collider>());

            GameObject blowObject = new GameObject("Blow Check");
            blowObject.transform.SetParent(root, false);
            BlowDetector detector = blowObject.AddComponent<BlowDetector>();
            SceneBuildUtility.SetReference(detector, "_target", flame.transform);
            Component check = blowObject.AddComponent(blowType);
            SceneBuildUtility.SetReference(check, "_detector", detector);
            SceneBuildUtility.SetReference(check, "_flame", flame);
        }
    }
}
