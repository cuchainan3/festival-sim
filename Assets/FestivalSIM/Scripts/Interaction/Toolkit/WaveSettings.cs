using FestivalSIM.Interaction.Core;
using UnityEngine;

namespace FestivalSIM.Interaction.Toolkit
{
    /// <summary>
    /// 挥手判断的参数：选中这份资产就能在 Inspector 里调，Play 中改了下一帧就生效，退出 Play 后也保留
    /// 默认值按 2026-12-08 的录制数据定（扫多远多快见挥手校准小规划，手型见挥手手型小规划）；工具只在资产不在时建一次，之后不覆盖
    /// </summary>
    public sealed class WaveSettings : ScriptableObject
    {
        [SerializeField, Min(0.01f), Tooltip("每一下至少横移多少米")]
        float _strokeDistance = WaveRecognizer.DefaultStrokeDistance;

        [SerializeField, Min(0.01f), Tooltip("每一下从开始动到移够距离最多用多少秒")]
        float _maxStrokeSeconds = WaveRecognizer.DefaultMaxStrokeSeconds;

        [SerializeField, Min(0f), Tooltip("扫到头后多少秒内开始往回扫，才和前一下连上")]
        float _maxPauseSeconds = WaveRecognizer.DefaultMaxPauseSeconds;

        [SerializeField, Min(0.005f), Tooltip("往回退多少米才算换方向（防手抖）")]
        float _reversalDistance = WaveRecognizer.DefaultReversalDistance;

        [SerializeField, Min(1), Tooltip("连续几下算一次挥手（扫一下再往回扫是 2）")]
        int _strokesPerWave = WaveRecognizer.DefaultStrokesPerWave;

        [SerializeField, Min(0f), Tooltip("挥手一次后多少秒内不再算")]
        float _cooldownSeconds = WaveRecognizer.DefaultCooldownSeconds;

        [SerializeField, Min(0f), Tooltip("手掌低于头多少米就不算")]
        float _maxDropBelowHead = WaveSample.DefaultMaxDropBelowHead;

        [SerializeField, Min(0.1f), Tooltip("手型离录制的挥手里最近的一帧最多多远才算对（各项按录制里的标准差归一化）；越小越严")]
        float _handShapeDistance = WaveHandShape.DefaultMaxDistance;

        [SerializeField, Range(0f, 1f), Tooltip("每一下里手型对的帧至少占多少；挥得快时追踪会抖，不要求每一帧都对")]
        float _minHandShapeRatio = WaveHandShape.DefaultMinRatio;

        public float StrokeDistance => _strokeDistance;
        public float MaxStrokeSeconds => _maxStrokeSeconds;
        public float MaxPauseSeconds => _maxPauseSeconds;
        public float ReversalDistance => _reversalDistance;
        public int StrokesPerWave => _strokesPerWave;
        public float CooldownSeconds => _cooldownSeconds;
        public float MaxDropBelowHead => _maxDropBelowHead;
        public float HandShapeDistance => _handShapeDistance;
        public float MinHandShapeRatio => _minHandShapeRatio;

        /// <summary>
        /// 把阈值交给一个判断对象（不清掉它正在数的下数）
        /// </summary>
        public void ApplyTo(WaveRecognizer recognizer)
        {
            recognizer.Configure(_strokeDistance, _maxStrokeSeconds, _maxPauseSeconds, _reversalDistance, _strokesPerWave, _cooldownSeconds, _minHandShapeRatio);
        }
    }
}
