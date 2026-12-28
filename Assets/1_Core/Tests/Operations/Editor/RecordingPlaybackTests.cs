using System;
using System.Linq;
using Codetective.Operations;
using NUnit.Framework;

namespace Codetective.Tests.Operations
{
    public sealed class RecordingPlaybackTests
    {
        private static KernelRuntime World()
        {
            var game = new KernelRuntime { Language = CommandLocale.Korean };
            foreach (string id in new[] { "firstWitness", "secondWitness" })
            {
                var person = new Entity(id, "미공개 이름", game.Schemas.Require("Person"));
                person.SetValue("voice", Datum.Text("중년 남성"));
                game.Register(person, false);
            }
            void Tape(string id, params RecordingSegment[] sections)
            {
                game.Register(new Entity(id, "무전 기록", game.Schemas.Require("Recording")) { CaseActionsOnly = true }, false);
                game.RegisterRecording(id, sections);
            }
            Tape("tape",
                new RecordingSegment { seconds = 1, speakerId = "firstWitness", text = "계십니까?", peaks = "0123456789" },
                new RecordingSegment { seconds = 3, speakerId = "secondWitness", text = "예." },
                new RecordingSegment { seconds = 0.5, kind = RecordingPart.Silence },
                new RecordingSegment { seconds = 1.5, kind = RecordingPart.Sound, text = "종소리" },
                new RecordingSegment { seconds = 2, speakerId = "firstWitness", text = "끊겠습니다." });
            Tape("copy",
                new RecordingSegment { speakerId = "firstWitness", text = "계십니까?" },
                new RecordingSegment { voiceTag = "A", text = "어." },
                new RecordingSegment { text = "여기." },
                new RecordingSegment { voiceTag = "A", text = "갑니다." },
                new RecordingSegment { speakerId = "firstWitness", voiceTag = "B", text = "다시 접니다." });
            game.CaptureScenarioEntityDefaults();
            return game;
        }

        private static RecordingPlayback Open(KernelRuntime game, string id = "tape")
        {
            game.Discover(id);
            var result = game.Execute(id + ".재생하기()");
            Assert.That(result.Success, Is.True, result.Message);
            Assert.That(result.Message, Does.Not.Contain("미공개").And.Not.Contain("Witness"));
            return game.ActiveRecording;
        }

        [Test]
        public void MentionIsNotDeliveryAndHearingAVoiceDoesNotDiscoverAPerson()
        {
            KernelRuntime game = World();
            Assert.That(game.Execute("tape.play()").Success, Is.False);
            game.RegisterMail(new StoryMail { id = "memo", subject = "전화", body = "[[tape|무전 기록]]을 요청했습니다." });
            game.ReadMail("memo");
            Assert.That(game.IsIdentityOnly("tape"), Is.True);
            Assert.That(game.Execute("tape.재생()").Success, Is.False);
            Assert.That(game.Complete("tape.").Any(c => c.Replacement.Contains("재생")), Is.False);
            Assert.That(game.ActiveRecording, Is.Null);
            RecordingPlayback view = Open(game);
            Assert.That(game.Complete("tape.").Any(c => c.Replacement == "tape.재생하기()"), Is.True);
            Assert.That(view.Current.Label, Is.EqualTo("중년 남성"));
            Assert.That(view.Current.Peak(0.99), Is.EqualTo(1));
            view.Advance(8);
            Assert.That(game.IsDiscovered("firstWitness"), Is.False);
            Assert.That(game.IsDiscovered("secondWitness"), Is.False);
            Assert.That(game.Execute("firstWitness.목소리특징").Success, Is.False);
            Assert.That(game.Observations.Any(o => o.subjectId.EndsWith("Witness")), Is.False);
        }

        [Test]
        public void SilentPlaybackFollowsTimeAndPicksSectionsRatherThanEqualWidthBuckets()
        {
            KernelRuntime game = World();
            RecordingPlayback view = Open(game);
            Assert.That(view.Playing, Is.True);
            Assert.That(view.Duration, Is.EqualTo(8));
            view.Advance(1);
            Assert.That(view.Index, Is.EqualTo(1));
            view.Toggle();
            view.Advance(10);
            Assert.That(view.Position, Is.EqualTo(1));
            view.Select(view.IndexAt(3.99));
            Assert.That(view.Current.Text, Is.EqualTo("예."));
            view.Next();
            Assert.That(view.Position, Is.EqualTo(4));
            Assert.That(view.Current.Feature, Is.EqualTo("무음"));
            Assert.That(view.Current.Peak(4.1), Is.Zero);
            Assert.That(game.NameRecordingVoice("범인"), Is.False);
            view.Toggle();
            view.Advance(1);
            Assert.That(view.Current.Text, Is.EqualTo("종소리"));
            Assert.That(game.NameRecordingVoice("종"), Is.False);
            view.Previous();
            Assert.That(view.Playing, Is.False);
            view.First();
            view.Previous();
            Assert.That(view.Position, Is.Zero);
            view.End();
            Assert.That(view.Index, Is.EqualTo(4));
            Assert.That(view.Position, Is.EqualTo(8));
            view.Toggle();
            Assert.That(view.Position, Is.Zero);
            view.Advance(100);
            Assert.That(view.Playing, Is.False);
            Assert.That(view.Position, Is.EqualTo(view.Duration));
            Assert.That(view.Current.Text, Is.EqualTo("끊겠습니다."));
            Assert.That(RecordingPlayback.Clock(61.5), Is.EqualTo("01:01.5"));
            Assert.That(game.Minute, Is.EqualTo(540));
        }

