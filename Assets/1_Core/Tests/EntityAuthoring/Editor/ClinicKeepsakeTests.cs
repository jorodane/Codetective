using System;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Codetective.Tests.Operations
{
    public sealed class ClinicKeepsakeTests
    {
        private KernelScenarioDefinition scenario;

        [SetUp]
        public void SetUp() => scenario = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");

        private PatientAppointment Visit(string id) => scenario.storyVisits.SelectMany(plan => plan.plan.appointments)
            .Concat(scenario.clinicDays.Where(plan => plan.plan.day == 1).SelectMany(plan => plan.plan.appointments))
            .Single(a => a.id == id);

        private KernelRuntime Begin(PatientAppointment source, params string[] flags)
        {
            var draft = CodeCaseConsultationGraph.CreateDraft(new[] { source }, "상담");
            var visit = CodeCaseConsultationGraph.BuildAppointments(draft, new[] { source }).Single();
            var preview = CodeCaseConsultationGraph.Preview(visit, id => scenario.profiles.Keepsake(id)?.title ?? id);
            foreach (string flag in flags) preview.SetTrigger(flag, true);
            preview.AdvanceVisitPresentation(preview.CurrentAppointment.id, VisitPhase.Arriving);
            return preview;
        }

        [Test]
        public void EachCaseHasItsOwnPersonalEffectOutsideTheInvestigation()
        {
            var gifts = scenario.profiles.keepsakes;
            var runtime = scenario.CreateRuntime();
            Assert.That(gifts.Select(k => k.caseNumber).Distinct(), Is.SupersetOf(Enumerable.Range(1, 5)));
            var offered = runtime.Consultation.SelectMany(l => l.responseRoutes)
                .Where(r => r.exchange == ConsultationExchange.Keepsake).Select(r => r.itemId).Distinct();
            Assert.That(offered, Is.EquivalentTo(gifts.Select(k => k.id)));
            foreach (var gift in gifts)
            {
                Assert.That(gift.description, Is.Not.Empty);
                Assert.That(runtime.Entity(gift.id), Is.Null);
                Assert.That(runtime.HasKeepsake(gift.id), Is.False);
                Assert.That(scenario.profiles.Find(gift.id), Is.Null);
            }
        }

        [TestCase("morning", "paperBoat", 1)]
        [TestCase("maeTold", "redMitten", 2)]
        [TestCase("maeWait", "redMitten", 2)]
        [TestCase("returnRequest", "cinemaPair", 3)]
        [TestCase("earlyFamily", "coaster", 4)]
        [TestCase("lateFamily", "coaster", 4)]
        [TestCase("newShift", "potatoRecipe", 5)]
        [TestCase("shortShift", "potatoRecipe", 5)]
        [TestCase("missingShift", "potatoRecipe", 5)]
        public void EachBranchCanKeepOrDeclineWithoutChangingTheCase(string visit, string gift, int chapter)
        {
            Assert.That(scenario.profiles.Keepsake(gift).caseNumber, Is.EqualTo(chapter));
            foreach (var accept in new[] { true, false })
            {
                var game = Begin(Visit(visit));
                var facts = game.Facts.ToArray();
                var evidence = game.Evidence.Select(e => e.Id).ToArray();
                bool offered = false;
                while (game.CurrentConsultation is ConsultationLine line)
                {
                    if (line.ResponseCount == 0) { game.Reply(); continue; }
                    int offer = Array.FindIndex(line.responseRoutes, r => r.exchange == ConsultationExchange.Keepsake);
                    if (offer >= 0)
                    {
                        offered = true;
                        Assert.That(line.responseRoutes[offer].itemId, Is.EqualTo(gift));
                        Assert.That(game.ConsultationChoiceCaption(offer), Is.EqualTo(line.responses[offer]));
                    }
                    game.ReplyToConsultationChoice(accept && offer >= 0 ? offer : 0);
                }
                Assert.That(offered, Is.True);
                Assert.That(game.CurrentAppointment.outcome, Is.EqualTo(VisitOutcome.Completed));
                Assert.That(game.HasKeepsake(gift), Is.EqualTo(accept));
                Assert.That(game.ClinicItemIds(), Is.EquivalentTo(accept ? new[] { gift } : Array.Empty<string>()));
                Assert.That(game.IsInClinic(gift), Is.False);
                Assert.Throws<CommandException>(() => game.HandItemToThread(gift, "thread01"));
                Assert.That(game.Entity(gift), Is.Null);
                Assert.That(game.Evidence.Select(e => e.Id), Is.EquivalentTo(evidence));
                Assert.That(game.Facts, Is.EquivalentTo(facts));
                string id = game.CurrentAppointment.id;
                game.AdvanceVisitPresentation(id, VisitPhase.Closing);
                game.AdvanceVisitPresentation(id, VisitPhase.Departing);
                foreach (var flag in Visit(visit).onCompleted.triggers)
                    Assert.That(game.GetTrigger(flag.id), Is.EqualTo(flag.value));
            }
        }

        [Test]
        public void AReceivedBoatAndTheGuestsReplySurviveSavingWhileStillTalking()
        {
            var game = scenario.CreateRuntime();
            EntityAssetTests.FinishTutorialAndReceiveFirstMission(game);
            game.ReadMail("government-first-mission");
            game.AcceptMail("government-first-mission");
            game.MarkDayIntroSeen();
            game.WaitForNextAppointment();
            string id = game.CurrentAppointment.id;
            game.AdvanceVisitPresentation(id, VisitPhase.Arriving);
            int revision = game.ParcelRevision;
            game.ReplyToConsultationChoice(1);
            Assert.That(game.ParcelRevision, Is.GreaterThan(revision));
            string sentence = game.CurrentConsultation.sentence;
            Assert.That(sentence, Does.Contain("오늘은 여기까지"));
            string prop = KernelRuntime.ParcelStorageId("paperBoat");
            game.SetItemStorage(new StoredItemState { itemId = prop, containerId = "drawer", hasPosition = true, drawerSlot = 6 });
            var restored = scenario.CreateRuntime();
            restored.Restore(JsonUtility.FromJson<KernelSnapshot>(JsonUtility.ToJson(game.Capture())));
            Assert.That(restored.CurrentConsultation.sentence, Is.EqualTo(sentence));
            Assert.That(restored.ClinicItemIds().Count(item => item == "paperBoat"), Is.EqualTo(1));
            Assert.That(restored.StoredItems.Single(i => i.itemId == prop).drawerSlot, Is.EqualTo(6));
            restored.Reply();
            restored.AdvanceVisitPresentation(id, VisitPhase.Closing);
            restored.AdvanceVisitPresentation(id, VisitPhase.Departing);
            Assert.That(restored.AppointmentJournalText(1, id), Does.Contain(sentence).And.Contain("짐표로 접은 종이배"));
        }

        [Test]
        public void OldChoicesAreRememberedOnlyWhenTheGuestSpeaks()
        {
            var june = Begin(Visit("nightwork"));
            june.ReplyToConsultationChoice(1);
            Assert.That(june.GetTrigger("june.potato"), Is.True);
            var closing = Begin(Visit("missingShift"), "june.potato");
            closing.ReplyToConsultationChoice(1);
            string heard = closing.CurrentConsultation.sentence;
            Assert.That(heard, Does.Contain("그때 얘기한 감자"));
            closing.SetTrigger("june.potato", false);
            var next = Begin(Visit("missingShift"));
            next.Restore(JsonUtility.FromJson<KernelSnapshot>(JsonUtility.ToJson(closing.Capture())));
            Assert.That(next.CurrentConsultation.sentence, Is.EqualTo(heard));
            next.ReplyToConsultationChoice(1);
            Assert.That(next.CurrentConsultation.sentence, Does.Contain("연필"));
            var son = Begin(Visit("lateFamily"), KernelRuntime.KeepsakeTrigger("cinemaPair"));
            son.ReplyToConsultationChoice(0);
            Assert.That(son.CurrentConsultation.sentence, Does.Contain("두 자리"));
            var original = Begin(Visit("lateFamily"));
            original.ReplyToConsultationChoice(0);
            Assert.That(original.CurrentConsultation.sentence, Does.Contain("뜨개질"));
        }

        [Test]
        public void TimeoutsAndRepeatedVisitsCannotGrantExtraCopies()
        {
            var source = Visit("morning");
            var missed = Begin(source);
            missed.Tick(60);
            Assert.That(missed.ClinicItemIds(), Is.Empty);
            var already = Begin(source, KernelRuntime.KeepsakeTrigger("paperBoat"));
            Assert.That(already.ConsultationChoiceDenial(1), Is.Not.Null);
            Assert.Throws<CommandException>(() => already.ReplyToConsultationChoice(1));
            already.ReplyToConsultationChoice(0);
            Assert.That(already.ClinicItemIds(), Is.EqualTo(new[] { "paperBoat" }));
        }
    }
}
