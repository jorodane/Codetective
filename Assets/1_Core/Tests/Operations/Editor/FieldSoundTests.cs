using System.Linq;
using Codetective.Operations;
using NUnit.Framework;

namespace Codetective.Tests.Operations
{
    public sealed class FieldSoundTests
    {
        private static KernelRuntime World()
        {
            var r = ClinicScenario.Create();
            r.Language = CommandLocale.Korean;
            r.CreateInstance("Place", "dock", "부두");
            r.CreateInstance("Place", "office", "사무실");
            var person = r.CreateInstance("Person", "worker", "배달원");
            person.SetValue("voice", Datum.Text("낮은 목소리"));
            r.CreateInstance("Recording", "tape", "통화");
            r.RegisterRecording("tape", new[] { new RecordingSegment { speakerId = "worker", text = "네." } });
            r.RegisterFieldRoom("dock", "a", new FieldLayout { entryMeters = 60, sounds = new[]
            {
                new FieldSoundCue { x = 14, y = 88, segment = new RecordingSegment
                    { kind = RecordingPart.Sound, seconds = 30, text = "낙숫물", peaks = "91000" } },
                new FieldSoundCue { segment = new RecordingSegment { kind = RecordingPart.Silence, seconds = 30 } },
                new FieldSoundCue { sourceId = "worker", pinTrigger = "heard.worker", segment = new RecordingSegment
                    { speakerId = "worker", text = "동문에서 기다려요", seconds = 60, peaks = "912345" } }
            } });
            r.RegisterFieldRoom("office", "a", new FieldLayout { column = 1, sounds = new[]
            {
                new FieldSoundCue { segment = new RecordingSegment { kind = RecordingPart.Sound, text = "삐삐", seconds = 10 },
                    startTrigger = "alarm", stopTrigger = "off" }
            } });
            r.ConnectFieldRooms("dock", "office", 60);
            r.RegisterFieldObject("worker", new FieldPlacement { placeId = "dock", x = 16, y = 34,
                patrolMinutes = 2, alternateX = 76, alternateY = 56 });
            r.ValidateFieldMap();
            return r;
        }

        [Test]
        public void OnlyPinningACompleteReceivedCueRecordsTheObservation()
        {
            var r = World();
            r.MoveThread("thread01", "dock");
            r.Tick(1.5);
            var held = r.FieldAudio("dock");
            Assert.That(r.MarkFieldSound(held.Page().Current.Origin), Is.False);
            r.Tick(1);
            Assert.That(r.MarkFieldSound(held.Page().Lines.Last().Origin), Is.False);
            Assert.That(r.GetTrigger("heard.worker"), Is.False);
            r.Disconnect("thread01");
            r.Restore(r.Capture());
            var line = r.FieldAudio("dock").Page().Lines.Single(l => l.HasVoice);
            Assert.That(r.MarkFieldSound(line.Origin), Is.True);
            Assert.That(r.MarkFieldSound(line.Origin), Is.False);
            r.Restore(r.Capture());
            Assert.That(r.GetTrigger("heard.worker"), Is.True);
        }

        [Test]
        public void ArrivingHalfwayThroughAClipCannotSatisfyTheCaseCondition()
        {
            var r = World();
            r.Tick(.5);
            r.MoveThread("thread01", "dock");
            r.Tick(1.5);
            var tail = r.FieldAudio("dock").Page().Lines.Last();
            Assert.That(tail.Origin, Is.Not.Null);
            Assert.That(tail.Origin.CanMark, Is.False);
            Assert.That(r.MarkFieldSound(tail.Origin), Is.False);
            Assert.That(r.GetTrigger("heard.worker"), Is.False);
        }

        [Test]
        public void StartsAtArrivalWithNoFutureSamplesAndNoDuplicateTrackForTwoListeners()
        {
            var r = World();
            r.MoveThread("thread01", "dock");
            r.MoveThread("thread02", "dock");
            r.Tick(1);
            Assert.That(r.FieldAudio("dock"), Is.Null);
            r.Tick(0.5);
            var page = r.FieldAudio("dock").Page();
            Assert.That(page.Lines, Has.Count.EqualTo(2));
            Assert.That(page.Lines[0].SignalLost, Is.True);
            Assert.That(page.Lines[1].Start, Is.EqualTo(270).Within(0.001));
            Assert.That(page.Lines[1].Text, Is.EqualTo("동문에서…"));
            Assert.That(page.Lines[1].Peaks, Is.EqualTo("912"));
            Assert.That(page.Lines[1].Label, Is.EqualTo("낮은 목소리"));
            Assert.That(r.FieldAudio("office"), Is.Null);
            r.Disconnect("thread01");
            r.Tick(1.5);
            var lines = r.FieldAudio("dock").Page().Lines;
            Assert.That(lines.Select(l => l.Text), Is.EqualTo(new[] { "", "동문에서 기다려요", "낙숫물", "…" }));
            Assert.That(lines[2].Origin.X, Is.EqualTo(14));
            Assert.That(lines[2].Origin.Y, Is.EqualTo(88));
            Assert.That(lines[3].SignalLost, Is.False);
            Assert.That(lines[3].Origin, Is.Null);
        }

