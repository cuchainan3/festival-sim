using System;
using FestivalSIM.Interaction.Core;
using Unity.Profiling;
using UnityEngine;

namespace FestivalSIM.Interaction
{
    /// <summary>
    /// 麦克风的数据入口：打开一个麦克风（名字带 VIVE 的优先，否则第一个），每帧算最近一小段的电平，给出这段样本
    /// 全工程只由它打开麦克风，节日不自己调 Microphone.Start；模拟器经 SetSimulatedLevel 给一个模拟电平
    /// </summary>
    public sealed class MicrophoneInput : MonoBehaviour
    {
        static readonly ProfilerMarker UpdateMarker = new ProfilerMarker("FestivalSIM.MicrophoneInput.Update");

        [SerializeField, Tooltip("优先使用的采样率（Hz），设备不支持时取支持范围内最近的值")]
        int _preferredSampleRate = 48000;

        [SerializeField, Tooltip("循环缓冲的长度（秒）")]
        int _bufferSeconds = 1;

        [SerializeField, Tooltip("电平取最近多长一段的均方根（秒）")]
        float _levelWindowSeconds = 0.05f;

        [SerializeField, Tooltip("启动时自动打开麦克风")]
        bool _openOnStart = true;

        string _deviceName;
        AudioClip _clip;
        int _sampleRate;
        float[] _window = Array.Empty<float>();
        float _level;
        float _simulatedLevel = -1f;
        string _status = "没打开";

        /// <summary>
        /// 麦克风正在录
        /// </summary>
        public bool IsRunning => _clip != null && Microphone.IsRecording(_deviceName);

        public string DeviceName => _deviceName;

        public int SampleRate => _sampleRate;

        public string Status => _status;

        /// <summary>
        /// 最近约 50 毫秒的均方根，0 到 1；有模拟电平时返回模拟电平，没有麦克风时为 0
        /// </summary>
        public float Level => _simulatedLevel >= 0f ? _simulatedLevel : _level;

        /// <summary>
        /// 模拟电平：0 到 1 时覆盖真实电平，负数表示不模拟
        /// </summary>
        public void SetSimulatedLevel(float level)
        {
            _simulatedLevel = level < 0f ? -1f : Mathf.Clamp01(level);
        }

        /// <summary>
        /// 把最近的样本（最多一个电平窗口，按声道交错）拷进 destination 的开头，返回拷了几个
        /// </summary>
        public int ReadRecent(Span<float> destination)
        {
            int count = Math.Min(destination.Length, _window.Length);
            _window.AsSpan(_window.Length - count, count).CopyTo(destination);
            return count;
        }

        void OnEnable()
        {
            InteractionSources.Register(this);
        }

        void OnDisable()
        {
            InteractionSources.Unregister(this);
        }

        void Start()
        {
            if (_openOnStart)
            {
                Open();
            }
        }

        /// <summary>
        /// 打开默认的麦克风；已经打开时先关掉再开
        /// </summary>
        public void Open()
        {
            Close();
            string[] devices = Microphone.devices;
            if (devices.Length == 0)
            {
                _status = "没有麦克风";
                return;
            }

            _deviceName = devices[0];
            foreach (string device in devices)
            {
                if (device.IndexOf("VIVE", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _deviceName = device;
                    break;
                }
            }

            // GetDeviceCaps 给 0、0 表示什么采样率都行
            Microphone.GetDeviceCaps(_deviceName, out int minRate, out int maxRate);
            _sampleRate = minRate == 0 && maxRate == 0 ? _preferredSampleRate : Mathf.Clamp(_preferredSampleRate, minRate, maxRate);
            _clip = Microphone.Start(_deviceName, true, _bufferSeconds, _sampleRate);
            if (_clip == null)
            {
                _status = "打不开：" + _deviceName;
                return;
            }

            int frames = Mathf.Max(1, Mathf.RoundToInt(_levelWindowSeconds * _sampleRate));
            _window = new float[frames * _clip.channels];
            _status = "在录：" + _deviceName;
        }

        void Update()
        {
            using (UpdateMarker.Auto())
            {
                if (!IsRunning)
                {
                    _level = 0f;
                    return;
                }

                int position = Microphone.GetPosition(_deviceName);
                int frames = _window.Length / _clip.channels;
                if (position <= 0)
                {
                    return;
                }

                // 从写入位置往前取一个窗口；越过开头时 GetData 会从缓冲末尾接着读
                int start = (position - frames + _clip.samples) % _clip.samples;
                _clip.GetData(_window, start);
                _level = LevelMeter.Rms(_window);
            }
        }

        void OnDestroy()
        {
            Close();
        }

        void Close()
        {
            if (_clip != null && Microphone.IsRecording(_deviceName))
            {
                Microphone.End(_deviceName);
            }

            _clip = null;
            _level = 0f;
        }
    }
}
