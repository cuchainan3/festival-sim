using Gsplat;
using UnityEngine;
using UnityEngine.Rendering;

namespace FestivalSIM.Classroom
{
    /// <summary>
    /// 节日场景里教室物体上的组件：同一物体上的 GsplatRenderer 画这个节日的教室
    /// 教室物体由 ClassroomInstaller 放在节日根物体下面，节日脚本不碰它；插件设置在 Configure 里定
    /// 组员只改这里的两项：切到本节日时波前的光点、挥手时起头的声音；空着用主场景过渡的默认
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(GsplatRenderer))]
    public sealed class FestivalClassroom : MonoBehaviour
    {
        // "切掉全部"：只留远处一个极小的球里，教室里一个高斯都不在里面
        static readonly Vector3 HideCenter = new Vector3(0f, -10000f, 0f);
        const float HideRadius = 0.001f;

        [SerializeField, Tooltip("切到本节日时波前的光点（带粒子系统的预制体）；空着用默认的金色光点")]
        ParticleSystem _frontEffect;

        [SerializeField, Tooltip("切到本节日时挥手那一刻的声音；空着用默认的（默认也可能没有）")]
        AudioClip _startClip;

        GsplatRenderer _renderer;
        GsplatCutout _hideAll;

        public ParticleSystem FrontEffect
        {
            get => _frontEffect;
            set => _frontEffect = value;
        }

        public AudioClip StartClip
        {
            get => _startClip;
            set => _startClip = value;
        }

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

        /// <summary>
        /// 资产的显存已经传完（传完才画，没传完时看不到这份教室）
        /// </summary>
        public bool IsUploaded
        {
            get
            {
                GsplatAsset asset = Asset;
                return asset != null && Renderer.isActiveAndEnabled && Renderer.SplatCount >= asset.SplatCount;
            }
        }

        /// <summary>
        /// 整份藏起来（过渡开始前新节日的教室先藏）；藏的时候不排序、不画
        /// </summary>
        public void Hide()
        {
            if (_hideAll == null)
            {
                GameObject hideObject = new GameObject("Hide All");
                hideObject.transform.SetParent(transform, false);
                hideObject.transform.position = HideCenter;
                hideObject.transform.localScale = Vector3.one * HideRadius;
                _hideAll = hideObject.AddComponent<GsplatCutout>();
                _hideAll.m_Type = GsplatCutout.Type.Ellipsoid;
                _hideAll.m_Target = GsplatCutout.Target.Specific;
                _hideAll.m_SpecifcRenderer = Renderer;
                _hideAll.m_Invert = false;
            }

            _hideAll.gameObject.SetActive(true);
        }

        /// <summary>
        /// 撤掉 Hide
        /// </summary>
        public void Show()
        {
            if (_hideAll != null)
            {
                _hideAll.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// 绘制先后：插件按它分渲染队列（3000 + 它），数大的后画；过渡时新教室比旧教室大
        /// </summary>
        public void SetDrawOrder(uint order)
        {
            Renderer.RenderOrder = order;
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
