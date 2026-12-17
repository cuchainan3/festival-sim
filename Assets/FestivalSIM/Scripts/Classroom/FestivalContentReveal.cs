using System.Collections.Generic;
using FestivalSIM.Flow;
using UnityEngine;

namespace FestivalSIM.Classroom
{
    /// <summary>
    /// 节日的东西跟着扩散：旧节日的渲染器在球面扫过时藏起来，新节日的在扫过时放出来
    /// 只动 Renderer.forceRenderingOff，不碰 enabled 和激活状态，节日脚本自己开关渲染器不受影响；画布、灯不跟着
    /// </summary>
    public sealed class FestivalContentReveal
    {
        readonly List<Renderer> _old = new List<Renderer>();
        readonly List<Renderer> _new = new List<Renderer>();

        /// <summary>
        /// 收两个节日根物体下的全部渲染器，新节日的先全藏；之后生成的物体不在名单里，直接出现
        /// </summary>
        public void Begin(FestivalScene from, FestivalScene to)
        {
            Collect(from, _old);
            Collect(to, _new);
            for (int i = 0; i < _new.Count; i++)
            {
                _new[i].forceRenderingOff = true;
            }
        }

        /// <summary>
        /// 包围盒中心到球心不超过半径的：旧的藏、新的放
        /// </summary>
        public void Apply(Vector3 origin, float radius)
        {
            float radiusSquared = radius * radius;
            for (int i = 0; i < _old.Count; i++)
            {
                Renderer renderer = _old[i];
                if (renderer != null && (renderer.bounds.center - origin).sqrMagnitude <= radiusSquared)
                {
                    renderer.forceRenderingOff = true;
                }
            }

            for (int i = 0; i < _new.Count; i++)
            {
                Renderer renderer = _new[i];
                if (renderer != null && (renderer.bounds.center - origin).sqrMagnitude <= radiusSquared)
                {
                    renderer.forceRenderingOff = false;
                }
            }
        }

        /// <summary>
        /// 做完或取消：两边的都放出来（旧节日接着就卸掉），名单清空
        /// </summary>
        public void End()
        {
            Release(_old);
            Release(_new);
        }

        static void Collect(FestivalScene festival, List<Renderer> renderers)
        {
            renderers.Clear();
            if (festival != null)
            {
                festival.GetComponentsInChildren(true, renderers);
            }
        }

        static void Release(List<Renderer> renderers)
        {
            for (int i = 0; i < renderers.Count; i++)
            {
                if (renderers[i] != null)
                {
                    renderers[i].forceRenderingOff = false;
                }
            }

            renderers.Clear();
        }
    }
}