        [Test]
        public void TraceUsesPositionAtReceptionAndSharesVoiceNotesWithoutTouchingTheOpenTape()
        {
            var r = World();
            r.MoveThread("thread01", "dock");
            r.Tick(4);
            var before = r.FieldAudio("dock");
            Assert.That(r.Execute("tape.play()").Success, Is.True);
            var tape = r.ActiveRecording;
            Assert.That(r.NameRecordingVoice("전화 상대"), Is.True);
            r.SetFieldPosition("worker", "office", 90, 12);
            var speech = r.FieldAudio("dock").Page().Lines.Where(l => l.HasVoice).ToArray();
            Assert.That(speech.Select(l => (l.Origin.X, l.Origin.Y)), Is.EqualTo(new[] { (16, 34), (76, 56) }));
            Assert.That(speech.All(l => l.Origin.Person && l.Origin.RoomId == "dock"), Is.True);
            Assert.That(speech.All(l => l.Label == "전화 상대"), Is.True);
            Assert.That(before.Page().Lines.Last().Label, Is.EqualTo("낮은 목소리"));
            Assert.That(FieldSoundArchive.Clock(speech[1].Origin.Time), Is.EqualTo("D01  09:03:00"));
            Assert.That(r.ActiveRecording, Is.SameAs(tape));
            Assert.That(tape.Playing, Is.True);
            r.Tick(2);
            Assert.That(r.FieldAudio("dock").Page().Lines.Count(l => l.HasVoice), Is.EqualTo(2));
        }

        [Test]
        public void ADetachedPageDoesNotSlideAndTheFourthOlderPageCannotBeRead()
        {
            var r = World();
            r.MoveThread("thread01", "dock");
            r.Tick(21);
            var paused = r.FieldAudio("dock");
            Assert.That(paused.MaxBack, Is.EqualTo(3));
            Assert.That(paused.PageEnd(4), Is.EqualTo(paused.PageEnd(3)));
            Assert.That(paused.Page(3).Lines.First().Origin.Time, Is.EqualTo(541 * 60));
            r.Tick(30);
            var live = r.FieldAudio("dock");
            Assert.That(live.Head, Is.EqualTo(paused.Head + 1800));
            Assert.That(paused.Page(3).Lines.First().Origin.Time, Is.EqualTo(541 * 60));
            Assert.That(live.Page(3).Lines.First().Origin.Time, Is.EqualTo(571 * 60));
            Assert.That(r.Capture().fieldSounds.Length, Is.LessThanOrEqualTo(31));
            for (int i = 0; i <= 3; i++) Assert.That(paused.Page(i).Duration, Is.EqualTo(300).Within(0.001));
        }

        [Test]
        public void DepartureLeavesAGapAndUnobservedChangesDoNotRewriteHistoryEvenOnReload()
        {
            var r = World();
            r.MoveThread("thread01", "dock");
            r.Tick(2);
            r.MoveThread("thread01", "office");
            r.Tick(1.5);
            var frozen = r.FieldAudio("dock").Head;
            Assert.That(r.FieldAudio("office").Page().Lines.Last().Origin, Is.Null);
            r.SetTrigger("alarm", true);
            r.Tick(0.5);
            r.SetTrigger("off", true);
            r.Tick(0.25);
            var save = r.Capture();
            r = World();
            r.Restore(save);
            Assert.That(r.FieldAudio("dock").Head, Is.EqualTo(frozen));
            var office = r.FieldAudio("office").Page().Lines;
            Assert.That(office.Any(l => l.Text == "삐삐"), Is.True);
            Assert.That(office.Last().Origin, Is.Null);
            r.MoveThread("thread01", "dock");
            r.Tick(1.5);
            var lines = r.FieldAudio("dock").Page().Lines;
            Assert.That(lines.Count(l => l.SignalLost), Is.EqualTo(2));
            Assert.That(lines.Last(l => l.SignalLost).End - lines.Last(l => l.SignalLost).Start, Is.EqualTo(195).Within(0.001));
            Assert.That(lines.Last().Text, Does.StartWith("…").And.Not.Contain("동문"));
            r.Entity("dock").SetEntityAccess(PlayerAccess.Internal);
            Assert.That(r.FieldAudio("dock"), Is.Null);
        }

