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
    /// 阈值在 WaveSettings 资产里，每帧现读，Play 中改了下一帧就生效
    /// </summary>
    public sealed class WaveDetector : MonoBehaviour
    {
        static readonly ProfilerMarker UpdateMarker = new ProfilerMarker("FestivalSIM.WaveDetector.Update");

        [SerializeField, Tooltip("手的数据入口；留空时用主场景的")]
        HandTracking _hands;

        [SerializeField, Tooltip("挥手的阈值；留空时用代码里的默认值")]
        WaveSettings _settings;

        [SerializeField]
        UnityEvent _onWaved = new UnityEvent();

        static WaveSettings s_defaults;

        WaveRecognizer _left;
        WaveRecognizer _right;
        bool _warnedMissingSettings;

        /// <summary>
        /// 挥手一次：哪只手、挥完时手掌的位置（世界坐标）
        /// </summary>
        public event Action<Handedness, Vector3> Waved;

        /// <summary>
        /// 正在用的阈值：接了资产用资产，没接用默认值
        /// </summary>
        public WaveSettings Settings
        {
            get
            {
                if (_settings != null)
                {
                    return _settings;
                }

                if (!_warnedMissingSettings)
                {
                    _warnedMissingSettings = true;
                    Debug.LogWarning("[WaveDetector] 没接挥手设置资产，用代码里的默认值", this);
                }

                if (s_defaults == null)
                {
                    s_defaults = ScriptableObject.CreateInstance<WaveSettings>();
                    s_defaults.hideFlags = HideFlags.HideAndDontSave;
                }

                return s_defaults;
            }
        }

        void Awake()
        {
            _left = new WaveRecognizer();
            _right = new WaveRecognizer();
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

                WaveSettings settings = Settings;
                settings.ApplyTo(_left);
                settings.ApplyTo(_right);
                float time = Time.unscaledTime;
                Sample(hands, head, settings, Handedness.Left, _left, time);
                Sample(hands, head, settings, Handedness.Right, _right, time);
            }
        }

        void Sample(HandTracking hands, Transform head, WaveSettings settings, Handedness hand, WaveRecognizer recognizer, float time)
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
                    eligible = WaveSample.IsRaised(headPosition, palmPosition, settings.MaxDropBelowHead)
                        && IsOpen(hands, hand, palmPosition, settings.OpenHandDistance);
                }
            }

            if (!recognizer.Update(time, eligible, lateral))
            {
                return;
            }

            Waved?.Invoke(hand, palm);
            _onWaved.Invoke();
        }

        static bool IsOpen(HandTracking hands, Handedness hand, System.Numerics.Vector3 palm, float openHandDistance)
        {
            return hands.TryGetJointPose(hand, XRHandJointID.IndexTip, out Pose index)
                && hands.TryGetJointPose(hand, XRHandJointID.MiddleTip, out Pose middle)
                && WaveSample.IsOpen(palm, ToNumerics(index.position), ToNumerics(middle.position), openHandDistance);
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
