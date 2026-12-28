using System.Linq;
using Codetective.Operations;
using NUnit.Framework;

namespace Codetective.Tests.Operations
{
    public sealed class PhotoInspectionTests
    {
        [TestCase(true)]
        [TestCase(false)]
        public void ZoomKeepsTheChosenPixelAndPanStaysInsideTheOriginal(bool mirrored)
        {
            var view = new PhotoInspection("hall", "test", "Hall", mirrored, "");
            var mark = view.Source(0.35f, 0.67f);
            view.ZoomAt(2.5f, 0.35f, 0.67f);
            Assert.That(view.Source(0.35f, 0.67f).X, Is.EqualTo(mark.X).Within(0.00001));
            Assert.That(view.Source(0.35f, 0.67f).Y, Is.EqualTo(mark.Y).Within(0.00001));
            view.Flip();
            Assert.That(view.Source(0.65f, 0.67f).X, Is.EqualTo(mark.X).Within(0.00001));
            view.Pan(100, -100);
            view.ZoomAt(100);
            Assert.That(view.Zoom, Is.EqualTo(6));
            view.Pan(-100, 100);
            Assert.That(view.Source(0, 0).X, Is.InRange(0f, 1f));
            Assert.That(view.Source(1, 1).Y, Is.InRange(0f, 1f));
            view.Reset();
            Assert.That(view.Zoom, Is.EqualTo(1));
            Assert.That(view.Mirrored, Is.EqualTo(mirrored));
        }

        [Test]
        public void APhotoReferenceDoesNotGrantTheImageOrAHiddenRegion()
        {
            var game = new KernelRuntime();
            var image = new Entity("shot", "Booth", game.Schemas.Require("Photo")) { CaseActionsOnly = true };
            image.SetValue("image", Datum.Text("CasePhotos/FairNoon"));
            game.Register(image, false);
            game.Discover("shot");
            Assert.That(game.Complete("shot.").Any(c => c.Replacement.Contains("inspectPhoto")), Is.False);
            Assert.That(game.Execute("shot.view()").Success, Is.False);
            Assert.That(game.ActivePhoto, Is.Null);
            game.Observe(new ObservationDefinition { subjectId = image.Id, field = "image", useCurrentField = true });
            Assert.That(game.Execute("shot.view()").Success, Is.True);
            Assert.That(game.ActivePhoto.Image, Is.EqualTo("CasePhotos/FairNoon"));
            Assert.That(game.InspectPhoto(0, float.NaN).Success, Is.False);
            Assert.That(game.InspectPhoto(-0.1f, 0.5f).Success, Is.False);
            Assert.That(game.InspectPhoto(0.5f, 0.5f).Success, Is.True);
            game.ClosePhoto();
            Assert.That(game.ActivePhoto, Is.Null);
        }

        [Test]
        public void RegionCoverageRequiresTheSameViewingDirection()
        {
            var a = new PhotoRegion { width = 1, height = 1, orientation = PhotoOrientation.AsReceived };
            var b = new PhotoRegion { x = 0.2f, y = 0.3f, width = 0.1f, height = 0.2f, orientation = PhotoOrientation.Flipped };
            Assert.That(a.Covers(b), Is.False);
            Assert.That(b.Contains(0.25f, 0.4f, false), Is.False);
            Assert.That(b.Contains(0.25f, 0.4f, true), Is.True);
            a.orientation = PhotoOrientation.Either;
            Assert.That(a.Covers(b), Is.True);
            b.width = 1;
            Assert.That(b.Valid, Is.False);
            Assert.That(default(PhotoRegion).Valid, Is.False);
        }
    }
}
