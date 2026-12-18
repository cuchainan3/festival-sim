using UnityEngine;

namespace FestivalSIM.Classroom
{
    /// <summary>
    /// 节日切换效果的参数：选中这份资产就能在 Inspector 里调，Play 中改了下一次切换就生效，退出 Play 后也保留
    /// 工具只在资产不在时建一次，之后不覆盖；主场景的 ClassroomSpread 引用它
    /// </summary>
    public sealed class SpreadSettings : ScriptableObject
    {
        [SerializeField, Min(0f), Tooltip("扩散铺满房间用多少秒")]
        float _duration = 2.5f;

        [SerializeField, Tooltip("0～1 的时间映到 0～1 的半径；默认开头慢、中间快、最后收住")]
        AnimationCurve _curve = SpreadTiming.DefaultCurve();

        [SerializeField, Tooltip("房间盒的最小角（Unity 坐标），铺到房间盒最远的角为止；几份教室几何一样，共用一个")]
        Vector3 _roomMin = new Vector3(-12.5f, 0f, -5.5f);

        [SerializeField, Tooltip("房间盒的最大角")]
        Vector3 _roomMax = new Vector3(5f, 3f, 4.3f);

        [SerializeField, Min(0f), Tooltip("新节日的教室还没传进显存时最多等多少秒；超了不扩散，传完直接出现")]
        float _maxUploadWait = 3f;

        [SerializeField, Tooltip("波前的光点（带粒子系统的预制体）；新节日的教室配了自己的就用它的，都没有就不发")]
        ParticleSystem _defaultFrontEffect;

        [SerializeField, Min(0), Tooltip("一次过渡最多发多少个光点")]
        int _frontPoints = 8000;

        [SerializeField, Min(0f), Tooltip("球面离那个位置还差多少米时就开始亮")]
        float _frontBand = 0.2f;

        [SerializeField, Tooltip("挥手那一刻手掌处的光（带粒子系统的预制体）")]
        ParticleSystem _palmBurst;

        [SerializeField, Tooltip("挥手那一刻的声音；新节日的教室配了自己的就用它的")]
        AudioClip _defaultStartClip;

        [SerializeField, Tooltip("开始扩散时的声音")]
        AudioClip _sweepClip;

        public float Duration => _duration;
        public AnimationCurve Curve => _curve;
        public Vector3 RoomMin => _roomMin;
        public Vector3 RoomMax => _roomMax;
        public float MaxUploadWait => _maxUploadWait;
        public ParticleSystem DefaultFrontEffect => _defaultFrontEffect;
        public int FrontPoints => _frontPoints;
        public float FrontBand => _frontBand;
        public ParticleSystem PalmBurst => _palmBurst;
        public AudioClip DefaultStartClip => _defaultStartClip;
        public AudioClip SweepClip => _sweepClip;

        /// <summary>
        /// 一次过渡最长要多久：最长等上传 + 扩散时长 + 1 秒；切换流程按它判超时
        /// </summary>
        public float TimeoutSeconds => _maxUploadWait + _duration + 1f;
    }
}