        [Test]
        public void RenamingIsARevisableHypothesisIsolatedByVoiceAndSave()
        {
            KernelRuntime game = World();
            RecordingPlayback view = Open(game);
            int observations = game.Observations.Count;
            int saves = 0;
            game.NarrativeChanged += () => saves++;
            Assert.That(game.NameRecordingVoice("  범인?  "), Is.True);
            Assert.That(saves, Is.EqualTo(1));
            Assert.That(game.NameRecordingVoice("범인?"), Is.True);
            Assert.That(saves, Is.EqualTo(1));
            Assert.That(view.Lines[4].Label, Is.EqualTo("범인?"));
            Assert.That(view.Lines[1].Label, Is.EqualTo("중년 남성"));
            Assert.That(view.Current.Feature, Is.EqualTo("중년 남성"));
            Assert.That(game.Observations.Count, Is.EqualTo(observations));
            Assert.That(game.Entity("firstWitness").Label, Is.EqualTo("미공개 이름"));
            Assert.That(game.NameRecordingVoice("이름\n변조"), Is.False);
            Assert.That(game.NameRecordingVoice(new string('a', KernelRuntime.VoiceAliasLimit + 1)), Is.False);
            KernelSnapshot saved = game.Capture();
            game.NameRecordingVoice("다른 추측");
            game.Restore(saved);
            Assert.That(game.ActiveRecording, Is.Null);
            Assert.That(view.Playing, Is.False);
            view = Open(game, "copy");
            Assert.That(view.Current.Label, Is.EqualTo("범인?"));
            Assert.That(view.Lines[4].Label, Is.EqualTo("중년 남성"));
            Assert.That(game.NameRecordingVoice("피해자"), Is.True);
            view.Next();
            Assert.That(view.Current.Label, Is.EqualTo("알 수 없는 목소리"));
            Assert.That(game.NameRecordingVoice("교환원"), Is.True);
            Assert.That(view.Lines[2].Alias, Is.Empty);
            Assert.That(view.Lines[3].Alias, Is.EqualTo("교환원"));
            view = Open(game);
            Assert.That(view.Current.Label, Is.EqualTo("피해자"));
            Assert.That(game.NameRecordingVoice(""), Is.True);
            Assert.That(view.Lines[4].Label, Is.EqualTo("중년 남성"));
            game.CloseRecording();
            Assert.That(game.NameRecordingVoice("안 됨"), Is.False);
            Assert.That(Open(World()).Current.Alias, Is.Empty);
        }

        [Test]
        public void MissingOrMalformedMaterialIsRejectedAndPhotosAndTapesDoNotStack()
        {
            KernelRuntime game = World();
            var empty = new Entity("bad", "불량", game.Schemas.Require("Recording"));
            game.Register(empty);
            Assert.That(game.Execute("bad.play()").Success, Is.False);
            Assert.Throws<CommandException>(() => game.RegisterRecording("bad", Array.Empty<RecordingSegment>()));
            foreach (var segment in new[] { new RecordingSegment { seconds = double.NaN, text = "X" },
                new RecordingSegment { seconds = 0, text = "X" }, new RecordingSegment { text = "X", speakerId = "copy" },
                new RecordingSegment { text = "X", peaks = "34?" }, new RecordingSegment() })
                Assert.Throws<CommandException>(() => game.RegisterRecording("bad", new[] { segment }));
            var photo = new Entity("photo", "사진", game.Schemas.Require("Photo"));
            photo.SetValue("image", Datum.Text("test"));
            game.Register(photo);
            RecordingPlayback view = Open(game);
            Assert.That(game.Execute("photo.view()").Success, Is.True);
            Assert.That(game.ActiveRecording, Is.Null);
            Assert.That(view.Playing, Is.False);
            Assert.That(game.Execute("tape.play()").Success, Is.True);
            Assert.That(game.ActivePhoto, Is.Null);
        }
    }
}
