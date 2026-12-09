using System;

namespace FestivalSIM.Interaction.Core
{
    /// <summary>
    /// 挥手的判断：输入一条随时间变化的横向位置（米），来回挥够几下、每一下够远够快，算一次挥手，之后冷却一会儿
    /// 一下：从转折点往一个方向移够 strokeDistance，用时不超过 maxStrokeSeconds；往回退够 reversalDistance 才算换向，防抖
    /// </summary>
    public sealed class WaveRecognizer
    {
        readonly float _strokeDistance;
        readonly float _maxStrokeSeconds;
        readonly float _reversalDistance;
        readonly int _strokesPerWave;
        readonly float _cooldownSeconds;

        bool _active;
        int _direction;
        float _turnPosition;
        float _turnTime;
        float _extreme;
        float _extremeTime;
        bool _strokeCounted;
        int _strokes;
        float _cooldownUntil = float.NegativeInfinity;

        public WaveRecognizer(float strokeDistance, float maxStrokeSeconds, float reversalDistance, int strokesPerWave, float cooldownSeconds)
        {
            if (!(strokeDistance > 0f) || !(maxStrokeSeconds > 0f) || !(reversalDistance > 0f) || strokesPerWave < 1 || cooldownSeconds < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(strokeDistance), "距离、时长要大于 0，下数至少 1，冷却不能为负");
            }

            _strokeDistance = strokeDistance;
            _maxStrokeSeconds = maxStrokeSeconds;
            _reversalDistance = reversalDistance;
            _strokesPerWave = strokesPerWave;
            _cooldownSeconds = cooldownSeconds;
        }

        /// <summary>
        /// 这一次挥手已经数到第几下
        /// </summary>
        public int Strokes => _strokes;

        /// <summary>
        /// 送入一个样本；eligible 为 false（手放下了、没张开、没在追踪）时从头数。这一下凑够一次挥手时返回 true
        /// </summary>
        public bool Update(float time, bool eligible, float position)
        {
            if (!eligible || time < _cooldownUntil)
            {
                ResetTracking();
                return false;
            }

            if (!_active)
            {
                _active = true;
                _turnPosition = position;
                _turnTime = time;
                return false;
            }

            if (_direction == 0)
            {
                return StartMoving(time, position);
            }

            if ((position - _extreme) * _direction > 0f)
            {
                _extreme = position;
                _extremeTime = time;
            }
            else if ((_extreme - position) * _direction >= _reversalDistance)
            {
                Reverse(time, position);
            }

            return CheckStroke(time, position);
        }

        /// <summary>
        /// 清掉数到的下数和冷却
        /// </summary>
        public void Reset()
        {
            ResetTracking();
            _cooldownUntil = float.NegativeInfinity;
        }

        // 手还停在起点附近时不断刷新起点的时间，第一下从真正开始动的时候算
        bool StartMoving(float time, float position)
        {
            float offset = position - _turnPosition;
            if (Math.Abs(offset) < _reversalDistance)
            {
                _turnTime = time;
                return false;
            }

            _direction = Math.Sign(offset);
            _extreme = position;
            _extremeTime = time;
            _strokeCounted = false;
            return CheckStroke(time, position);
        }

        // 往回退够了：刚才的最远点成为新的转折点；刚才那一下没够远够快的话从头数
        void Reverse(float time, float position)
        {
            if (!_strokeCounted)
            {
                _strokes = 0;
            }

            _turnPosition = _extreme;
            _turnTime = _extremeTime;
            _direction = -_direction;
            _extreme = position;
            _extremeTime = time;
            _strokeCounted = false;
        }

        bool CheckStroke(float time, float position)
        {
            if (_strokeCounted || (position - _turnPosition) * _direction < _strokeDistance)
            {
                return false;
            }

            _strokeCounted = true;
            if (time - _turnTime > _maxStrokeSeconds)
            {
                _strokes = 0;
                return false;
            }

            _strokes++;
            if (_strokes < _strokesPerWave)
            {
                return false;
            }

            ResetTracking();
            _cooldownUntil = time + _cooldownSeconds;
            return true;
        }

        void ResetTracking()
        {
            _active = false;
            _direction = 0;
            _strokeCounted = false;
            _strokes = 0;
        }
    }
}
