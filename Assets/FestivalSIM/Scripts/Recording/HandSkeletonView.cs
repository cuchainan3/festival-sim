using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Serialization;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Recording
{
    /// <summary>
    /// 头显里给测试者看的手：关节画成圆点，手指和指根连成线，碰没碰到小球由测试者自己看
    /// 挂在 XR Origin 的 Camera Offset 下，和头显相机同一个追踪空间，关节位姿直接当本地坐标用
    /// 只是显示，不进录制数据；拿不到手部关节时什么也不画
    /// </summary>
    public sealed class HandSkeletonView : MonoBehaviour
    {
        const float SubsystemRetrySeconds = 2f;

        // 自检时没有头显，相机停在 Camera Offset 的原点；造出来的两只手放在它前方，中指指尖相对
        static readonly Vector3 SelfTestRightMiddleTip = new Vector3(0.06f, -0.02f, 0.42f);
        static readonly Vector3 SelfTestLeftMiddleTip = new Vector3(-0.06f, -0.02f, 0.42f);

        [SerializeField, Tooltip("关节圆点的材质"), FormerlySerializedAs("_handMaterial")]
        Material _dotMaterial;

        [SerializeField, Tooltip("连线的材质")]
        Material _lineMaterial;

        [SerializeField, Tooltip("关节圆点的直径，米")]
        float _dotDiameter = 0.01f;

        [SerializeField, Tooltip("连线的宽度，米")]
        float _lineWidth = 0.005f;

        readonly List<XRHandSubsystem> _subsystems = new List<XRHandSubsystem>();
        XRHandSubsystem _subsystem;
        WaitForSecondsRealtime _retryWait;
        HandVisual _left;
        HandVisual _right;
        bool _selfTest;

        /// <summary>
        /// 自检截图用：不再读手部子系统，改为在相机前方显示一对造出来的手（手掌朝相机，手指横着相对）
        /// </summary>
        public void ShowSelfTestHands()
        {
            _selfTest = true;
            Unsubscribe();

            // 手背朝远离相机的方向，手掌就朝着相机
            Vector3[] positions = new Vector3[HandSkeletonGeometry.JointCount];
            HandSkeletonGeometry.BuildSelfTestHand(false, SelfTestRightMiddleTip, Quaternion.LookRotation(Vector3.left, Vector3.forward), positions);
            _right.SetAll(positions);
            HandSkeletonGeometry.BuildSelfTestHand(true, SelfTestLeftMiddleTip, Quaternion.LookRotation(Vector3.right, Vector3.forward), positions);
            _left.SetAll(positions);
            _right.Apply();
            _left.Apply();
        }

        void Awake()
        {
            _left = new HandVisual("Left Hand", transform, _dotMaterial, _lineMaterial, _dotDiameter, _lineWidth);
            _right = new HandVisual("Right Hand", transform, _dotMaterial, _lineMaterial, _dotDiameter, _lineWidth);
            _retryWait = new WaitForSecondsRealtime(SubsystemRetrySeconds);
        }

        void OnEnable()
        {
            StartCoroutine(WatchSubsystem());
        }

        // 退出或卸载场景时圆点可能已经销毁，这里不碰它们，只断开回调
        void OnDisable()
        {
            Unsubscribe();
        }

        // 手部子系统可能晚于场景启动，也可能中途停掉：没有在运行的就隔一会儿再找，找不到时不画
        IEnumerator WatchSubsystem()
        {
            while (!_selfTest)
            {
                if (_subsystem != null && !_subsystem.running)
                {
                    Unsubscribe();
                    _left.Hide();
                    _right.Hide();
                }

                if (_subsystem == null)
                {
                    _subsystem = HandJointSampler.FindRunning(_subsystems);
                    if (_subsystem != null)
                    {
                        _subsystem.updatedHands += OnUpdatedHands;
                    }
                }

                yield return _retryWait;
            }
        }

        void Unsubscribe()
        {
            if (_subsystem != null)
            {
                _subsystem.updatedHands -= OnUpdatedHands;
                _subsystem = null;
            }
        }

        // 子系统每帧更新两次，只用渲染前那次：位姿最新，画面跟手的延迟最小
        void OnUpdatedHands(XRHandSubsystem subsystem, XRHandSubsystem.UpdateSuccessFlags flags, XRHandSubsystem.UpdateType updateType)
        {
            if (updateType != XRHandSubsystem.UpdateType.BeforeRender)
            {
                return;
            }

            _left.Read(subsystem.leftHand);
            _right.Read(subsystem.rightHand);
            _left.Apply();
            _right.Apply();
        }

        /// <summary>
        /// 一只手的圆点和连线；关节位置是 HandSkeletonView 所在物体的本地坐标
        /// </summary>
        sealed class HandVisual
        {
            readonly Vector3[] _positions = new Vector3[HandSkeletonGeometry.JointCount];
            readonly bool[] _valid = new bool[HandSkeletonGeometry.JointCount];
            readonly Transform[] _dots = new Transform[HandSkeletonGeometry.JointCount];
            readonly Renderer[] _dotRenderers = new Renderer[HandSkeletonGeometry.JointCount];
            readonly LineRenderer[] _lines = new LineRenderer[HandSkeletonGeometry.LineCount];
            readonly Vector3[] _linePoints = new Vector3[HandSkeletonGeometry.MaxLinePoints];

            public HandVisual(string name, Transform parent, Material dotMaterial, Material lineMaterial, float dotDiameter, float lineWidth)
            {
                Transform root = new GameObject(name).transform;
                root.SetParent(parent, false);
                for (int i = 0; i < HandSkeletonGeometry.JointCount; i++)
                {
                    if (HandSkeletonGeometry.HasDot(i))
                    {
                        _dotRenderers[i] = CreateDot(root, dotMaterial, dotDiameter);
                        _dots[i] = _dotRenderers[i].transform;
                    }
                }

                for (int i = 0; i < _lines.Length; i++)
                {
                    _lines[i] = CreateLine(root, lineMaterial, lineWidth);
                }

                Hide();
            }

            public void Read(XRHand hand)
            {
                bool tracked = hand.isTracked;
                for (int i = 0; i < HandSkeletonGeometry.JointCount; i++)
                {
                    _valid[i] = false;
                    if (!tracked)
                    {
                        continue;
                    }

                    XRHandJoint joint = hand.GetJoint(XRHandJointIDUtility.FromIndex(i));
                    if ((joint.trackingState & XRHandJointTrackingState.Pose) != 0 && joint.TryGetPose(out Pose pose))
                    {
                        _positions[i] = pose.position;
                        _valid[i] = true;
                    }
                }
            }

            public void SetAll(Vector3[] positions)
            {
                for (int i = 0; i < HandSkeletonGeometry.JointCount; i++)
                {
                    _positions[i] = positions[i];
                    _valid[i] = true;
                }
            }

            public void Apply()
            {
                for (int i = 0; i < _dots.Length; i++)
                {
                    if (_dots[i] == null)
                    {
                        continue;
                    }

                    if (_dotRenderers[i].enabled != _valid[i])
                    {
                        _dotRenderers[i].enabled = _valid[i];
                    }

                    if (_valid[i])
                    {
                        _dots[i].localPosition = _positions[i];
                    }
                }

                for (int i = 0; i < _lines.Length; i++)
                {
                    int count = HandSkeletonGeometry.FillLine(i, _positions, _valid, _linePoints);
                    _lines[i].positionCount = count;
                    for (int point = 0; point < count; point++)
                    {
                        _lines[i].SetPosition(point, _linePoints[point]);
                    }
                }
            }

            public void Hide()
            {
                for (int i = 0; i < _valid.Length; i++)
                {
                    _valid[i] = false;
                }

                Apply();
            }

            static Renderer CreateDot(Transform root, Material material, float diameter)
            {
                GameObject dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                dot.name = "Joint";
                // 圆点只是显示，不参与物理
                Object.Destroy(dot.GetComponent<Collider>());
                dot.transform.SetParent(root, false);
                dot.transform.localScale = Vector3.one * diameter;
                Renderer renderer = dot.GetComponent<Renderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                return renderer;
            }

            static LineRenderer CreateLine(Transform root, Material material, float width)
            {
                GameObject lineObject = new GameObject("Line");
                lineObject.transform.SetParent(root, false);
                LineRenderer line = lineObject.AddComponent<LineRenderer>();
                line.useWorldSpace = false;
                line.sharedMaterial = material;
                line.widthMultiplier = width;
                line.numCornerVertices = 2;
                line.numCapVertices = 2;
                line.shadowCastingMode = ShadowCastingMode.Off;
                line.receiveShadows = false;
                line.positionCount = 0;
                return line;
            }
        }
    }
}
