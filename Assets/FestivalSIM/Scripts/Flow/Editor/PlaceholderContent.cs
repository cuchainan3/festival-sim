using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace FestivalSIM.Flow.EditorTools
{
    /// <summary>
    /// 场景工具共用的占位内容：世界空间的画布和文字、带底色的面板、占位物体、URP 的默认材质
    /// 画布朝 +z，人在原点朝前看时正对着读
    /// </summary>
    internal static class PlaceholderContent
    {
        public const int LabelFontSize = 80;

        const string BuiltinFontName = "LegacyRuntime.ttf";
        const float CanvasUnit = 0.002f;

        static readonly Color PanelColor = new Color(0f, 0f, 0f, 0.6f);

        /// <summary>
        /// 一块写着一行字的牌子（宽 1.8 米）
        /// </summary>
        public static Text CreateLabel(Transform parent, string name, string content, Vector3 position)
        {
            return CreateLabel(parent, name, content, position, new Vector2(900f, 160f), LabelFontSize);
        }

        public static Text CreateLabel(Transform parent, string name, string content, Vector3 position, Vector2 size, int fontSize)
        {
            RectTransform canvas = CreateCanvas(parent, name, position, size);
            Text text = CreateText(canvas, fontSize, Vector2.zero, Vector2.one);
            text.text = content;
            return text;
        }

        /// <summary>
        /// 世界空间的画布，size 以画布单位计（1 单位 2 毫米）；底下垫一块深色半透明底，亮背景上也看得清
        /// </summary>
        public static RectTransform CreateCanvas(Transform parent, string name, Vector3 position, Vector2 size)
        {
            GameObject canvasObject = new GameObject(name, typeof(RectTransform), typeof(Canvas));
            RectTransform canvas = canvasObject.GetComponent<RectTransform>();
            canvas.SetParent(parent, false);
            canvas.localPosition = position;
            canvas.localScale = Vector3.one * CanvasUnit;
            canvas.sizeDelta = size;
            canvasObject.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            CreateImage(canvas, "Background", PanelColor, Vector2.zero, Vector2.one);
            return canvas;
        }

        public static Text CreateText(RectTransform parent, int fontSize, Vector2 anchorMin, Vector2 anchorMax)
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

        public static RectTransform CreateImage(RectTransform parent, string name, Color color, Vector2 anchorMin, Vector2 anchorMax)
        {
            RectTransform rect = CreateUiChild(parent, name, anchorMin, anchorMax);
            Image image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return rect;
        }

        public static GameObject CreatePrimitive(PrimitiveType type, string name, Transform parent, Vector3 position, Vector3 scale, Material material)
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

        /// <summary>
        /// 照录制场景工具的做法，占位物体显式用 URP 的默认材质；没有渲染管线时为 null
        /// </summary>
        public static Material DefaultMaterial()
        {
            return GraphicsSettings.currentRenderPipeline != null ? GraphicsSettings.currentRenderPipeline.defaultMaterial : null;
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
    }
}
