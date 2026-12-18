using System;
using Gsplat;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FestivalSIM.Classroom
{
    /// <summary>
    /// 波前的光点：从新教室的高斯里抽表面点，球面快扫到时在那里发一个粒子，所以光点贴着墙面、桌面
    /// 粒子画在两份教室之上（队列 3003）：排在两份之间时，球面扫过后新教室马上把光点盖掉，扩散快的那段几乎看不见
    /// </summary>
    public sealed class SpreadFrontEffect
    {
        public const int RenderQueue = 3003;

        /// <summary>
        /// 抽点的种子，固定下来每次过渡抽到的点一样
        /// </summary>
        public const int SampleSeed = 20261218;

        readonly Transform _parent;
        float _band;
        Vector3[] _samples = Array.Empty<Vector3>();
        Vector3[] _points = Array.Empty<Vector3>();
        float[] _distances = Array.Empty<float>();
        GsplatAsset _sampledAsset;
        int _sampleCount;
        int _count;
        int _next;
        ParticleSystem _system;
        ParticleSystem _systemSource;
        Material _material;
        ParticleSystem.EmitParams _emit;

        /// <param name="parent">光点粒子系统挂在它下面</param>
        public SpreadFrontEffect(Transform parent)
        {
            _parent = parent;
        }

        /// <summary>
        /// 这次过渡已经发了几个点
        /// </summary>
        public int EmittedCount => _next;

        /// <summary>
        /// 这次过渡要发的点数；没配光点或资产读不出点时为 0
        /// </summary>
        public int PointCount => _count;

        public ParticleSystem System => _system;

        /// <summary>
        /// 一次过渡开始：抽点（同一份资产、同样的点数只抽一次）、换算到世界、按到手掌的距离排好；prefab 为 null 时这次不发
        /// maxPoints 是这次最多发几个点，band 是点离手掌的距离进入 [r, r + band] 时发射（趁球面还没扫到时亮）
        /// </summary>
        public void Begin(GsplatAsset asset, Transform classroom, Vector3 origin, ParticleSystem prefab, int maxPoints, float band)
        {
            _count = 0;
            _next = 0;
            _band = Math.Max(0f, band);
            if (prefab == null || asset == null || classroom == null || maxPoints <= 0)
            {
                return;
            }

            if (maxPoints != _samples.Length)
            {
                _samples = new Vector3[maxPoints];
                _points = new Vector3[maxPoints];
                _distances = new float[maxPoints];
                _sampledAsset = null;
            }

            if (asset != _sampledAsset)
            {
                _sampleCount = SplatPositions.Sample(asset, SampleSeed, _samples);
                _sampledAsset = asset;
            }

            EnsureSystem(prefab);
            for (int i = 0; i < _sampleCount; i++)
            {
                _points[i] = classroom.TransformPoint(_samples[i]);
                _distances[i] = Vector3.Distance(_points[i], origin);
            }

            Array.Sort(_distances, _points, 0, _sampleCount);
            _count = _sampleCount;
            _system.Play(true);
        }

        /// <summary>
        /// 发射距离刚进入 [0, radius + 带宽] 的点，每个点只发一次
        /// </summary>
        public void Apply(float radius)
        {
            float limit = radius + _band;
            while (_next < _count && _distances[_next] <= limit)
            {
                _emit.position = _points[_next];
                _system.Emit(_emit, 1);
                _next++;
            }
        }

        /// <summary>
        /// 停止发射，已发的光点自然消失
        /// </summary>
        public void End()
        {
            _count = 0;
            _next = 0;
        }

        /// <summary>
        /// 停止发射并立刻清掉光点
        /// </summary>
        public void Cancel()
        {
            End();
            if (_system != null)
            {
                _system.Clear(true);
            }
        }

        // 预制体换了才重新实例化；组员的预制体不一定按约定设，这里强制成手动发射、世界空间、排在 3003
        void EnsureSystem(ParticleSystem prefab)
        {
            if (_system != null && _systemSource == prefab)
            {
                return;
            }

            DestroyOwned(_system != null ? _system.gameObject : null);
            DestroyOwned(_material);
            _material = null;
            _system = Object.Instantiate(prefab, _parent);
            _system.name = "Spread Front Effect";
            _systemSource = prefab;
            ParticleSystem.MainModule main = _system.main;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            ParticleSystem.EmissionModule emission = _system.emission;
            emission.enabled = false;
            ParticleSystemRenderer renderer = _system.GetComponent<ParticleSystemRenderer>();
            if (renderer != null && renderer.sharedMaterial != null)
            {
                _material = new Material(renderer.sharedMaterial) { renderQueue = RenderQueue };
                renderer.sharedMaterial = _material;
            }
        }

        static void DestroyOwned(Object owned)
        {
            if (owned == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Object.Destroy(owned);
            }
            else
            {
                Object.DestroyImmediate(owned);
            }
        }
    }
}
