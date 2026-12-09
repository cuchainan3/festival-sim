using System;

namespace FestivalSIM.Interaction.Core
{
    /// <summary>
    /// 吹气的判断：电平不低于阈值、持续够久算开始；中间短暂低下去（不超过 gapSeconds）不算断，低下去更久算结束
    /// 说话是一个字一个字的，字和字之间的停顿会把持续时间打断，所以说话不容易被当成吹气
    /// </summary>
    public sealed class BlowState
    {
        readonly float _threshold;
        readonly float _minSeconds;
        readonly float _gapSeconds;

        bool _running;
        float _runStart;
        float _lastAbove;

        public BlowState(float threshold, float minSeconds, float gapSeconds)
        {
            if (!(threshold > 0f) || minSeconds < 0f || gapSeconds < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(threshold), "阈值要大于 0，时长不能为负");
            }

            _threshold = threshold;
            _minSeconds = minSeconds;
            _gapSeconds = gapSeconds;
        }

        public bool IsBlowing { get; private set; }

        /// <summary>
        /// 送入一个电平样本（0 到 1）；IsBlowing 因此变了时返回 true
        /// </summary>
        public bool Update(float time, float level)
        {
            if (level >= _threshold)
            {
                if (!_running)
                {
                    _running = true;
                    _runStart = time;
                }

                _lastAbove = time;
            }
            else if (_running && time - _lastAbove > _gapSeconds)
            {
                _running = false;
                if (IsBlowing)
                {
                    IsBlowing = false;
                    return true;
                }
            }

            if (_running && !IsBlowing && _lastAbove - _runStart >= _minSeconds)
            {
                IsBlowing = true;
                return true;
            }

            return false;
        }

        public void Reset()
        {
            _running = false;
            IsBlowing = false;
        }
    }
}
