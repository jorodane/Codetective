using Codetective.Gameplay;
using NUnit.Framework;

namespace Codetective.Tests
{
    public sealed class ConsultationResponseLayoutTests
    {
        [TestCase(1, 1)]
        [TestCase(2, 2)]
        [TestCase(8, 3)]
        [TestCase(20, 3)]
        public void ShortAnswersFitInRowsWithoutClippingOrOverlap(int count, int columns)
        {
            const float width = 600;
            var layout = ConsultationResponseLayout.Arrange(count, width, _ => 80, (_, __) => 20);
            Assert.That(layout.Columns, Is.EqualTo(columns));
            Assert.That(layout.Cells.Length, Is.EqualTo(count));
            for (int i = 0; i < count; i++)
            {
                ConsultationResponseCell cell = layout.Cells[i];
                Assert.That(cell.X, Is.GreaterThanOrEqualTo(0));
                Assert.That(cell.X + cell.Width, Is.LessThanOrEqualTo(width + 0.001f));
                Assert.That(cell.Y + cell.Height, Is.LessThanOrEqualTo(layout.Height + 0.001f));
                for (int j = i + 1; j < count; j++)
                {
                    ConsultationResponseCell next = layout.Cells[j];
                    bool overlap = cell.X < next.X + next.Width && cell.X + cell.Width > next.X &&
                        cell.Y < next.Y + next.Height && cell.Y + cell.Height > next.Y;
                    Assert.That(overlap, Is.False, "Overlapping choices " + i + " / " + j);
                }
            }
            ConsultationResponseCell last = layout.Cells[count - 1];
            Assert.That(last.X + last.Width, Is.EqualTo(width).Within(0.001f));
        }

        [Test]
        public void AutomaticUsesFullWidthForLongAnswersAndListCanBeChosenExplicitly()
        {
            var automatic = ConsultationResponseLayout.Arrange(5, 550, index => index == 3 ? 470 : 85, (_, __) => 20);
            Assert.That(automatic.Columns, Is.EqualTo(1));
            Assert.That(automatic.Cells[3].Width, Is.EqualTo(550));
            var list = ConsultationResponseLayout.Arrange(5, 550, _ => 85, (_, __) => 20, ConsultationResponseArrangement.List);
            Assert.That(list.Columns, Is.EqualTo(1));
            Assert.That(list.Cells[4].Y, Is.GreaterThan(list.Cells[0].Y));
        }

        [Test]
        public void GridExpandsRowsForWrappedTextAndFillsTheLastRow()
        {
            var grid = ConsultationResponseLayout.Arrange(5, 350, _ => 600,
                (index, width) => index == 1 && width < 200 ? 72 : 20, ConsultationResponseArrangement.Grid);
            Assert.That(grid.Columns, Is.EqualTo(2));
            Assert.That(grid.Cells[0].Height, Is.EqualTo(82));
            Assert.That(grid.Cells[1].Height, Is.EqualTo(82));
            Assert.That(grid.Cells[2].Y, Is.EqualTo(82 + ConsultationResponseLayout.Gap));
            Assert.That(grid.Cells[4].X, Is.EqualTo(0));
            Assert.That(grid.Cells[4].Width, Is.EqualTo(350));
        }
    }
}
