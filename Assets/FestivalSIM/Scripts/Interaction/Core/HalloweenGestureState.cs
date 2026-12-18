namespace FestivalSIM.Interaction.Core
{
    // Live and recorded samples use the same temporal recognizers.
    public sealed class HalloweenGestureState
    {
        public const float BlowThreshold = 0.10f;
        readonly BlowState _blow;
        readonly WaveRecognizer _left = new WaveRecognizer(0.08f, 0.5f, 0.03f, 3, 0.8f);
        readonly WaveRecognizer _right = new WaveRecognizer(0.08f, 0.5f, 0.03f, 3, 0.8f);
        public HalloweenGestureState(float threshold = BlowThreshold)
        { _blow = new BlowState(threshold, 0.3f, 0.08f); }
        public bool Blow(float time, float level, bool eligible)
        {
            if (!eligible) { _blow.Reset(); return false; }
            return _blow.Update(time, level) && _blow.IsBlowing;
        }
        public bool Wave(float time, bool left, bool eligible, float lateral)
            => (left ? _left : _right).Update(time, eligible, lateral);
        public void Reset() { _blow.Reset(); _left.Reset(); _right.Reset(); }
    }
}
