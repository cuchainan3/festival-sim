using System;
using System.Collections.Generic;
using FestivalSIM.Flow;
using UnityEngine;

namespace FestivalSIM.Tests.PlayMode
{
    /// <summary>
    /// 测试用的过渡：按设定隔几帧做完、在 Play 里同步做完、一直不做完或直接抛异常，记下每次调用
    /// </summary>
    public sealed class TestTransition : SwitchTransition
    {
        public enum Behaviour
        {
            FinishAfterFrames,
            FinishInsidePlay,
            NeverFinish,
            ThrowInPlay,
        }

        public Behaviour Mode = Behaviour.FinishAfterFrames;
        public int Frames = 5;
        public float Timeout = 10f;
        public Func<string> Probe;
        public readonly List<string> Calls = new List<string>();
        public Action<int> LastFinished;

        int _pendingId = -1;
        int _countdown;

        public override void Play(int id, FestivalScene from, FestivalScene to, Vector3 origin, Action<int> finished)
        {
            string probe = Probe != null ? " " + Probe() : string.Empty;
            Calls.Add("Play " + id + " " + from.FestivalName + "->" + to.FestivalName + probe);
            LastFinished = finished;
            switch (Mode)
            {
                case Behaviour.FinishInsidePlay:
                    finished(id);
                    finished(id);
                    break;
                case Behaviour.ThrowInPlay:
                    throw new InvalidOperationException("测试过渡故意抛的异常");
                case Behaviour.NeverFinish:
                    break;
                default:
                    _pendingId = id;
                    _countdown = Frames;
                    break;
            }
        }

        public override float TimeoutSeconds => Timeout;

        public override void Cancel(int id)
        {
            Calls.Add("Cancel " + id);
            _pendingId = -1;
        }

        void Update()
        {
            if (_pendingId < 0)
            {
                return;
            }

            _countdown--;
            if (_countdown > 0)
            {
                return;
            }

            int id = _pendingId;
            _pendingId = -1;
            Calls.Add("Finish " + id);
            LastFinished(id);
        }
    }
}
