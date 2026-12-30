using NUnit.Framework;
using Display = Codetective.Terminal.ReportReviewTiming.Display;

namespace Codetective.Terminal.Tests
{
    public sealed class ReportReviewTimingTests
    {
        [TestCase(0f, 0)]
        [TestCase(.349f, 0)]
        [TestCase(.35f, 1)]
        [TestCase(.699f, 1)]
        [TestCase(.7f, 2)]
        [TestCase(1.049f, 2)]
        [TestCase(1.05f, 3)]
        [TestCase(2.45f, 3)]
        public void TheSameChecksPrecedeEitherVerdict(float seconds, int expected)
        {
            Assert.That(ReportReviewTiming.ChecksAt(seconds), Is.EqualTo(expected));
            Assert.That(ReportReviewTiming.VerdictAt(false), Is.EqualTo(1.4f));
            Assert.That(ReportReviewTiming.VerdictAt(true), Is.EqualTo(2.45f));
        }

        [Test]
        public void BackgroundRefreshDoesNotSpendTheRevealAndPollingNeverRestartsIt()
        {
            var timing = new ReportReviewTiming();
            Assert.That(timing.Show("return", false, true), Is.EqualTo(Display.WaitingForReader));
            Assert.That(timing.Playing, Is.Null);
            Assert.That(timing.Show("return", true, true), Is.EqualTo(Display.Start));
            Assert.That(timing.Show("return", true, true), Is.EqualTo(Display.Continue));
            timing.Finish();
            Assert.That(timing.Show("return", true, true), Is.EqualTo(Display.Complete));
            Assert.That(timing.Show("another", true, true), Is.EqualTo(Display.Start));
        }

        [Test]
        public void SkipAndReducedMotionLeaveBothReceiptsOpenForReview()
        {
            var timing = new ReportReviewTiming();
            Assert.That(timing.Show("solved", true, false), Is.EqualTo(Display.Complete));
            Assert.That(timing.Show("return", true, true), Is.EqualTo(Display.Start));
            Assert.That(timing.Show("return", true, false), Is.EqualTo(Display.Complete));
            Assert.That(timing.Playing, Is.Null);
            Assert.That(timing.Show("solved", true, true), Is.EqualTo(Display.Complete));
            Assert.That(timing.Show("return", true, true), Is.EqualTo(Display.Complete));
        }
    }
}
