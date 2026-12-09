using FestivalSIM.Interaction;
using Unity.XR.CoreUtils;
using UnityEngine;

namespace FestivalSIM.Flow
{
    /// <summary>
    /// 节日脚本拿框架的东西的唯一入口：节日切换、手、麦克风、头、XR Origin
    /// 由主场景的 FestivalSystem 在 Awake 时设好、销毁时清掉；主场景总是先于节日场景加载，所以节日脚本在 Awake 里就能用
    /// 没就绪时各属性返回 null（退出时各场景销毁的先后不定，节日在 OnDisable 里取消订阅不能因此报错）
    /// </summary>
    public static class FestivalRuntime
    {
        static FestivalSystem s_system;
        static bool s_quitting;
        static bool s_warned;

        /// <summary>
        /// 主场景已经设好入口
        /// </summary>
        public static bool IsReady => s_system != null;

        public static FestivalFlow Flow => Current != null ? Current.Flow : null;

        public static HandTracking Hands => Current != null ? Current.Hands : null;

        public static MicrophoneInput Microphone => Current != null ? Current.Microphone : null;

        /// <summary>
        /// 主相机的 Transform（头的位姿，世界坐标）
        /// </summary>
        public static Transform Head => Current != null ? Current.Head : null;

        public static XROrigin Origin => Current != null ? Current.Origin : null;

        static FestivalSystem Current
        {
            get
            {
                if (s_system == null)
                {
                    WarnNotReady();
                }

                return s_system;
            }
        }

        internal static void Register(FestivalSystem system)
        {
            if (s_system != null && s_system != system)
            {
                Debug.LogWarning("[FestivalRuntime] 已经有一个 FestivalSystem，忽略后来的这个", system);
                return;
            }

            s_system = system;
            s_quitting = false;
            Application.quitting -= OnQuitting;
            Application.quitting += OnQuitting;
        }

        internal static void Unregister(FestivalSystem system)
        {
            if (s_system == system)
            {
                s_system = null;
            }
        }

        static void OnQuitting()
        {
            s_quitting = true;
        }

        // 节日脚本在主场景之外运行时提醒一次；退出时不提醒
        static void WarnNotReady()
        {
            if (!Application.isEditor || s_quitting || s_warned)
            {
                return;
            }

            s_warned = true;
            Debug.LogWarning("[FestivalRuntime] 主场景还没就绪：节日场景要从主场景里叠加加载，单独打开节日场景按 Play 时会自动补上主场景");
        }
    }
}
