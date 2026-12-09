using System;
using FestivalSIM.Interaction.Core;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Interaction.Toolkit
{
    /// <summary>
    /// 两只手的挥手：手张开、举到不低于头以下一定距离时，把手掌相对头的水平横向位置交给 WaveRecognizer，来回挥够几下发一次事件
    /// 要求手张开，是为了不把"握拳左右移"当成挥手；主场景里有一个，接到节日切换上
    /// </summary>
    public sealed class WaveDetector : MonoBehaviour
    {
        static readonly ProfilerMarker UpdateMarker = new ProfilerMarker("FestivalSIM.WaveDetector.Update");

        [SerializeField, Tooltip("手的数据入口；留空时用主场景的")]
        HandTracking _hands;

        [SerializeField, Tooltip("每一下至少横移这么远（米）")]
        float _strokeDistance = 0.08f;

        [SerializeField, Tooltip("每一下最多用这么久（秒）")]
        float _maxStrokeSeconds = 0.5f;

        [SerializeField, Tooltip("往回退这么多才算换向（米），防抖")]
        float _reversalDistance = 0.03f;

        [SerializeField, Tooltip("连续几下算一次挥手")]
        int _strokesPerWave = 3;

        [SerializeField, Tooltip("挥手一次后多久内不再算（秒）")]
        float _cooldownSeconds = 1.5f;

        [SerializeField, Tooltip("手掌低于头这么多（米）就不算")]
        float _maxDropBelowHead = 0.5f;

        [SerializeField, Tooltip("食指尖、中指尖离手掌都超过它（米）算手张开")]
        float _openHandDistance = 0.1f;

        [SerializeField]
        UnityEvent _onWaved = new UnityEvent();

        WaveRecognizer _left;
        WaveRecognizer _right;

        /// <summary>
        /// 挥手一次：哪只手、挥完时手掌的位置（世界坐标）
        /// </summary>
        public event Action<Handedness, Vector3> Waved;

        void Awake()
        {
            _left = NewRecognizer();
            _right = NewRecognizer();
        }

        void Update()
        {
            using (UpdateMarker.Auto())
            {
                HandTracking hands = InteractionSources.Resolve(_hands);
                Transform head = hands != null ? hands.Head : null;
                if (head == null)
                {
                    return;
                }

                float time = Time.unscaledTime;
                Sample(hands, head, Handedness.Left, _left, time);
                Sample(hands, head, Handedness.Right, _right, time);
            }
        }

        WaveRecognizer NewRecognizer()
        {
            return new WaveRecognizer(_strokeDistance, _maxStrokeSeconds, _reversalDistance, _strokesPerWave, _cooldownSeconds);
        }

        void Sample(HandTracking hands, Transform head, Handedness hand, WaveRecognizer recognizer, float time)
        {
            bool eligible = false;
            float lateral = 0f;
            Vector3 palm = Vector3.zero;
            Vector3 right = head.right;
            right.y = 0f;
            if (right.sqrMagnitude > 1e-6f && hands.TryGetJointPose(hand, XRHandJointID.Palm, out Pose palmPose))
            {
                palm = palmPose.position;
                Vector3 offset = palm - head.position;
                lateral = Vector3.Dot(offset, right.normalized);
                eligible = offset.y >= -_maxDropBelowHead && IsOpen(hands, hand, palm);
            }

            if (!recognizer.Update(time, eligible, lateral))
            {
                return;
            }

            Waved?.Invoke(hand, palm);
            _onWaved.Invoke();
        }

        bool IsOpen(HandTracking hands, Handedness hand, Vector3 palm)
        {
            return IsExtended(hands, hand, XRHandJointID.IndexTip, palm) && IsExtended(hands, hand, XRHandJointID.MiddleTip, palm);
        }

        bool IsExtended(HandTracking hands, Handedness hand, XRHandJointID tip, Vector3 palm)
        {
            return hands.TryGetJointPose(hand, tip, out Pose pose) && (pose.position - palm).sqrMagnitude > _openHandDistance * _openHandDistance;
        }
    }
}
