using System;
using FestivalSIM.Interaction.Core;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;

namespace FestivalSIM.Interaction.Toolkit
{
    /// <summary>
    /// 一只手的捏合（拇指尖碰食指尖）：状态、力度、捏合点，捏住和松开的事件
    /// 实现 XRI 的 IXRInputButtonReader：交互器的"选中"设成对象引用模式指向它，用 XRI 的可交互物体就能捏住拿起
    /// </summary>
    public sealed class PinchDetector : MonoBehaviour, IXRInputButtonReader
    {
        static readonly ProfilerMarker UpdateMarker = new ProfilerMarker("FestivalSIM.PinchDetector.Update");

        [SerializeField, Tooltip("手的数据入口；留空时用主场景的")]
        HandTracking _hands;

        [SerializeField]
        Handedness _hand = Handedness.Right;

        [SerializeField, Tooltip("拇指尖到食指尖小于它算捏住（米）")]
        float _pressDistance = 0.012f;

        [SerializeField, Tooltip("大于它才算松开（米），要大于捏住的距离")]
        float _releaseDistance = 0.025f;

        [SerializeField]
        UnityEvent _onPinchStarted = new UnityEvent();

        [SerializeField]
        UnityEvent _onPinchEnded = new UnityEvent();

        PinchState _state;
        Vector3 _pinchPosition;
        bool _tracked;

        /// <summary>两个指尖本帧都有位置时才可使用 PinchPosition。</summary>
        public bool IsTracked
        {
            get
            {
                Refresh();
                return _tracked;
            }
        }

        public event Action<PinchDetector> PinchStarted;

        public event Action<PinchDetector> PinchEnded;

        public Handedness Hand => _hand;

        public bool IsPinching
        {
            get
            {
                Refresh();
                return _state != null && _state.IsPinching;
            }
        }

        /// <summary>
        /// 捏的力度，0 到 1：两指尖在松开距离处为 0，到捏住的距离为 1
        /// </summary>
        public float Strength
        {
            get
            {
                Refresh();
                return _state != null ? _state.Strength : 0f;
            }
        }

        /// <summary>
        /// 捏合点：两指尖的中点（世界坐标）；手没在追踪时是最后一次看到的位置
        /// </summary>
        public Vector3 PinchPosition
        {
            get
            {
                Refresh();
                return _pinchPosition;
            }
        }

        void Awake()
        {
            _state = new PinchState(_pressDistance, _releaseDistance);
        }

        void Update()
        {
            using (UpdateMarker.Auto())
            {
                Refresh();

                // 事件只在这里发，不在 XRI 读值的半路发
                int frame = Time.frameCount;
                if (_state.StartedIn(frame))
                {
                    PinchStarted?.Invoke(this);
                    _onPinchStarted.Invoke();
                }
                else if (_state.EndedIn(frame))
                {
                    PinchEnded?.Invoke(this);
                    _onPinchEnded.Invoke();
                }
            }
        }

        public bool ReadIsPerformed()
        {
            return IsPinching;
        }

        public bool ReadWasPerformedThisFrame()
        {
            Refresh();
            return _state != null && _state.StartedIn(Time.frameCount);
        }

        public bool ReadWasCompletedThisFrame()
        {
            Refresh();
            return _state != null && _state.EndedIn(Time.frameCount);
        }

        public float ReadValue()
        {
            return Strength;
        }

        public bool TryReadValue(out float value)
        {
            value = Strength;
            return value > 0f;
        }

        // 这一帧第一次被问到时用这一帧的关节算一次；XRI 在交互管理器的更新里读，早于本组件的 Update
        void Refresh()
        {
            int frame = Time.frameCount;
            if (_state == null || _state.HasUpdated(frame))
            {
                return;
            }

            HandTracking hands = InteractionSources.Resolve(_hands);
            bool tracked = false;
            float distance = float.PositiveInfinity;
            if (hands != null
                && hands.TryGetJointPose(_hand, XRHandJointID.ThumbTip, out Pose thumb)
                && hands.TryGetJointPose(_hand, XRHandJointID.IndexTip, out Pose index))
            {
                tracked = true;
                distance = Vector3.Distance(thumb.position, index.position);
                _pinchPosition = (thumb.position + index.position) * 0.5f;
            }

            _tracked = tracked;
            _state.Update(frame, tracked, distance);
        }
    }
}
