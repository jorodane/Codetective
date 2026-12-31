using System;
using System.Linq;
using Codetective.Gameplay;
using Codetective.Operations;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Codetective.Tests.Operations
{
    public sealed class ClinicGuestOfferTests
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
            var preview = CodeCaseConsultationGraph.Preview(visit, id => scenario.profiles.RoomProp(id)?.title ?? id);
            foreach (string flag in flags) preview.SetTrigger(flag, true);
            preview.AdvanceVisitPresentation(preview.CurrentAppointment.id, VisitPhase.Arriving);
            return preview;
        }

        [Test]
        public void BookingProfilesKeepTheirOwnSeatVoiceAndReactionsAcrossVisits()
        {
            var visits = scenario.storyVisits.Concat(scenario.clinicDays).SelectMany(day => day.plan.appointments).ToArray();
            var visitors = visits.GroupBy(v => v.profileId).ToArray();
            var manners = visitors.Select(group => scenario.profiles.Character(group.Key).manner).ToArray();
            Assert.That(visitors.Length, Is.GreaterThanOrEqualTo(10));
            Assert.That(manners.All(m => m.customSeat && m.habit != SpeakingHabit.None && m.sentencePause > 0), Is.True);
            Assert.That(manners.Select(m => m.habit).Distinct().Count(), Is.GreaterThanOrEqualTo(10));
            Assert.That(manners.Select(m => m.torso).Distinct().Count(), Is.GreaterThanOrEqualTo(10));
            foreach (var visit in visits)
            {
                Assert.That(visit.greeting, Is.Not.Empty, visit.id);
                Assert.That(visit.farewell, Is.Not.Empty, visit.id);
                Assert.That(visit.coffeeReply, Is.Not.Empty, visit.id);
                Assert.That(visit.declineReply, Is.Not.Empty, visit.id);
                Assert.That(visit.secondCupReply, Is.Not.Empty, visit.id);
                Assert.That(visit.repeatDeclineReply, Is.Not.Empty, visit.id);
            }
        }

        [Test]
        public void RepeatOffersKeepTheAuthoredVoiceThroughGraphAndRuntime()
        {
            var source = Visit("theatreSteps").Copy();
            var game = Begin(source);
            string line = game.CurrentConsultation.sentence;
            Assert.That(game.OfferToGuest("desk.paper").Reply, Is.EqualTo(source.declineReply));
            Assert.That(game.OfferToGuest("desk.paper").Reply, Is.EqualTo(source.repeatDeclineReply));
            Assert.That(game.OfferToGuest(KernelRuntime.GuestCoffeeId).Reply, Is.EqualTo(source.coffeeReply));
            var second = game.OfferToGuest(KernelRuntime.GuestCoffeeId);
            Assert.That(second.Accepted, Is.False);
            Assert.That(second.Reply, Is.EqualTo(source.secondCupReply));
            Assert.That(game.CurrentConsultation.sentence, Is.EqualTo(line));
        }

        [Test]
        public void EachChapterHasPhysicalSuppliesIndependentOfCaseEvidence()
        {
            var supplies = scenario.profiles.supplies;
            var game = scenario.CreateRuntime();
            Assert.That(supplies.Select(k => k.caseNumber).Distinct(), Is.SupersetOf(Enumerable.Range(1, 5)));
            foreach (var item in supplies)
            {
                Assert.That(item.description, Is.Not.Empty);
                Assert.That(game.Entity(item.id), Is.Null);
                Assert.That(game.IsInClinic(item.id), Is.False);
                Assert.That(game.ClinicItemIds(), Does.Contain(item.id));
                Assert.Throws<CommandException>(() => game.HandItemToThread(item.id, "thread01"));
            }
        }

        [TestCase("morning", "pocketBook", 1)]
        [TestCase("maeTold", "cardSleeve", 2)]
        [TestCase("maeWait", "cardSleeve", 2)]
        [TestCase("returnRequest", "stretchLaces", 3)]
        [TestCase("earlyFamily", "handWarmer", 4)]
        [TestCase("lateFamily", "handWarmer", 4)]
        [TestCase("newShift", "lunchBox", 5)]
        [TestCase("shortShift", "lunchBox", 5)]
        [TestCase("missingShift", "lunchBox", 5)]
        public void CanOfferOnDifferentLinesOrSkipWithoutChoosingAnAnswer(string visit, string item, int chapter)
        {
            var source = Visit(visit);
            Assert.That(scenario.profiles.RoomProp(item).caseNumber, Is.EqualTo(chapter));
            foreach (int moment in new[] { -1, 0, 1 })
            {
                var game = Begin(source);
                var facts = game.Facts.ToArray();
                var evidence = game.Evidence.Select(e => e.Id).ToArray();
                int n = 0;
                while (game.CurrentConsultation is ConsultationLine line)
                {
                    Assert.That(game.CanOfferToGuest, Is.True);
                    if (n++ == moment)
                    {
                        var result = game.OfferToGuest(item);
                        Assert.That(result.Accepted, Is.True);
                        Assert.That(result.Reply, Is.EqualTo(source.wishes.Single().reply));
                        Assert.That(game.OfferToGuest(item).Accepted, Is.False);
                        Assert.That(game.CurrentConsultation.sentence, Is.EqualTo(line.sentence));
                    }
                    if (line.ResponseCount == 0) game.Reply();
                    else game.ReplyToConsultationChoice(0);
                }
                Assert.That(game.CanOfferToGuest, Is.False);
                Assert.That(game.CurrentAppointment.outcome, Is.EqualTo(VisitOutcome.Completed));
                Assert.That(game.SupplyAvailable(item), Is.EqualTo(moment < 0));
                Assert.That(game.Evidence.Select(e => e.Id), Is.EquivalentTo(evidence));
                Assert.That(game.Facts, Is.EquivalentTo(facts));
                string id = game.CurrentAppointment.id;
                game.AdvanceVisitPresentation(id, VisitPhase.Closing);
                game.AdvanceVisitPresentation(id, VisitPhase.Departing);
                foreach (var flag in source.onCompleted.triggers)
                    Assert.That(game.GetTrigger(flag.id), Is.EqualTo(flag.value));
            }
        }

        [Test]
        public void CoffeeAndSuppliesSurviveSavingMidSentenceAndDeclinesLeaveStorageAlone()
        {
            var game = scenario.CreateRuntime();
            EntityAssetTests.FinishTutorialAndReceiveFirstMission(game);
            game.ReadMail("government-first-mission");
            game.AcceptMail("government-first-mission");
            game.MarkDayIntroSeen();
            game.WaitForNextAppointment();
            string id = game.CurrentAppointment.id;
            Assert.Throws<CommandException>(() => game.OfferToGuest("pocketBook"));
            game.AdvanceVisitPresentation(id, VisitPhase.Arriving);
            int revision = game.ParcelRevision;
            string sentence = game.CurrentConsultation.sentence;
            foreach (string item in new[] { "lunchBox", "pocketBook" })
                game.SetItemStorage(new StoredItemState { itemId = KernelRuntime.ParcelStorageId(item), containerId = "drawer", hasPosition = true, drawerSlot = 6 });
            var declined = game.OfferToGuest("lunchBox");
            Assert.That(declined.Accepted, Is.False);
            Assert.That(game.OfferToGuest("lunchBox").Reply, Is.Not.EqualTo(declined.Reply));
            Assert.That(game.OfferToGuest(KernelRuntime.GuestCoffeeId).Accepted, Is.True);
            Assert.That(game.OfferToGuest("pocketBook").Accepted, Is.True);
            Assert.That(game.ParcelRevision, Is.GreaterThan(revision));
            var restored = scenario.CreateRuntime();
            restored.Restore(JsonUtility.FromJson<KernelSnapshot>(JsonUtility.ToJson(game.Capture())));
            Assert.That(restored.CurrentConsultation.sentence, Is.EqualTo(sentence));
            Assert.That(restored.GuestCup, Is.EqualTo(KernelRuntime.GuestCoffeeId));
            Assert.That(restored.OfferToGuest(KernelRuntime.GuestCoffeeId).Accepted, Is.False);
            Assert.That(restored.ClinicItemIds(), Does.Not.Contain("pocketBook").And.Contain("lunchBox"));
            Assert.That(restored.StoredItems.Single(i => i.itemId == KernelRuntime.ParcelStorageId("lunchBox")).drawerSlot, Is.EqualTo(6));
            Assert.That(restored.StoredItems.Any(i => i.itemId == KernelRuntime.ParcelStorageId("pocketBook")), Is.False);
            while (restored.CurrentConsultation != null) restored.Reply();
            restored.AdvanceVisitPresentation(id, VisitPhase.Closing);
            restored.AdvanceVisitPresentation(id, VisitPhase.Departing);
            Assert.That(restored.AppointmentJournalText(1, id), Does.Contain("주머니 수첩").And.Contain("커피"));
        }

        [Test]
        public void NightShiftConversationAndAuthoredReactionsSurviveTheEditorRoundTrip()
        {
            var early = Begin(Visit("nightwork"));
            early.ReplyToConsultationChoice(1);
            Assert.That(early.GetTrigger("june.potato"), Is.True);
            var later = Begin(Visit("shortShift"), "june.potato");
            string sentence = later.CurrentConsultation.sentence;
            Assert.That(sentence, Does.Contain("그때 얘기한 감자"));
            Assert.That(later.OfferToGuest("desk.paper").Reply, Is.EqualTo(Visit("shortShift").declineReply));
            Assert.That(later.OfferToGuest(KernelRuntime.GuestCoffeeId).Reply, Is.EqualTo(Visit("shortShift").coffeeReply));
            later.SetTrigger("june.potato", false);
            var restored = Begin(Visit("shortShift"));
            restored.Restore(JsonUtility.FromJson<KernelSnapshot>(JsonUtility.ToJson(later.Capture())));
            Assert.That(restored.CurrentConsultation.sentence, Is.EqualTo(sentence));
            Assert.That(restored.GuestCup, Is.EqualTo(KernelRuntime.GuestCoffeeId));
        }

        [Test]
        public void OnlyTheSameVisitorRecallsTheLaces()
        {
            var nora = Begin(Visit("returnVisit"), KernelRuntime.SupplyGivenTrigger("stretchLaces"));
            nora.ReplyToConsultationChoice(0);
            nora.Reply();
            Assert.That(nora.CurrentConsultation.sentence, Does.Contain("두 정거장"));
            var son = Begin(Visit("lateFamily"), KernelRuntime.SupplyGivenTrigger("stretchLaces"));
            son.ReplyToConsultationChoice(0);
            Assert.That(son.CurrentConsultation.sentence, Does.Contain("뜨개질"));
        }
    }
}
