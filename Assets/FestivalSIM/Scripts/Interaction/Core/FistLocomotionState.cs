using System;

namespace FestivalSIM.Interaction.Core
{
    /// <summary>握拳只前进，张手相对张手起点原地转向。距离单位为米。</summary>
    public sealed class FistLocomotionState
    {
        readonly float _close, _open, _hold, _deadZone, _fullTurn;
        float _heldTime, _openHeldTime, _center;
        public bool IsFist { get; private set; }
        public bool IsOpenHand { get; private set; }
        public float Turn { get; private set; }

        public FistLocomotionState(float close = 1.25f, float open = 1.65f,
            float hold = 0.15f, float deadZone = 0.045f, float fullTurn = 0.18f)
        {
            if (!(close > 0 && open > close && hold >= 0 && deadZone >= 0 && fullTurn > deadZone))
                throw new ArgumentOutOfRangeException(nameof(close));
            _close = close; _open = open; _hold = hold; _deadZone = deadZone; _fullTurn = fullTurn;
        }

        // extension 是四指中最大的 指尖到腕距离 / 指根到腕距离；张开的手约为 2，握拳约为 1。
        public void Update(bool tracked, float extension, float horizontal, float deltaTime, float? minimumExtension = null)
        {
            float leastExtended = minimumExtension ?? extension;
            if (!tracked || !Finite(extension) || !Finite(horizontal) || !Finite(deltaTime)
                || !Finite(leastExtended) || deltaTime <= 0 || deltaTime > 0.2f)
            {
                Reset();
                return;
            }
            Turn = 0;
            // 任一指明显伸开就停止前进；四指都张开并稳定后才允许转向。
            if (extension >= _open)
            {
                IsFist = false;
                _heldTime = 0;
            }
            if (leastExtended >= _open)
            {
                if (_openHeldTime == 0) _center = horizontal;
                _openHeldTime += deltaTime;
                IsOpenHand = _openHeldTime >= _hold;
                if (!IsOpenHand) return;
                float offset = horizontal - _center;
                float amount = Math.Max(0, Math.Min(1, (Math.Abs(offset) - _deadZone) / (_fullTurn - _deadZone)));
                Turn = Math.Sign(offset) * amount;
                return;
            }
            IsOpenHand = false;
            _openHeldTime = 0;
            if (!IsFist)
            {
                if (extension > _close) { _heldTime = 0; return; }
                _heldTime += deltaTime;
                IsFist = _heldTime >= _hold;
            }
        }

        public void Reset() { IsFist = false; IsOpenHand = false; Turn = 0; _heldTime = 0; _openHeldTime = 0; }
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
