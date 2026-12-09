using UnityEngine;

namespace FestivalSIM.Interaction
{
    /// <summary>
    /// 主场景的 HandTracking、MicrophoneInput 启用时在这里登记、停用时清掉；工具箱组件放在节日场景里时跨场景接不了引用，从这里找
    /// 只在本程序集内可见：节日脚本照旧从 FestivalRuntime 拿，不多一个公开入口；同时只认一个，第二个警告并忽略
    /// </summary>
    internal static class InteractionSources
    {
        static HandTracking s_hands;
        static MicrophoneInput s_microphone;

        public static HandTracking Hands => s_hands;

        public static MicrophoneInput Microphone => s_microphone;

        /// <summary>
        /// 头（XR Origin 的相机）；手的数据入口没登记时为 null
        /// </summary>
        public static Transform Head => s_hands != null ? s_hands.Head : null;

        /// <summary>
        /// 组件上配了引用就用它，没配就用登记的那个
        /// </summary>
        public static HandTracking Resolve(HandTracking assigned)
        {
            return assigned != null ? assigned : s_hands;
        }

        public static MicrophoneInput Resolve(MicrophoneInput assigned)
        {
            return assigned != null ? assigned : s_microphone;
        }

        public static void Register(HandTracking hands)
        {
            if (s_hands != null && s_hands != hands)
            {
                Debug.LogWarning("[InteractionSources] 已经有一个 HandTracking，忽略后来的这个", hands);
                return;
            }

            s_hands = hands;
        }

        public static void Unregister(HandTracking hands)
        {
            if (s_hands == hands)
            {
                s_hands = null;
            }
        }

        public static void Register(MicrophoneInput microphone)
        {
            if (s_microphone != null && s_microphone != microphone)
            {
                Debug.LogWarning("[InteractionSources] 已经有一个 MicrophoneInput，忽略后来的这个", microphone);
                return;
            }

            s_microphone = microphone;
        }

        public static void Unregister(MicrophoneInput microphone)
        {
            if (s_microphone == microphone)
            {
                s_microphone = null;
            }
        }
    }
}
