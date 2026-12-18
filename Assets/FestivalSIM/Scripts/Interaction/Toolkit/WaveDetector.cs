using System;
using FestivalSIM.Interaction.Core;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Interaction.Toolkit
{
    /// <summary>
    /// 两只手的挥手：手张开、举到不低于头以下一定距离时，把手掌相对头的水平横向位置交给 WaveRecognizer，
    /// 一次扫接一次反扫发一次事件；横向位置和条件由 WaveSample 算，回放录制数据时用的是同一份
    /// 要求手张开，是为了不把"握拳左右移"当成挥手；主场景里有一个，接到节日切换上
    /// </summary>
    public sealed class WaveDetector : MonoBehaviour
    {
        static readonly ProfilerMarker UpdateMarker = new ProfilerMarker("FestivalSIM.WaveDetector.Update");

        [SerializeField, Tooltip("手的数据入口；留空时用主场景的")]
        HandTracking _hands;

        [SerializeField, Tooltip("每一下至少横移这么远（米）")]
        float _strokeDistance = WaveRecognizer.DefaultStrokeDistance;

        [SerializeField, Tooltip("每一下从开始动到移够距离最多用这么久（秒）")]
        float _maxStrokeSeconds = WaveRecognizer.DefaultMaxStrokeSeconds;

        [SerializeField, Tooltip("换向后多久内动起来，反扫才和前一下连上（秒）")]
        float _maxPauseSeconds = WaveRecognizer.DefaultMaxPauseSeconds;

        [SerializeField, Tooltip("往回退这么多才算换向（米），防抖")]
        float _reversalDistance = WaveRecognizer.DefaultReversalDistance;

        [SerializeField, Tooltip("连续几下算一次挥手（一扫一反扫是 2）")]
        int _strokesPerWave = WaveRecognizer.DefaultStrokesPerWave;

        [SerializeField, Tooltip("挥手一次后多久内不再算（秒）")]
        float _cooldownSeconds = WaveRecognizer.DefaultCooldownSeconds;

        [SerializeField, Tooltip("手掌低于头这么多（米）就不算")]
        float _maxDropBelowHead = WaveSample.DefaultMaxDropBelowHead;

        [SerializeField, Tooltip("食指尖、中指尖离手掌都超过它（米）算手张开")]
        float _openHandDistance = WaveSample.DefaultOpenHandDistance;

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
            return new WaveRecognizer(_strokeDistance, _maxStrokeSeconds, _maxPauseSeconds, _reversalDistance, _strokesPerWave, _cooldownSeconds);
        }

        void Sample(HandTracking hands, Transform head, Handedness hand, WaveRecognizer recognizer, float time)
        {
            bool eligible = false;
            float lateral = 0f;
            Vector3 palm = Vector3.zero;
            if (hands.TryGetJointPose(hand, XRHandJointID.Palm, out Pose palmPose))
            {
                palm = palmPose.position;
                System.Numerics.Vector3 headPosition = ToNumerics(head.position);
                System.Numerics.Vector3 palmPosition = ToNumerics(palm);
                if (WaveSample.TryLateral(headPosition, ToNumerics(head.rotation), palmPosition, out lateral))
                {
                    eligible = WaveSample.IsRaised(headPosition, palmPosition, _maxDropBelowHead) && IsOpen(hands, hand, palmPosition);
                }
            }

            if (!recognizer.Update(time, eligible, lateral))
            {
                return;
            }

            Waved?.Invoke(hand, palm);
            _onWaved.Invoke();
        }

        bool IsOpen(HandTracking hands, Handedness hand, System.Numerics.Vector3 palm)
        {
            return hands.TryGetJointPose(hand, XRHandJointID.IndexTip, out Pose index)
                && hands.TryGetJointPose(hand, XRHandJointID.MiddleTip, out Pose middle)
                && WaveSample.IsOpen(palm, ToNumerics(index.position), ToNumerics(middle.position), _openHandDistance);
        }

        static System.Numerics.Vector3 ToNumerics(Vector3 value)
        {
            return new System.Numerics.Vector3(value.x, value.y, value.z);
        }

        static System.Numerics.Quaternion ToNumerics(Quaternion value)
        {
            return new System.Numerics.Quaternion(value.x, value.y, value.z, value.w);
        }
    }
}
