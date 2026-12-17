using Gsplat;
using UnityEngine;
using UnityEngine.Rendering;

namespace FestivalSIM.Classroom
{
    /// <summary>
    /// 节日场景里教室物体上的组件：同一物体上的 GsplatRenderer 画这个节日的教室
    /// 教室物体由 ClassroomInstaller 放在节日根物体下面，节日脚本不碰它；插件设置在 Configure 里定
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(GsplatRenderer))]
    public sealed class FestivalClassroom : MonoBehaviour
    {
        GsplatRenderer _renderer;

        /// <summary>
        /// 画教室的渲染物体（同一物体上的 GsplatRenderer）
        /// </summary>
        public GsplatRenderer Renderer
        {
            get
            {
                if (_renderer == null)
                {
                    _renderer = GetComponent<GsplatRenderer>();
                }

                return _renderer;
            }
        }

        /// <summary>
        /// 教室的资产；没解压教室压缩包时是 null
        /// </summary>
        public GsplatAsset Asset
        {
            get
            {
                GsplatRenderer renderer = Renderer;
                if (renderer == null)
                {
                    return null;
                }

                return renderer.GsplatAsset;
            }
        }

        // 在渲染物体第一次 Update（绑资产、开始上传）之前定好设置，Inspector 里改过的也拉回来
        void Awake()
        {
            // 没有图形设备时（批处理加 -nographics 跑测试）插件找不到计算着色器，每帧绑资产都报错，还拖住后面的测试；这时不画教室
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Renderer.enabled = false;
                return;
            }

            Configure(Renderer);
        }

        /// <summary>
        /// 教室要的插件设置：分帧上传、传完才画（不在上传途中反复回读）、切除不收缩包围盒、
        /// 球谐阶数取资产自带的、不做 Gamma 转线性（全工程用 Gamma）、平时不分绘制先后
        /// </summary>
        public static void Configure(GsplatRenderer renderer)
        {
            renderer.AsyncUpload = true;
            renderer.RenderBeforeUploadComplete = false;
            renderer.CutoutsUpdateBounds = false;
            renderer.GammaToLinear = false;
            renderer.RenderOrder = 0;
            if (renderer.GsplatAsset != null)
            {
                renderer.SHDegree = renderer.GsplatAsset.SHBands;
            }
        }
    }
}
