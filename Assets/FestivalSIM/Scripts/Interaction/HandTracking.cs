using System.Collections.Generic;
using Unity.Profiling;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Interaction
{
    /// <summary>
    /// 手的数据入口：找运行中的 XRHandSubsystem（真头显的或 XRI 模拟器的），被问到时给出手在不在追踪、关节在世界坐标里的位姿
    /// 关节原本在追踪空间里，经 XR Origin 的 Camera Offset 换到世界坐标，和头的位姿是同一个参考系；不缓存，不分配内存
    /// </summary>
    public sealed class HandTracking : MonoBehaviour
    {
        // 模拟器或头显可能比主场景晚启动，没找到子系统时隔一会儿再找
        const float RetrySeconds = 2f;

        static readonly ProfilerMarker UpdateMarker = new ProfilerMarker("FestivalSIM.HandTracking.Update");

        [SerializeField, Tooltip("XR Origin；关节按它的 Camera Offset 换到世界坐标")]
        XROrigin _origin;

        readonly List<XRHandSubsystem> _subsystems = new List<XRHandSubsystem>();
        XRHandSubsystem _subsystem;
        float _nextSearchTime;

        public XROrigin Origin => _origin;

        /// <summary>
        /// 找到了正在运行的手部子系统
        /// </summary>
        public bool IsRunning => _subsystem != null && _subsystem.running;

        /// <summary>
        /// 头（XR Origin 的相机），和关节在同一个参考系；工具箱用它算手相对头的位置
        /// </summary>
        internal Transform Head => _origin != null && _origin.Camera != null ? _origin.Camera.transform : null;

        void OnEnable()
        {
            InteractionSources.Register(this);
        }

        void OnDisable()
        {
            InteractionSources.Unregister(this);
        }

        void Update()
        {
            using (UpdateMarker.Auto())
            {
                if (IsRunning || Time.unscaledTime < _nextSearchTime)
                {
                    return;
                }

                _nextSearchTime = Time.unscaledTime + RetrySeconds;
                _subsystem = FindRunning();
            }
        }

        /// <summary>
        /// 这只手现在有没有在追踪
        /// </summary>
        public bool IsTracked(Handedness handedness)
        {
            return IsRunning && GetHand(handedness).isTracked;
        }

        /// <summary>
        /// 一个关节在世界坐标里的位姿；手没在追踪或这个关节这一帧没有位姿时返回 false
        /// </summary>
        public bool TryGetJointPose(Handedness handedness, XRHandJointID jointId, out Pose worldPose)
        {
            worldPose = Pose.identity;
            if (!IsTracked(handedness))
            {
                return false;
            }

            if (!GetHand(handedness).GetJoint(jointId).TryGetPose(out Pose trackingPose))
            {
                return false;
            }

            Transform trackingSpace = _origin != null ? _origin.CameraFloorOffsetObject.transform : null;
            worldPose = trackingSpace != null ? trackingPose.GetTransformedBy(trackingSpace) : trackingPose;
            return true;
        }

        XRHand GetHand(Handedness handedness)
        {
            return handedness == Handedness.Left ? _subsystem.leftHand : _subsystem.rightHand;
        }

        XRHandSubsystem FindRunning()
        {
            SubsystemManager.GetSubsystems(_subsystems);
            foreach (XRHandSubsystem subsystem in _subsystems)
            {
                if (subsystem.running)
                {
                    return subsystem;
                }
            }

            return null;
        }
    }
}
