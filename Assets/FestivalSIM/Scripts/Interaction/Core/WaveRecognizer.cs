using System;

namespace FestivalSIM.Interaction.Core
{
    /// <summary>
    /// 挥手的判断：输入一条随时间变化的横向位置（米），一次扫接一次反方向的扫（默认两下）算一次挥手，之后冷却一会儿
    /// 一下：手离开转折点后往一个方向移够 strokeDistance，用时不超过 maxStrokeSeconds；往回退够 reversalDistance 才算换向，防抖
    /// 换向后要在 maxPauseSeconds 内动起来，反扫才和前一下连上；停太久的反扫当作新的第一下
    /// 默认值按 2026-12-08 录到的 8 次单扫定（幅度 0.21～0.27 米，离开起点到移够 15 厘米 0.13～0.56 秒，
    /// 在最远处 3 厘米内磨蹭 0.14～0.37 秒），各留余量；见挥手校准小规划
    /// 还可以要求每一下里手型对的帧不少于 minHandShapeRatio（手型由 WaveHandShape 判，默认 0 不要求）
    /// </summary>
    public sealed class WaveRecognizer
    {
        public const float DefaultStrokeDistance = 0.15f;
        public const float DefaultMaxStrokeSeconds = 0.8f;
        public const float DefaultMaxPauseSeconds = 0.8f;
        public const float DefaultReversalDistance = 0.03f;
        public const int DefaultStrokesPerWave = 2;
        public const float DefaultCooldownSeconds = 1.5f;

        float _strokeDistance;
        float _maxStrokeSeconds;
        float _maxPauseSeconds;
        float _reversalDistance;
        int _strokesPerWave;
        float _cooldownSeconds;
        float _minHandShapeRatio;

        bool _active;
        int _direction;
        float _turnPosition;
        float _turnTime;
        float _leaveTime;
        float _extreme;
        float _extremeTime;
        float _nearExtremeTime;
        bool _strokeCounted;
        int _strokeFrames;
        int _strokeShapeFrames;
        int _strokes;
        float _cooldownUntil = float.NegativeInfinity;

        public WaveRecognizer(float strokeDistance, float maxStrokeSeconds, float maxPauseSeconds, float reversalDistance, int strokesPerWave, float cooldownSeconds)
        {
            Configure(strokeDistance, maxStrokeSeconds, maxPauseSeconds, reversalDistance, strokesPerWave, cooldownSeconds);
        }

        /// <summary>
        /// 原来的五个参数（没有停顿上限）：停顿上限取一下的最长用时，接近原来"用时从上一下的最远点算起"的行为
        /// 留给 12-18 以前按这个写的节日代码
        /// </summary>
        public WaveRecognizer(float strokeDistance, float maxStrokeSeconds, float reversalDistance, int strokesPerWave, float cooldownSeconds)
            : this(strokeDistance, maxStrokeSeconds, maxStrokeSeconds, reversalDistance, strokesPerWave, cooldownSeconds)
        {
        }

        /// <summary>
        /// 用默认值
        /// </summary>
        public WaveRecognizer()
            : this(DefaultStrokeDistance, DefaultMaxStrokeSeconds, DefaultMaxPauseSeconds, DefaultReversalDistance, DefaultStrokesPerWave, DefaultCooldownSeconds)
        {
        }

        /// <summary>
        /// 换阈值，不清掉正在数的下数和冷却；参数和构造函数一样，minHandShapeRatio 是每一下里手型对的帧至少占多少（0～1）
        /// </summary>
        public void Configure(float strokeDistance, float maxStrokeSeconds, float maxPauseSeconds, float reversalDistance, int strokesPerWave, float cooldownSeconds,
            float minHandShapeRatio = 0f)
        {
            if (!(strokeDistance > 0f) || !(maxStrokeSeconds > 0f) || !(maxPauseSeconds >= 0f) || !(reversalDistance > 0f) || strokesPerWave < 1 || cooldownSeconds < 0f
                || !(minHandShapeRatio >= 0f && minHandShapeRatio <= 1f))
            {
                throw new ArgumentOutOfRangeException(nameof(strokeDistance), "距离、时长要大于 0，停顿不能为负，下数至少 1，冷却不能为负，手型比例在 0～1");
            }

            _minHandShapeRatio = minHandShapeRatio;

            _strokeDistance = strokeDistance;
            _maxStrokeSeconds = maxStrokeSeconds;
            _maxPauseSeconds = maxPauseSeconds;
            _reversalDistance = reversalDistance;
            _strokesPerWave = strokesPerWave;
            _cooldownSeconds = cooldownSeconds;
        }

        /// <summary>
        /// 这一次挥手已经数到第几下
        /// </summary>
        public int Strokes => _strokes;

        /// <summary>
        /// 送入一个样本；eligible 为 false（手放下了、没在追踪）时从头数。这一下凑够一次挥手时返回 true；不看手型
        /// </summary>
        public bool Update(float time, bool eligible, float position)
        {
            return Update(time, eligible, position, true);
        }

        /// <summary>
        /// 同上，handShape 是这一帧手型对不对；一下里手型对的帧不够 minHandShapeRatio 时这一下不算，从头数
        /// </summary>
        public bool Update(float time, bool eligible, float position, bool handShape)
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
                _leaveTime = time;
                return false;
            }

            if (_direction == 0)
            {
                return StartMoving(time, position, handShape);
            }

            if ((position - _extreme) * _direction > 0f)
            {
                _extreme = position;
                _extremeTime = time;
                _nearExtremeTime = time;
            }
            else if ((_extreme - position) * _direction >= _reversalDistance)
            {
                Reverse(time, position);
            }
            else
            {
                _nearExtremeTime = time;
            }

            CountShape(handShape);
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

        // 手还停在起点附近时不断刷新离开的时间，第一下从真正开始动的时候算
        bool StartMoving(float time, float position, bool handShape)
        {
            float offset = position - _turnPosition;
            if (Math.Abs(offset) < _reversalDistance)
            {
                _turnTime = time;
                _leaveTime = time;
                return false;
            }

            _direction = Math.Sign(offset);
            _extreme = position;
            _extremeTime = time;
            _nearExtremeTime = time;
            _strokeCounted = false;
            _strokeFrames = 0;
            _strokeShapeFrames = 0;
            CountShape(handShape);
            return CheckStroke(time, position);
        }

        void CountShape(bool handShape)
        {
            _strokeFrames++;
            if (handShape)
            {
                _strokeShapeFrames++;
            }
        }

        // 往回退够了：刚才的最远点成为新的转折点，最后一次还在它附近的时刻算反扫开始动；刚才那一下没够远够快的话从头数
        void Reverse(float time, float position)
        {
            if (!_strokeCounted)
            {
                _strokes = 0;
            }

            _turnPosition = _extreme;
            _turnTime = _extremeTime;
            _leaveTime = _nearExtremeTime;
            _direction = -_direction;
            _extreme = position;
            _extremeTime = time;
            _nearExtremeTime = time;
            _strokeCounted = false;
            _strokeFrames = 0;
            _strokeShapeFrames = 0;
        }

        bool CheckStroke(float time, float position)
        {
            if (_strokeCounted || (position - _turnPosition) * _direction < _strokeDistance)
            {
                return false;
            }

            _strokeCounted = true;
            if (time - _leaveTime > _maxStrokeSeconds || _strokeShapeFrames < _minHandShapeRatio * _strokeFrames)
            {
                _strokes = 0;
                return false;
            }

            if (_strokes > 0 && _leaveTime - _turnTime > _maxPauseSeconds)
            {
                _strokes = 0;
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
