using System;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Interaction.Toolkit
{
    /// <summary>
    /// 手（任一只手的食指尖或手掌）靠近时给物体和它子物体的渲染器换颜色，离开时恢复
    /// 颜色经 MaterialPropertyBlock 改 _BaseColor（URP 的 Lit、Unlit），不复制材质；渲染器原来的 MaterialPropertyBlock 会被覆盖
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ProximityHighlight : MonoBehaviour
    {
        static readonly ProfilerMarker UpdateMarker = new ProfilerMarker("FestivalSIM.ProximityHighlight.Update");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly Handedness[] Hands = { Handedness.Left, Handedness.Right };
        static readonly XRHandJointID[] Joints = { XRHandJointID.IndexTip, XRHandJointID.Palm };

        [SerializeField, Tooltip("手的数据入口；留空时用主场景的")]
        HandTracking _hands;

        [SerializeField]
        Color _highlightColor = new Color(1f, 0.8f, 0.2f, 1f);

        [SerializeField, Tooltip("手离物体小于它时高亮（米）")]
        float _onDistance = 0.1f;

        [SerializeField, Tooltip("大于它时恢复（米），要大于高亮的距离")]
        float _offDistance = 0.13f;

        Renderer[] _renderers = Array.Empty<Renderer>();
        Collider _collider;
        MaterialPropertyBlock _block;

        public bool IsHighlighted { get; private set; }

        public event Action<ProximityHighlight, bool> HighlightChanged;

        void Awake()
        {
            _renderers = GetComponentsInChildren<Renderer>();
            _collider = GetComponent<Collider>();
            _block = new MaterialPropertyBlock();
            _block.SetColor(BaseColorId, _highlightColor);
        }

        void Update()
        {
            using (UpdateMarker.Auto())
            {
                float nearest = NearestHandDistance(InteractionSources.Resolve(_hands));
                bool highlighted = IsHighlighted ? nearest <= _offDistance : nearest < _onDistance;
                if (highlighted != IsHighlighted)
                {
                    SetHighlighted(highlighted);
                }
            }
        }

        void OnDisable()
        {
            if (IsHighlighted)
            {
                SetHighlighted(false);
            }
        }

        float NearestHandDistance(HandTracking hands)
        {
            float nearest = float.PositiveInfinity;
            if (hands == null)
            {
                return nearest;
            }

            foreach (Handedness hand in Hands)
            {
                foreach (XRHandJointID joint in Joints)
                {
                    if (hands.TryGetJointPose(hand, joint, out Pose pose))
                    {
                        nearest = Mathf.Min(nearest, Vector3.Distance(ClosestPoint(pose.position), pose.position));
                    }
                }
            }

            return nearest;
        }

        // 有碰撞体时量到它表面上最近的点（在里面时就是这个点本身）；非凸的网格碰撞体不支持，用包围盒代替
        Vector3 ClosestPoint(Vector3 point)
        {
            if (_collider == null || !_collider.enabled)
            {
                return transform.position;
            }

            if (_collider is MeshCollider mesh && !mesh.convex)
            {
                return _collider.bounds.ClosestPoint(point);
            }

            return _collider.ClosestPoint(point);
        }

        void SetHighlighted(bool highlighted)
        {
            IsHighlighted = highlighted;
            foreach (Renderer target in _renderers)
            {
                if (target != null)
                {
                    target.SetPropertyBlock(highlighted ? _block : null);
                }
            }

            HighlightChanged?.Invoke(this, highlighted);
        }
    }
}
