using System;
using FestivalSIM.Interaction.Core;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Events;

namespace FestivalSIM.Interaction.Toolkit
{
    /// <summary>
    /// 吹气：麦克风电平交给 BlowState，持续够久发"开始"，停下发"结束"
    /// 可选一个目标（例如蜡烛）：只有它离头不远、在头的正前方附近时才算，对着别处吹不算
    /// </summary>
    public sealed class BlowDetector : MonoBehaviour
    {
        static readonly ProfilerMarker UpdateMarker = new ProfilerMarker("FestivalSIM.BlowDetector.Update");

        [SerializeField, Tooltip("麦克风的数据入口；留空时用主场景的")]
        MicrophoneInput _microphone;

        [SerializeField, Tooltip("可选：只有对着它吹才算")]
        Transform _target;

        [SerializeField, Tooltip("电平不低于它算在吹（0 到 1）")]
        float _threshold = 0.2f;

        [SerializeField, Tooltip("持续这么久算开始（秒）")]
        float _minSeconds = 0.3f;

        [SerializeField, Tooltip("中间低下去不超过这么久不算断（秒）")]
        float _gapSeconds = 0.1f;

        [SerializeField, Tooltip("目标离头不超过这么远（米）")]
        float _maxTargetDistance = 1f;

        [SerializeField, Tooltip("目标偏离头的正前方不超过这么多（度）")]
        float _maxTargetAngle = 35f;

        [SerializeField]
        UnityEvent _onBlowStarted = new UnityEvent();

        [SerializeField]
        UnityEvent _onBlowEnded = new UnityEvent();

        BlowState _state;

        public event Action<BlowDetector> BlowStarted;

        public event Action<BlowDetector> BlowEnded;

        public bool IsBlowing => _state != null && _state.IsBlowing;

        /// <summary>
        /// 只有对着它吹才算；为 null 时不看方向
        /// </summary>
        public Transform Target
        {
            get => _target;
            set => _target = value;
        }

        void Awake()
        {
            _state = new BlowState(_threshold, _minSeconds, _gapSeconds);
        }

        void Update()
        {
            using (UpdateMarker.Auto())
            {
                MicrophoneInput microphone = InteractionSources.Resolve(_microphone);
                float level = microphone != null ? microphone.Level : 0f;
                if (_target != null && !IsTargetInFront())
                {
                    level = 0f;
                }

                if (!_state.Update(Time.unscaledTime, level))
                {
                    return;
                }

                if (_state.IsBlowing)
                {
                    BlowStarted?.Invoke(this);
                    _onBlowStarted.Invoke();
                }
                else
                {
                    BlowEnded?.Invoke(this);
                    _onBlowEnded.Invoke();
                }
            }
        }

        void OnDisable()
        {
            // 停用时正在吹的，补发一次结束，免得用的一方一直以为在吹
            if (_state == null || !_state.IsBlowing)
            {
                return;
            }

            _state.Reset();
            BlowEnded?.Invoke(this);
            _onBlowEnded.Invoke();
        }

        bool IsTargetInFront()
        {
            Transform head = InteractionSources.Head;
            if (head == null)
            {
                return false;
            }

            Vector3 toTarget = _target.position - head.position;
            float distance = toTarget.magnitude;
            if (distance > _maxTargetDistance)
            {
                return false;
            }

            return distance < 1e-4f || Vector3.Angle(head.forward, toTarget) <= _maxTargetAngle;
        }
    }
}
