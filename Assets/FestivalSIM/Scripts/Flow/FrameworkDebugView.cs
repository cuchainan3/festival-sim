using System;
using FestivalSIM.Interaction;
using FestivalSIM.Interaction.Toolkit;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Flow
{
    /// <summary>
    /// 桌面调试显示：只画在电脑窗口上（IMGUI），头显里看不到；显示当前节日、最近一次拒绝或失败、手在不在追踪、捏合、麦克风和电平
    /// Editor 和开发包里默认显示，正式包用命令行 -debugView 打开
    /// </summary>
    public sealed class FrameworkDebugView : MonoBehaviour
    {
        public const string DebugViewArgument = "-debugView";

        const float Width = 360f;

        [SerializeField, Tooltip("主场景里两只手的捏合（接 XRI 抓取的那两个）")]
        PinchDetector _leftPinch;

        [SerializeField]
        PinchDetector _rightPinch;

        bool _visible;
        GUIStyle _style;

        void Awake()
        {
            _visible = Application.isEditor || Debug.isDebugBuild
                || Array.IndexOf(Environment.GetCommandLineArgs(), DebugViewArgument) >= 0;
        }

        void OnGUI()
        {
            if (!_visible)
            {
                return;
            }

            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14, wordWrap = true };
            }

            GUILayout.BeginArea(new Rect(10f, 10f, Width, Screen.height - 20f));
            GUILayout.Box(Describe(), _style);
            GUILayout.EndArea();
        }

        string Describe()
        {
            if (!FestivalRuntime.IsReady)
            {
                return "主场景还没就绪";
            }

            HandTracking hands = FestivalRuntime.Hands;
            MicrophoneInput microphone = FestivalRuntime.Microphone;
            string flowText = DescribeFlow(FestivalRuntime.Flow);
            string handText = hands == null || !hands.IsRunning
                ? "没有手部子系统"
                : "左手 " + Mark(hands.IsTracked(Handedness.Left)) + "  右手 " + Mark(hands.IsTracked(Handedness.Right));
            string micText = microphone == null
                ? "没有麦克风组件"
                : microphone.Status + "\n电平 " + microphone.Level.ToString("0.000");
            return flowText + "\n手：" + handText + "\n捏合：" + DescribePinch() + "\n麦克风：" + micText;
        }

        static string DescribeFlow(FestivalFlow flow)
        {
            if (flow == null)
            {
                return "没有节日切换组件";
            }

            string current = flow.Current != null ? flow.Current.FestivalName : "（无）";
            string text = "当前节日 " + current;
            if (flow.IsSwitching)
            {
                text += "（切换中）";
            }
            else if (flow.Current != null && !flow.Current.AllowLeave)
            {
                text += "（暂时不让切走）";
            }

            text += "\n挥手或 PageDown 切到下一个";
            if (!string.IsNullOrEmpty(flow.LastProblem))
            {
                text += "\n最近：" + flow.LastProblem;
            }

            return text;
        }

        string DescribePinch()
        {
            if (_leftPinch == null || _rightPinch == null)
            {
                return "没有接";
            }

            return "左手 " + YesNo(_leftPinch.IsPinching) + "  右手 " + YesNo(_rightPinch.IsPinching);
        }

        static string YesNo(bool value)
        {
            return value ? "捏住" : "没捏";
        }

        static string Mark(bool tracked)
        {
            return tracked ? "在" : "不在";
        }
    }
}
