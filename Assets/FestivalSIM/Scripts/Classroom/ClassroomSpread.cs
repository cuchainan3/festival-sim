using System;
using FestivalSIM.Flow;
using Gsplat;
using UnityEngine;

namespace FestivalSIM.Classroom
{
    /// <summary>
    /// 节日切换的过渡：以手掌为球心，球里是新节日的教室和道具，球外还是旧的，球面按曲线长到房间盒的最远角
    /// 挥手那一刻手掌处亮一下、响一声；球面扫过的表面冒出光点
    /// 装在主场景、接到 FestivalFlow 上；排在插件的渲染物体之前更新，同一帧两份教室、道具和光点用同一个半径
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class ClassroomSpread : SwitchTransition
    {
        // 旧教室 0 档，新教室 2 档；中间那档原给波前光点，光点改画在两份之上后空着，头显里看过再定用不用
        // 插件设置 MaxRenderOrder 要至少 3（RenderingSetup 管）
        const uint OldOrder = 0;
        const uint NewOrder = 2;

        [SerializeField, Tooltip("扩散的秒数")]
        float _duration = 2.5f;

        [SerializeField, Tooltip("0～1 的时间映到 0～1 的半径")]
        AnimationCurve _curve = SpreadTiming.DefaultCurve();

        [SerializeField, Tooltip("房间盒（Unity 坐标），最终半径是手掌到它最远角的距离；几份教室几何一样，共用一个")]
        Vector3 _roomMin = new Vector3(-12.5f, 0f, -5.5f);

        [SerializeField]
        Vector3 _roomMax = new Vector3(5f, 3f, 4.3f);

        [SerializeField, Tooltip("新教室没传完时最多等这么多秒；还没传完就不扩散，传完直接出现")]
        float _maxUploadWait = 3f;

        [SerializeField, Tooltip("波前的光点；新节日的教室配了自己的就用它的")]
        ParticleSystem _defaultFrontEffect;

        [SerializeField, Tooltip("一次过渡最多抽几个光点的位置")]
        int _frontPoints = 8000;

        [SerializeField, Tooltip("点离手掌的距离进入 [半径, 半径 + 这么多米] 时发光点，趁球面还没扫到时亮")]
        float _frontBand = 0.2f;

        [SerializeField, Tooltip("挥手那一刻手掌处的光")]
        ParticleSystem _palmBurst;

        [SerializeField, Tooltip("挥手那一刻的声音；新节日的教室配了自己的就用它的")]
        AudioClip _defaultStartClip;

        [SerializeField, Tooltip("开始扩散时的声音")]
        AudioClip _sweepClip;

        readonly FestivalContentReveal _reveal = new FestivalContentReveal();
        SpreadFrontEffect _front;
        ParticleSystem _burst;
        AudioSource _audio;
        GsplatCutout _keepInside;
        GsplatCutout _cutInside;
        int _id = -1;
        Action<int> _finished;
        FestivalClassroom _old;
        FestivalClassroom _new;
        Vector3 _origin;
        float _endRadius;
        float _waitStart;
        float _spreadStart;
        bool _spreading;

        /// <summary>
        /// 给切换流程的超时：最长等上传 + 扩散时长 + 1 秒
        /// </summary>
        public float TimeoutSeconds => _maxUploadWait + _duration + 1f;

        /// <summary>
        /// 正在播的过渡的当前半径；没在扩散时为 0
        /// </summary>
        public float CurrentRadius { get; private set; }

        public bool IsPlaying => _id >= 0;

        /// <summary>
        /// 波前光点；测试和临时检查读它发了几个
        /// </summary>
        public SpreadFrontEffect Front => _front;

        void Awake()
        {
            _keepInside = CreateCutout("Spread Keep Inside", false);
            _cutInside = CreateCutout("Spread Cut Inside", true);
            _front = new SpreadFrontEffect(transform, _frontPoints, _frontBand);
            GameObject audioObject = new GameObject("Spread Audio");
            audioObject.transform.SetParent(transform, false);
            _audio = audioObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 1f;
            if (_palmBurst != null)
            {
                _burst = Instantiate(_palmBurst, transform);
                _burst.name = "Palm Burst";
            }
        }

        public override void Play(int id, FestivalScene from, FestivalScene to, Vector3 origin, Action<int> finished)
        {
            Restore();
            _id = id;
            _finished = finished;
            _origin = origin;
            _old = FindClassroom(from);
            _new = FindClassroom(to);
            _reveal.Begin(from, to);
            if (_new != null)
            {
                _new.Hide();
            }

            _endRadius = SpreadTiming.EndRadius(origin, _roomMin, _roomMax);
            _waitStart = Time.unscaledTime;
            _spreading = false;
            CurrentRadius = 0f;
            PlayStart();
        }

        public override void Cancel(int id)
        {
            if (id != _id)
            {
                return;
            }

            _front.Cancel();
            Restore();
        }

        void Update()
        {
            if (_id < 0)
            {
                return;
            }

            if (!_spreading)
            {
                bool ready = _new == null || _new.IsUploaded;
                if (!ready && Time.unscaledTime - _waitStart < _maxUploadWait)
                {
                    return;
                }

                if (!ready)
                {
                    Debug.LogWarning("[ClassroomSpread] 新节日的教室 " + _maxUploadWait + " 秒还没传完，不扩散，传完直接出现", this);
                    Complete();
                    return;
                }

                BeginSpread();
            }

            float elapsed = Time.unscaledTime - _spreadStart;
            ApplyRadius(SpreadTiming.Radius(elapsed, _duration, _endRadius, _curve));
            if (elapsed >= _duration)
            {
                Complete();
            }
        }

        // 同一帧里：新教室撤掉"切掉全部"换成"只留球里"，旧教室加"切掉球里"，新的后画
        void BeginSpread()
        {
            _spreading = true;
            _spreadStart = Time.unscaledTime;
            if (_new != null)
            {
                _new.SetDrawOrder(NewOrder);
                Attach(_keepInside, _new);
                _new.Show();
            }

            if (_old != null)
            {
                _old.SetDrawOrder(OldOrder);
                Attach(_cutInside, _old);
            }

            if (_new != null)
            {
                _front.Begin(_new.Asset, _new.transform, _origin, _new.FrontEffect != null ? _new.FrontEffect : _defaultFrontEffect);
            }

            PlayClip(_sweepClip);
            ApplyRadius(SpreadTiming.MinRadius);
        }

        // 手掌处亮一下、响一声（新节日配的声音优先）
        void PlayStart()
        {
            if (_burst != null)
            {
                _burst.transform.position = _origin;
                _burst.Clear(true);
                _burst.Play(true);
            }

            AudioClip clip = _new != null && _new.StartClip != null ? _new.StartClip : _defaultStartClip;
            PlayClip(clip);
        }

        void PlayClip(AudioClip clip)
        {
            if (clip == null)
            {
                return;
            }

            _audio.transform.position = _origin;
            _audio.PlayOneShot(clip);
        }

        void ApplyRadius(float radius)
        {
            CurrentRadius = radius;
            Place(_keepInside, radius);
            Place(_cutInside, radius);
            _reveal.Apply(_origin, radius);
            _front.Apply(radius);
        }

        void Complete()
        {
            int id = _id;
            Action<int> finished = _finished;
            Restore();
            finished?.Invoke(id);
        }

        // 撤掉切除、道具全放出、光点停发（已发的自然消失）、新教室整份显示、先后复位；之后不再调 finished
        void Restore()
        {
            _keepInside.gameObject.SetActive(false);
            _cutInside.gameObject.SetActive(false);
            _reveal.End();
            _front.End();
            if (_new != null)
            {
                _new.Show();
                _new.SetDrawOrder(OldOrder);
            }

            _id = -1;
            _finished = null;
            _old = null;
            _new = null;
            _spreading = false;
            CurrentRadius = 0f;
        }

        void Place(GsplatCutout cutout, float radius)
        {
            cutout.transform.position = _origin;
            cutout.transform.localScale = Vector3.one * radius;
        }

        static void Attach(GsplatCutout cutout, FestivalClassroom classroom)
        {
            cutout.m_SpecifcRenderer = classroom.Renderer;
            cutout.gameObject.SetActive(true);
        }

        GsplatCutout CreateCutout(string name, bool cutInside)
        {
            GameObject cutoutObject = new GameObject(name);
            cutoutObject.transform.SetParent(transform, false);
            cutoutObject.SetActive(false);
            GsplatCutout cutout = cutoutObject.AddComponent<GsplatCutout>();
            cutout.m_Type = GsplatCutout.Type.Ellipsoid;
            cutout.m_Target = GsplatCutout.Target.Specific;
            cutout.m_Invert = cutInside;
            return cutout;
        }

        static FestivalClassroom FindClassroom(FestivalScene festival)
        {
            if (festival == null)
            {
                return null;
            }

            FestivalClassroom classroom = festival.GetComponentInChildren<FestivalClassroom>(true);
            if (classroom == null || classroom.Asset == null || !classroom.Renderer.enabled)
            {
                return null;
            }

            return classroom;
        }
    }
}
