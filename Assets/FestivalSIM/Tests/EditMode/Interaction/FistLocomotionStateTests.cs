using System;
using FestivalSIM.Interaction.Core;
using NUnit.Framework;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 握拳移动的判断（工具箱里的可选工具）：握拳保持一会儿才算前进；张手保持一会儿后按偏离起点的距离转向，有死区；
    /// 追踪丢了、帧间隔异常时复位。用默认参数：握拳比例 1.25、张手 1.65、保持 0.15 秒、死区 4.5 厘米、满转 18 厘米
    /// </summary>
    public class FistLocomotionStateTests
    {
        const float Frame = 0.05f;

        [Test]
        public void Fist_CountsAfterHold()
        {
            FistLocomotionState state = new FistLocomotionState();

            state.Update(true, 1.0f, 0f, Frame);
            state.Update(true, 1.0f, 0f, Frame);
            Assert.That(state.IsFist, Is.False, "保持 0.1 秒还不够");

            state.Update(true, 1.0f, 0f, Frame);
            Assert.That(state.IsFist, Is.True, "保持 0.15 秒算握拳");
        }

        [Test]
        public void ExtendedFinger_StopsFist()
        {
            FistLocomotionState state = new FistLocomotionState();
            for (int i = 0; i < 4; i++)
            {
                state.Update(true, 1.0f, 0f, Frame);
            }

            state.Update(true, 1.8f, 0f, Frame, 1.0f);

            Assert.That(state.IsFist, Is.False, "有一根手指伸开就停");
        }

        [Test]
        public void OpenHand_TurnsBeyondDeadZone()
        {
            FistLocomotionState state = new FistLocomotionState();
            for (int i = 0; i < 4; i++)
            {
                state.Update(true, 2.0f, 0f, Frame, 2.0f);
            }

            Assert.That(state.IsOpenHand, Is.True);
            state.Update(true, 2.0f, 0.03f, Frame, 2.0f);
            Assert.That(state.Turn, Is.EqualTo(0f), "死区里不转");
            state.Update(true, 2.0f, 0.18f, Frame, 2.0f);
            Assert.That(state.Turn, Is.EqualTo(1f).Within(1e-5f), "到满转距离转满");
            state.Update(true, 2.0f, -0.1f, Frame, 2.0f);
            Assert.That(state.Turn, Is.EqualTo(-(0.1f - 0.045f) / (0.18f - 0.045f)).Within(1e-4f), "往另一边按比例转");
        }

        [Test]
        public void LostTrackingOrBadFrame_Resets()
        {
            FistLocomotionState state = new FistLocomotionState();
            for (int i = 0; i < 4; i++)
            {
                state.Update(true, 1.0f, 0f, Frame);
            }

            state.Update(false, 1.0f, 0f, Frame);
            Assert.That(state.IsFist, Is.False, "追踪丢了停");

            for (int i = 0; i < 4; i++)
            {
                state.Update(true, 1.0f, 0f, Frame);
            }

            state.Update(true, 1.0f, 0f, 0.5f);
            Assert.That(state.IsFist, Is.False, "帧间隔超过 0.2 秒（卡顿、切出窗口）停");
        }

        [Test]
        public void InvalidParameters_Throw()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new FistLocomotionState(close: 1.7f, open: 1.6f));
        }
    }
}
