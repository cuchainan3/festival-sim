using FestivalSIM.Classroom;
using FestivalSIM.Flow;
using NUnit.Framework;
using UnityEngine;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 道具跟着扩散：按包围盒中心到球心的距离，旧的藏、新的放；结束和取消后都放出；只动 forceRenderingOff，
    /// 节日自己关掉的渲染器结束后仍是关的
    /// </summary>
    public class FestivalContentRevealTests
    {
        GameObject _oldRoot;
        GameObject _newRoot;

        [SetUp]
        public void CreateFestivals()
        {
            _oldRoot = new GameObject("Old");
            _oldRoot.AddComponent<FestivalScene>();
            _newRoot = new GameObject("New");
            _newRoot.AddComponent<FestivalScene>();
        }

        [TearDown]
        public void DestroyFestivals()
        {
            Object.DestroyImmediate(_oldRoot);
            Object.DestroyImmediate(_newRoot);
        }

        static Renderer Cube(GameObject root, Vector3 position)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.transform.SetParent(root.transform, false);
            cube.transform.position = position;
            cube.transform.localScale = Vector3.one * 0.2f;
            return cube.GetComponent<Renderer>();
        }

        [Test]
        public void Apply_HidesOldAndShowsNew_WithinRadius()
        {
            Renderer oldNear = Cube(_oldRoot, new Vector3(1f, 0f, 0f));
            Renderer oldFar = Cube(_oldRoot, new Vector3(5f, 0f, 0f));
            Renderer newNear = Cube(_newRoot, new Vector3(0f, 0f, 1f));
            Renderer newFar = Cube(_newRoot, new Vector3(0f, 0f, 5f));
            FestivalContentReveal reveal = new FestivalContentReveal();

            reveal.Begin(_oldRoot.GetComponent<FestivalScene>(), _newRoot.GetComponent<FestivalScene>());
            Assert.That(newNear.forceRenderingOff && newFar.forceRenderingOff, Is.True, "新节日的先全藏");
            Assert.That(oldNear.forceRenderingOff || oldFar.forceRenderingOff, Is.False);

            reveal.Apply(Vector3.zero, 2f);
            Assert.That(oldNear.forceRenderingOff, Is.True, "球里的旧东西藏起来");
            Assert.That(oldFar.forceRenderingOff, Is.False);
            Assert.That(newNear.forceRenderingOff, Is.False, "球里的新东西放出来");
            Assert.That(newFar.forceRenderingOff, Is.True);

            reveal.End();
            Assert.That(newFar.forceRenderingOff || oldFar.forceRenderingOff || oldNear.forceRenderingOff, Is.False, "结束后都放出");
        }

        [Test]
        public void End_LeavesFestivalsOwnEnabledFlag()
        {
            Renderer gift = Cube(_newRoot, new Vector3(0f, 0f, 1f));
            FestivalContentReveal reveal = new FestivalContentReveal();

            reveal.Begin(_oldRoot.GetComponent<FestivalScene>(), _newRoot.GetComponent<FestivalScene>());
            gift.enabled = false;
            reveal.Apply(Vector3.zero, 3f);
            reveal.End();

            Assert.That(gift.enabled, Is.False, "节日在 Start 里关掉的渲染器，扩散结束后仍是关的");
            Assert.That(gift.forceRenderingOff, Is.False);
        }
    }
}