        [Test]
        public void HoldingSeveralRoomsUsesTheLastDisplayedInstantAndHidesNewlyReceivedSpeech()
        {
            var r = World();
            r.MoveThread("thread01", "dock");
            r.MoveThread("thread02", "office");
            r.Tick(3.5);
            var displayed = r.FieldAudio("office");
            r.Tick(0.5);
            var held = r.FieldAudio("dock", displayed);
            Assert.That(held.Head, Is.EqualTo(displayed.Head));
            Assert.That(held.Page().Lines.Last().Text, Is.EqualTo("동문에서…"));
            Assert.That(r.FieldAudio("dock").Page().Lines.Last().Text, Is.EqualTo("동문에서 기다려요"));
        }

        [Test]
        public void CrossingAPageBreakKeepsOneTranscriptButDoesNotInventUnheardWords()
        {
            var r = World();
            r.MoveThread("thread01", "dock");
            r.Tick(6.25);
            var audio = r.FieldAudio("dock");
            var left = audio.Page(1).Lines.Last();
            var right = audio.Page().Lines.First();
            Assert.That(left.Text, Is.EqualTo("동문에서 기다려요"));
            Assert.That(right.Text, Is.EqualTo(left.Text));
            Assert.That(right.Origin.Time, Is.EqualTo(left.Origin.Time));
            Assert.That(left.End - left.Start, Is.EqualTo(15).Within(0.001));
            Assert.That(right.End, Is.EqualTo(45).Within(0.001));
            Assert.That(audio.Page().Lines.Last().Text, Is.EqualTo("낙숫물"));
        }

        [Test]
        public void LongStepsPreserveTheFirstHeardLocationAndSingleRunTracksDoNotLoop()
        {
            KernelRuntime Once()
            {
                var r = ClinicScenario.Create();
                r.CreateInstance("Place", "room", "방");
                r.CreateInstance("Person", "person", "사람");
                r.RegisterFieldRoom("room", "a", new FieldLayout { entryMeters = 60, playOnce = true,
                    sounds = new[] { new FieldSoundCue { sourceId = "person", segment = new RecordingSegment
                        { kind = RecordingPart.Sound, seconds = 1800, text = "숨소리" } } } });
                r.RegisterFieldObject("person", new FieldPlacement { placeId = "room", x = 11, y = 15,
                    patrolMinutes = 2, alternateX = 77, alternateY = 66 });
                r.MoveThread("thread01", "room");
                return r;
            }
            var fast = Once();
            var gradual = Once();
            fast.Tick(31);
            for (int i = 0; i < 124; i++) gradual.Tick(0.25);
            foreach (var r in new[] { fast, gradual })
            {
                var page = r.FieldAudio("room").Page();
                Assert.That(page.Lines.Count, Is.EqualTo(2));
                Assert.That(page.Lines.First().Origin.Time, Is.EqualTo(541 * 60));
                Assert.That(page.Lines.First().Origin.X, Is.EqualTo(11));
                Assert.That(page.Lines.Last().Origin, Is.Null);
                Assert.That(page.Lines.Last().SignalLost, Is.False);
                Assert.That(page.Lines.Last().Start, Is.EqualTo(240).Within(0.001));
            }
            var save = fast.Capture();
            save.fieldSounds[0].duration = double.NaN;
            Assert.Throws<CommandException>(() => Once().Restore(save));
        }

        [Test]
        public void ValidatesSourceAndEnvelopeAndCanStartFromAnOlderSave()
        {
            var r = World();
            r.CreateInstance("Place", "port", "항구");
            var cue = new FieldSoundCue { sourceId = "missing", segment = new RecordingSegment
                { kind = RecordingPart.Sound, text = "종", peaks = "X" } };
            var layout = new FieldLayout { entryMeters = 60, sounds = new[] { cue } };
            Assert.Throws<CommandException>(() => r.RegisterFieldRoom("port", "b", layout));
            cue.segment.peaks = "901";
            r.RegisterFieldRoom("port", "b", layout);
            Assert.Throws<CommandException>(() => r.ValidateFieldMap());
            var old = World().Capture();
            old.fieldSounds = null;
            var clean = World();
            clean.Restore(old);
            Assert.That(clean.FieldAudio("dock"), Is.Null);
        }
    }
}
