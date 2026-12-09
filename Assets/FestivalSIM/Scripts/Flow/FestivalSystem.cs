using FestivalSIM.Interaction;
using Unity.XR.CoreUtils;
using UnityEngine;

namespace FestivalSIM.Flow
{
    /// <summary>
    /// 主场景的入口组件：在 Inspector 里引用切换、手、麦克风和 XR Origin，Awake 时设好 FestivalRuntime，销毁时清掉
    /// 全工程只有主场景里有一个，由 MainSceneBuilder 生成
    /// </summary>
    public sealed class FestivalSystem : MonoBehaviour
    {
        [SerializeField]
        FestivalFlow _flow;

        [SerializeField]
        HandTracking _hands;

        [SerializeField]
        MicrophoneInput _microphone;

        [SerializeField]
        XROrigin _origin;

        public FestivalFlow Flow => _flow;

        public HandTracking Hands => _hands;

        public MicrophoneInput Microphone => _microphone;

        public XROrigin Origin => _origin;

        public Transform Head => _origin != null && _origin.Camera != null ? _origin.Camera.transform : null;

        void Awake()
        {
            FestivalRuntime.Register(this);
        }

        void OnDestroy()
        {
            FestivalRuntime.Unregister(this);
        }
    }
}
