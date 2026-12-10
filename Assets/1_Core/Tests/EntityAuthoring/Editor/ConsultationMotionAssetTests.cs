using Codetective.Gameplay;
using NUnit.Framework;
using UnityEngine;

namespace Codetective.Tests
{
    public sealed class ConsultationMotionAssetTests
    {
        [TestCase("m_LocalPosition.x", ConsultationMotionChannel.PositionX)]
        [TestCase("m_LocalPosition.z", ConsultationMotionChannel.PositionZ)]
        [TestCase("m_LocalRotation.w", ConsultationMotionChannel.RotationW)]
        [TestCase("localEulerAnglesRaw.y", ConsultationMotionChannel.EulerY)]
        [TestCase("localEulerAnglesBaked.z", ConsultationMotionChannel.EulerZ)]
        [TestCase("m_LocalScale.y", ConsultationMotionChannel.ScaleY)]
        public void NativeTransformBindingsHaveStableMotionChannels(string property, ConsultationMotionChannel expected)
        {
            Assert.That(ConsultationMotionCurve.TryChannel(property, out ConsultationMotionChannel channel), Is.True);
            Assert.That(channel, Is.EqualTo(expected));
        }

        [TestCase("m_IsActive")]
        [TestCase("m_LocalPosition.w")]
        [TestCase("m_LocalRotation.x.extra")]
        [TestCase("blendShape.Face")]
        [TestCase("RootT.x")]
        public void UnsupportedBindingsAreNotExported(string property)
        { Assert.That(ConsultationMotionCurve.TryChannel(property, out _), Is.False); }

        [Test]
        public void MotionLibraryRejectsAmbiguousIdsRatherThanChoosingAnArbitraryAsset()
        {
            var library = ScriptableObject.CreateInstance<DialoguePresentationDefinition>();
            var first = ScriptableObject.CreateInstance<ConsultationMotionAsset>();
            var second = ScriptableObject.CreateInstance<ConsultationMotionAsset>();
            try
            {
                first.motionId = "adjust"; second.motionId = "adjust";
                library.motions = new[] { first, first };
                Assert.That(library.Motion("adjust"), Is.SameAs(first));
                Assert.That(library.Motion(""), Is.Null);
                library.motions = new[] { first, second };
                Assert.That(library.Motion("adjust"), Is.Null);
            }
            finally { Object.DestroyImmediate(first); Object.DestroyImmediate(second); Object.DestroyImmediate(library); }
        }
    }
}
