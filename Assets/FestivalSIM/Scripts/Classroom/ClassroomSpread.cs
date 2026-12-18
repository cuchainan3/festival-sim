using System;
using FestivalSIM.Flow;
using Gsplat;
using UnityEngine;

namespace FestivalSIM.Classroom
{
    /// <summary>
    /// 节日切换的过渡：以手掌为球心，球里是新节日的教室和道具，球外还是旧的，球面按曲线长到房间盒的最远角
    /// 挥手那一刻响一声；球面扫过的表面冒出光点，球面两侧一圈高斯加高光（3DGS 插件着色器的补丁读全局变量画）
    /// 装在主场景、接到 FestivalFlow 上；排在插件的渲染物体之前更新，同一帧两份教室、道具和光点用同一个半径
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class ClassroomSpread : SwitchTransition
    {
        // 旧教室 0 档，新教室 2 档；中间那档原给波前光点，光点改画在两份之上后空着，头显里看过再定用不用
        // 插件设置 MaxRenderOrder 要至少 3（RenderingSetup 管）
        const uint OldOrder = 0;
        const uint NewOrder = 2;

        [SerializeField, Tooltip("切换效果的参数；留空时用代码里的默认值（没有光点）")]
        SpreadSettings _settings;

        static SpreadSettings s_defaults;

        // 插件着色器补丁读的全局变量，名字和 Gsplat.shader 里的对上
        static readonly int SpreadSphereId = Shader.PropertyToID("_FestivalSpreadSphere");
        static readonly int SpreadGlowId = Shader.PropertyToID("_FestivalSpreadGlow");
        static readonly int SpreadShrinkId = Shader.PropertyToID("_FestivalSpreadShrink");

        readonly FestivalContentReveal _reveal = new FestivalContentReveal();
        SpreadFrontEffect _front;
        bool _warnedMissingSettings;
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
        /// 给切换流程的超时：按当前设置算，最长等上传 + 扩散时长 + 1 秒
        /// </summary>
        public override float TimeoutSeconds => Settings.TimeoutSeconds;

        /// <summary>
        /// 正在用的参数：接了资产用资产（每次现读，Play 中改了就生效），没接用默认值
        /// </summary>
        public SpreadSettings Settings
        {
            get
            {
                if (_settings != null)
                {
                    return _settings;
                }

                if (!_warnedMissingSettings)
                {
                    _warnedMissingSettings = true;
                    Debug.LogWarning("[ClassroomSpread] 没接切换效果设置资产，用代码里的默认值", this);
                }

                if (s_defaults == null)
                {
                    s_defaults = ScriptableObject.CreateInstance<SpreadSettings>();
                    s_defaults.hideFlags = HideFlags.HideAndDontSave;
                }

                return s_defaults;
            }
        }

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
            _front = new SpreadFrontEffect(transform);
            GameObject audioObject = new GameObject("Spread Audio");
            audioObject.transform.SetParent(transform, false);
            _audio = audioObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 1f;
            ClearEdgeGlow();
        }

        void OnDisable()
        {
            ClearEdgeGlow();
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

            SpreadSettings settings = Settings;
            _endRadius = SpreadTiming.EndRadius(origin, settings.RoomMin, settings.RoomMax);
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

            SpreadSettings settings = Settings;
            if (!_spreading)
            {
                bool ready = _new == null || _new.IsUploaded;
                if (!ready && Time.unscaledTime - _waitStart < settings.MaxUploadWait)
                {
                    return;
                }

                if (!ready)
                {
                    Debug.LogWarning("[ClassroomSpread] 新节日的教室 " + settings.MaxUploadWait + " 秒还没传完，不扩散，传完直接出现", this);
                    Complete();
                    return;
                }

                BeginSpread(settings);
            }

            float elapsed = Time.unscaledTime - _spreadStart;
            ApplyRadius(SpreadTiming.Radius(elapsed, settings.Duration, _endRadius, settings.Curve));
            if (elapsed >= settings.Duration)
            {
                Complete();
            }
        }

        // 同一帧里：新教室撤掉"切掉全部"换成"只留球里"，旧教室加"切掉球里"，新的后画
        void BeginSpread(SpreadSettings settings)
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
                ParticleSystem prefab = _new.FrontEffect != null ? _new.FrontEffect : settings.DefaultFrontEffect;
                _front.Begin(_new.Asset, _new.transform, _origin, prefab, settings.FrontPoints, settings.FrontBand);
            }

            PlayClip(settings.SweepClip);
            ApplyRadius(SpreadTiming.MinRadius);
        }

        // 挥手那一刻响一声（新节日配的声音优先）
        void PlayStart()
        {
            AudioClip clip = _new != null && _new.StartClip != null ? _new.StartClip : Settings.DefaultStartClip;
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
            SetEdgeGlow(radius, Settings);
        }

        void SetEdgeGlow(float radius, SpreadSettings settings)
        {
            Color glow = settings.EdgeGlowColor * settings.EdgeGlowIntensity;
            Shader.SetGlobalVector(SpreadSphereId, new Vector4(_origin.x, _origin.y, _origin.z, radius));
            Shader.SetGlobalVector(SpreadGlowId, new Vector4(glow.r, glow.g, glow.b, settings.EdgeGlowWidth));
            Shader.SetGlobalFloat(SpreadShrinkId, settings.EdgeShrink);
        }

        // 半径设 0，插件着色器就不加高光；Editor 里退出 Play 后全局变量还在，所以停用时也要关
        static void ClearEdgeGlow()
        {
            Shader.SetGlobalVector(SpreadSphereId, Vector4.zero);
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
            ClearEdgeGlow();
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
