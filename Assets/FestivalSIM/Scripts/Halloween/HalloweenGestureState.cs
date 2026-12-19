using FestivalSIM.Interaction.Core;
using FestivalSIM.Interaction.Toolkit;

namespace FestivalSIM.Halloween
{
    /// <summary>
    /// 万圣台的吹气和挥手判断；挥手用框架校准过的规则（扫一下再往回扫），阈值和切换节日的挥手同一份设置
    /// </summary>
    public sealed class HalloweenGestureState
    {
        public const float BlowThreshold = 0.10f;
        readonly BlowState _blow;
        readonly WaveRecognizer _left = new WaveRecognizer();
        readonly WaveRecognizer _right = new WaveRecognizer();
        public HalloweenGestureState(float threshold = BlowThreshold)
        { _blow = new BlowState(threshold, 0.3f, 0.08f); }
        public bool Blow(float time, float level, bool eligible)
        {
            if (!eligible) { _blow.Reset(); return false; }
            return _blow.Update(time, level) && _blow.IsBlowing;
        }
        public bool Wave(float time, bool left, bool eligible, float lateral)
            => (left ? _left : _right).Update(time, eligible, lateral);
        public bool Wave(float time, bool left, bool eligible, float lateral, bool handShape)
            => (left ? _left : _right).Update(time, eligible, lateral, handShape);
        public void Reset() { _blow.Reset(); _left.Reset(); _right.Reset(); }

        /// <summary>
        /// 换挥手的阈值（不清掉正在数的下数）
        /// </summary>
        public void ApplyWave(WaveSettings settings)
        {
            settings.ApplyTo(_left);
            settings.ApplyTo(_right);
        }
    }
}
