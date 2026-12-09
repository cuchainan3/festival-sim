using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Interaction.Toolkit
{
    /// <summary>
    /// 两只手各六个球形触发碰撞体（五个指尖和手掌），跟着关节走；每个上面挂 HandContact，节日物体在 OnTriggerEnter 里认它
    /// 要用的节日在自己的场景里放一个，碰撞体建在它下面；放在 Ignore Raycast 层，射线打不到，XRI 的查询也忽略触发碰撞体
    /// </summary>
    public sealed class HandColliders : MonoBehaviour
    {
        // Unity 内置的 Ignore Raycast 层，不用改项目设置
        const int IgnoreRaycastLayer = 2;

        static readonly ProfilerMarker FixedUpdateMarker = new ProfilerMarker("FestivalSIM.HandColliders.FixedUpdate");

        // 手没在追踪时把碰撞体挪到这里：关掉碰撞体不会发 OnTriggerExit，节日会以为一直碰着
        static readonly Vector3 ParkingPosition = new Vector3(0f, -10000f, 0f);

        static readonly Handedness[] Hands = { Handedness.Left, Handedness.Right };

        static readonly HandPart[] Parts =
        {
            HandPart.ThumbTip, HandPart.IndexTip, HandPart.MiddleTip, HandPart.RingTip, HandPart.LittleTip, HandPart.Palm,
        };

        [SerializeField, Tooltip("手的数据入口；留空时用主场景的")]
        HandTracking _hands;

        [SerializeField, Tooltip("指尖碰撞体的半径（米）")]
        float _fingertipRadius = 0.01f;

        [SerializeField, Tooltip("手掌碰撞体的半径（米）")]
        float _palmRadius = 0.035f;

        readonly List<HandContact> _contacts = new List<HandContact>();
        readonly List<Rigidbody> _bodies = new List<Rigidbody>();
        readonly List<XRHandJointID> _joints = new List<XRHandJointID>();

        /// <summary>
        /// 建出来的碰撞体，左手六个在前、右手六个在后
        /// </summary>
        public IReadOnlyList<HandContact> Contacts => _contacts;

        void Awake()
        {
            foreach (Handedness hand in Hands)
            {
                foreach (HandPart part in Parts)
                {
                    CreateCollider(hand, part);
                }
            }
        }

        void FixedUpdate()
        {
            using (FixedUpdateMarker.Auto())
            {
                HandTracking hands = InteractionSources.Resolve(_hands);
                for (int i = 0; i < _contacts.Count; i++)
                {
                    // 运动学刚体用 MovePosition，这一次物理步里到位，按新位置判断进出触发器
                    Vector3 target = ParkingPosition;
                    if (hands != null && hands.TryGetJointPose(_contacts[i].Hand, _joints[i], out Pose pose))
                    {
                        target = pose.position;
                    }

                    _bodies[i].MovePosition(target);
                }
            }
        }

        void OnDisable()
        {
            // 停用后 FixedUpdate 不再跑，碰撞体会停在原地；挪走，让碰着的物体收到 OnTriggerExit
            foreach (Rigidbody body in _bodies)
            {
                body.position = ParkingPosition;
            }
        }

        void CreateCollider(Handedness hand, HandPart part)
        {
            GameObject child = new GameObject(hand + " " + part);
            child.layer = IgnoreRaycastLayer;
            child.transform.SetParent(transform, false);
            child.transform.position = ParkingPosition;

            SphereCollider sphere = child.AddComponent<SphereCollider>();
            sphere.isTrigger = true;
            sphere.radius = part == HandPart.Palm ? _palmRadius : _fingertipRadius;

            Rigidbody body = child.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;

            HandContact contact = child.AddComponent<HandContact>();
            contact.Configure(hand, part);

            _contacts.Add(contact);
            _bodies.Add(body);
            _joints.Add(JointOf(part));
        }

        static XRHandJointID JointOf(HandPart part)
        {
            switch (part)
            {
                case HandPart.ThumbTip:
                    return XRHandJointID.ThumbTip;
                case HandPart.IndexTip:
                    return XRHandJointID.IndexTip;
                case HandPart.MiddleTip:
                    return XRHandJointID.MiddleTip;
                case HandPart.RingTip:
                    return XRHandJointID.RingTip;
                case HandPart.LittleTip:
                    return XRHandJointID.LittleTip;
                default:
                    return XRHandJointID.Palm;
            }
        }
    }
}
