#if UNITY_EDITOR
using Codetective.Interaction;
using Codetective.Presentation;
using NUnit.Framework;
using UnityEngine;

namespace Codetective.Terminal.Tests.UI
{
    public sealed class MotionFeedbackTests
    {
        [Test]
        public void PausedCueWaitsAndZeroStrengthSettlesEvenWhilePaused()
        {
            float before = PresentationMotion.Strength;
            try
            {
                PresentationMotion.Strength = 2;
                Assert.That(PresentationMotion.Strength, Is.EqualTo(1));
                Assert.That(PresentationMotion.Advance(.25f, .2f, 0), Is.EqualTo(.25f));
                Assert.That(PresentationMotion.Advance(.25f, .2f, .05f), Is.EqualTo(.5f).Within(.0001f));
                Assert.That(PresentationMotion.Advance(.25f, .2f, 1), Is.EqualTo(1));
                PresentationMotion.Strength = -1;
                Assert.That(PresentationMotion.Advance(.25f, .2f, 0), Is.EqualTo(1));
                var owner = new GameObject("ReducedMotionOwner", typeof(RectTransform));
                try
                {
                    int samples = 0;
                    MotionCue.Play(owner.transform, 1, t => { samples++; Assert.That(t, Is.EqualTo(1)); });
                    Assert.That(samples, Is.EqualTo(1));
                    Assert.That(owner.GetComponent<MotionCue>(), Is.Null);
                }
                finally { Object.DestroyImmediate(owner); }
            }
            finally { PresentationMotion.Strength = before; }
        }

        [TestCase(15)]
        [TestCase(24)]
        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        [TestCase(144)]
        public void LowAndHighFrameRatesKeepTheThreeChecksAndVerdict(int fps)
        {
            float before = PresentationMotion.Strength;
            try
            {
                PresentationMotion.Strength = 1;
                foreach (bool returned in new[] { false, true })
                {
                    float length = ReportReviewTiming.VerdictAt(returned);
                    int frame = 0, marks = 0;
                    float t = 0;
                    while (t < 1 && frame < 4 * fps)
                    {
                        t = PresentationMotion.Advance(t, length, 1f / fps);
                        int count = ReportReviewTiming.ChecksAt(t * length);
                        Assert.That(count, Is.InRange(marks, marks + 1));
                        marks = count;
                        frame++;
                    }
                    Assert.That(marks, Is.EqualTo(3));
                    Assert.That((float)frame / fps, Is.EqualTo(length).Within(1.01f / fps));
                }
            }
            finally { PresentationMotion.Strength = before; }
        }

        [Test]
        public void HandoffCopiesOnlyMeshesAndKeepsThePhysicalItemIndependent()
        {
            var host = new GameObject("Carry");
            var disk = new GameObject("Disk", typeof(BoxCollider));
            Transform visual = null;
            try
            {
                var carry = host.AddComponent<ItemCarryController>();
                var item = disk.AddComponent<HoldableItem>();
                var model = GameObject.CreatePrimitive(PrimitiveType.Cube);
                model.transform.SetParent(disk.transform, false);
                model.transform.localScale = new Vector3(.133f, .0032f, .133f);
                disk.transform.SetPositionAndRotation(new Vector3(1, 2, 3), Quaternion.Euler(0, 80, 0));
                carry.Register(item);
                visual = carry.CopyVisual(item);
                Assert.That(visual.position, Is.EqualTo(disk.transform.position));
                Assert.That(visual.GetComponentInChildren<Collider>(true), Is.Null);
                Assert.That(visual.GetComponentInChildren<HoldableItem>(true), Is.Null);
                Assert.That(visual.GetComponentInChildren<MeshFilter>().sharedMesh, Is.SameAs(model.GetComponent<MeshFilter>().sharedMesh));
                disk.SetActive(false);
                Assert.That(visual.GetComponentInChildren<MeshRenderer>().enabled, Is.True);
            }
            finally
            {
                if (visual != null) Object.DestroyImmediate(visual.gameObject);
                Object.DestroyImmediate(disk);
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void RoomEffectsShaderIsIncludedAndCompiles()
        {
            var shader = Resources.Load<Shader>("RoomAtmosphere");
            Assert.That(shader, Is.Not.Null);
            Assert.That(UnityEditor.ShaderUtil.ShaderHasError(shader), Is.False);
        }
    }
}
#endif
