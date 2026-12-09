using System;

namespace FestivalSIM.Interaction.Core
{
    /// <summary>
    /// 捏合的判断：拇指尖到食指尖的距离小于按下距离算捏住，大于松开距离才算松开，中间保持原状，免得在阈值附近来回跳
    /// 按帧号更新，同一帧只算第一次，并记下在哪一帧捏住、松开：谁先来读，看到的"本帧按下、本帧松开"都一样
    /// </summary>
    public sealed class PinchState
    {
        const int NeverFrame = int.MinValue;

        readonly float _pressDistance;
        readonly float _releaseDistance;
        int _lastFrame = NeverFrame;
        int _startedFrame = NeverFrame;
        int _endedFrame = NeverFrame;

        /// <summary>
        /// 两个距离以米计，松开距离要大于按下距离
        /// </summary>
        public PinchState(float pressDistance, float releaseDistance)
        {
            if (!(pressDistance > 0f) || !(releaseDistance > pressDistance))
            {
                throw new ArgumentOutOfRangeException(nameof(releaseDistance), "要求 0 < 按下距离 < 松开距离");
            }

            _pressDistance = pressDistance;
            _releaseDistance = releaseDistance;
        }

        public bool IsPinching { get; private set; }

        /// <summary>
        /// 捏的力度，0 到 1：两指尖在松开距离处为 0，到按下距离为 1；手没在追踪时为 0
        /// </summary>
        public float Strength { get; private set; }

        public bool HasUpdated(int frame)
        {
            return _lastFrame == frame;
        }

        public bool StartedIn(int frame)
        {
            return _startedFrame == frame;
        }

        public bool EndedIn(int frame)
        {
            return _endedFrame == frame;
        }

        /// <summary>
        /// 用这一帧的数据更新；同一帧再调用不起作用。tracked 为 false（手没在追踪）时算松开
        /// </summary>
        public void Update(int frame, bool tracked, float distance)
        {
            if (frame == _lastFrame)
            {
                return;
            }

            _lastFrame = frame;
            if (!tracked)
            {
                Strength = 0f;
                SetPinching(false, frame);
                return;
            }

            float strength = (_releaseDistance - distance) / (_releaseDistance - _pressDistance);
            Strength = Math.Clamp(strength, 0f, 1f);
            if (IsPinching)
            {
                if (distance > _releaseDistance)
                {
                    SetPinching(false, frame);
                }
            }
            else if (distance < _pressDistance)
            {
                SetPinching(true, frame);
            }
        }

        void SetPinching(bool pinching, int frame)
        {
            if (pinching == IsPinching)
            {
                return;
            }

            IsPinching = pinching;
            if (pinching)
            {
                _startedFrame = frame;
            }
            else
            {
                _endedFrame = frame;
            }
        }
    }
}
