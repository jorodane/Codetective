using System.Linq;
using Codetective.Operations;
using NUnit.Framework;

namespace Codetective.Tests.Operations
{
    public sealed class ClinicTransferTests
    {
        private static KernelRuntime Create()
        {
            var world = ClinicScenario.Create();
            world.CreateInstance("Place", "dock", "부두");
            world.RegisterFieldRoom("dock", "field", new FieldLayout { entryMeters = 90 });
            world.CreateInstance("Tool", "tag", "검표기", false);
            world.CreateInstance("Item", "key", "열쇠");
            world.RegisterFieldObject("key", new FieldPlacement { placeId = "dock" });
            world.RegisterClinicDay(new ClinicDayPlan { appointments = new[] { new PatientAppointment
            {
                id = "holder", profileId = "Lee", patientName = "이 기사", entryLineId = "ask",
                dialogue = new[]
                {
                    new ConsultationLine { id = "ask", sentence = "맡아 주실래요?", responses = new[] { "네.", "아뇨." },
                        nextLineId = "returnTag", responseRoutes = new[]
                        {
                            new ConsultationResponseRoute { exchange = ConsultationExchange.FromGuest, itemId = "tag", remember = "agreed" },
                            new ConsultationResponseRoute { endConsultation = true }
                        } },
                    new ConsultationLine { id = "returnTag", sentence = "다시 주실래요?", responses = new[] { "여기요.", "잠시만요." },
                        responseRoutes = new[] { new ConsultationResponseRoute { exchange = ConsultationExchange.ToGuest,
                            itemId = "tag", remember = "returned" }, new ConsultationResponseRoute() } }
                }
            } } });
            return world;
        }

        private static KernelRuntime Start()
        {
            var w = Create();
            w.Tick(0.1);
            w.AdvanceVisitPresentation(w.CurrentAppointment.id, VisitPhase.Arriving);
            return w;
        }

        private static void Run(KernelRuntime w, string command)
        {
            var result = w.Execute(command);
            Assert.That(result.Success, Is.True, command + " / " + result.Message);
        }

        private static KernelRuntime Reload(KernelRuntime w)
        {
            var saved = w.Capture();
            var copy = Create();
            copy.Restore(saved);
            return copy;
        }

        [Test]
        public void OffersNeverSpendAChoiceOrMoveAnItemUntilTheMatchingHandoff()
        {
            var game = Start();
            Assert.That(game.OfferToGuest("tag").Accepted, Is.False);
            Assert.That(game.GetTrigger("agreed"), Is.False);
            game.ReplyToConsultationChoice(0);
            game.SetItemStorage(KernelRuntime.ParcelStorageId("tag"), "drawer");
            Assert.That(game.OfferToGuest("key").Accepted, Is.False);
            Assert.That(game.OfferToGuest(KernelRuntime.GuestCoffeeId).Accepted, Is.True);
            Assert.That(game.IsInClinic("tag"), Is.True);
            Assert.That(game.GetTrigger("returned"), Is.False);
            Assert.That(game.StoredItems.Single().containerId, Is.EqualTo("drawer"));
            Assert.That(game.OfferToGuest("tag").Accepted, Is.True);
            Assert.That(game.StoredItems, Is.Empty);
            Assert.That(game.IsInClinic("tag"), Is.False);
            Assert.That(game.GetTrigger("returned"), Is.True);
            Assert.That(game.CurrentAppointment.outcome, Is.EqualTo(VisitOutcome.Completed));
            Assert.Throws<CommandException>(() => game.OfferToGuest("tag"));
        }

        [Test]
        public void GivingTheDeliveredCupLeavesTheOtherCupAndTheCurrentQuestionAlone()
        {
            var game = Start();
            Assert.Throws<CommandException>(() => game.OfferToGuest(KernelRuntime.KernelCoffeeId));
            game.RequestCoffee();
            game.CompleteCoffee(game.Threads.Single(t => t.SceneAction == "coffee").Id);
            game.SetItemStorage(KernelRuntime.KernelCoffeeId, "drawer");
            game.SetItemStorage(KernelRuntime.GuestCoffeeId, "desk.top");
            game.Tick(0.2);
            double before = game.ResponseMinutes;
            Assert.That(game.OfferToGuest(KernelRuntime.KernelCoffeeId).Accepted, Is.True);
            Assert.That(game.ResponseMinutes, Is.EqualTo(before));
            Assert.That(game.CurrentConsultation.id, Is.EqualTo("ask"));
            game = Reload(game);
            Assert.That(game.GuestCup, Is.EqualTo(KernelRuntime.KernelCoffeeId));
            Assert.That(game.CoffeeReceived, Is.False);
            Assert.That(game.Facts, Does.Contain("coffee_received"));
            Assert.That(game.OfferToGuest(KernelRuntime.GuestCoffeeId).Accepted, Is.False);
            Assert.That(game.StoredItems.Single().itemId, Is.EqualTo(KernelRuntime.GuestCoffeeId));
        }

        [Test]
        public void InvalidOrUnregisteredWishesCannotConsumeAnything()
        {
            var supply = new GuestWish { itemId = "book", reply = "고마워요." };
            Assert.Throws<CommandException>(() => GuestWish.Validate(new[] { supply, supply }));
            Assert.Throws<CommandException>(() => GuestWish.Validate(new[] { new GuestWish { itemId = "book" } }));
            var game = ClinicScenario.Create();
            game.RegisterClinicDay(new ClinicDayPlan { appointments = new[] { new PatientAppointment
            {
                id = "first", wishes = new[] { supply }, dialogue = new[] { new ConsultationLine { sentence = "인사" } }
            } } });
            Assert.Throws<CommandException>(() => game.ValidateConsultationItems());
            game.RegisterClinicSupply("book", "수첩");
            Assert.DoesNotThrow(() => game.ValidateConsultationItems());
        }

        [Test]
        public void ActualCarrierReturnsFromFieldAndCurtainCommitIsIdempotentAcrossReloads()
        {
            var w = Start();
            Assert.Throws<CommandException>(() => w.RequestItem("key"));
            Run(w, "thread02.move(dock)");
            w.Tick(1.5);
            Run(w, "thread02.pickUp(key)");
            w.Tick(0.5);
            Run(w, "hq.requestItem(key)");
            Assert.That(w.Agent("thread02").MinutesLeft, Is.EqualTo(2));
            Assert.That(w.FieldMap().Single().Live, Is.False);
            Assert.Throws<CommandException>(() => w.RequestCoffee());
            Assert.Throws<CommandException>(() => w.Recall("thread02"));
            Assert.That(w.Execute("thread02.drop(key)").Success, Is.False);
            w.Tick(1);
            w = Reload(w);
            int scenes = 0;
            w.SceneActionRequested += (id, action) => { Assert.That(id, Is.EqualTo("thread02")); scenes++; };
            w.RetrySceneActions();
            Assert.That(scenes, Is.Zero);
            w.Tick(1);
            Assert.That(scenes, Is.EqualTo(1));
            Assert.That(w.ThreadInventory("thread02"), Does.Contain("key"));
            Assert.That(w.ClinicItemIds(), Is.Empty);
            w = Reload(w);
            w.SceneActionRequested += (id, action) => { Assert.That(action, Is.EqualTo(KernelRuntime.ParcelDelivery)); scenes++; };
            w.RetrySceneActions();
            Assert.That(scenes, Is.EqualTo(2));
            w.CompleteParcel("thread01", "key");
            w.CompleteParcel("thread02", "tag");
            Assert.That(w.ClinicItemIds(), Is.Empty);
            w.CompleteParcel("thread02", "key");
            w.CompleteParcel("thread02", "key");
            Assert.That(w.ThreadInventory("thread02"), Is.Empty);
            Assert.That(w.ClinicItemIds(), Is.EqualTo(new[] { "key" }));
            Assert.That(w.Agent("thread02").PlaceId, Is.Empty);
            Assert.That(w.Agent("thread02").State, Is.EqualTo(AgentState.Ready));
            Assert.That(w.CoffeeReceived, Is.False);
            Assert.That(w.FieldLocation("key"), Is.Empty);
            Assert.That(w.Agent("thread02").Report.kind, Is.EqualTo(DataKind.Text));
            Assert.That(w.IsDiscovered("key"), Is.True);
            Assert.That(w.Complete("hq.requestItem(").Select(c => c.Replacement), Has.None.Contains("key"));
            Assert.That(w.Execute("key.look()").Success, Is.False);
        }

        [Test]
        public void GuestLoanSurvivesAliasingFieldWorkAndReturnWithoutCopying()
        {
            var w = Start();
            Assert.That(w.IsDiscovered("tag"), Is.False);
            w.ReplyToConsultationChoice(0);
            Assert.That(w.IsDiscovered("tag"), Is.False);
            Assert.That(w.GetTrigger("agreed"), Is.True);
            Assert.That(w.IsInClinic("tag"), Is.True);
            w.SetItemStorage(KernelRuntime.ParcelStorageId("tag"), "drawer");
            w = Reload(w);
            Assert.That(w.StoredItems.Single().containerId, Is.EqualTo("drawer"));
            Assert.That(w.IsDiscovered("tag"), Is.False);
            Assert.Throws<CommandException>(() => w.ReplyToConsultationChoice(0));
            Assert.Throws<CommandException>(() => w.ReplyToConsultationChoice(0, "key"));
            Assert.That(w.StoredItems.Single().containerId, Is.EqualTo("drawer"));
            w.HandItemToThread("tag", "thread01");
            Assert.That(w.StoredItems, Is.Empty);
            Assert.That(w.IsDiscovered("tag"), Is.False);
            Assert.That(w.ConsultationChoiceDenial(0), Is.Not.Null);
            Assert.Throws<CommandException>(() => w.ReplyToConsultationChoice(0));
            Assert.That(w.GetTrigger("returned"), Is.False);
            Assert.That(w.CurrentAppointment.cursor, Is.EqualTo(1));
            w = Reload(w);
            w.Tick(0.5);
            Assert.That(w.ThreadInventory("thread01"), Is.EqualTo(new[] { "tag" }));
            Assert.That(w.IsDiscovered("tag"), Is.True);
            w.Language = CommandLocale.Korean;
            Run(w, "도구별칭 = " + CommandObjectReference.Write("tag"));
            Assert.That(w.StoredItems, Is.Empty);
            Assert.That(w.ClinicItemIds(), Is.Empty);
            w.MoveThread("thread01", "dock");
            w.Tick(1.5);
            w.Language = CommandLocale.Korean;
            Run(w, "스레드01.내려놓기(도구별칭)");
            w.Tick(0.5);
            Assert.That(w.FieldMap().Single().Last.contacts.Any(c => c.id == "tag"), Is.True);
            Run(w, "스레드01.줍기(도구별칭)");
            w.Tick(0.5);
            Run(w, "지휘소.물건요청(도구별칭)");
            w.Tick(2);
            Assert.That(w.ConsultationChoiceDenial(0, "tag"), Is.Null);
            w.ReplyToConsultationChoice(0, "tag");
            w = Reload(w);
            Assert.That(w.GetTrigger("returned"), Is.True);
            Assert.That(w.ClinicItemIds(), Is.Empty);
            Assert.That(w.FieldLocation("tag"), Is.Empty);
            Assert.That(w.Data["도구별칭"].value.id, Is.EqualTo("tag"));
            Assert.That(w.CurrentAppointment.replies.Last(), Does.Contain("전달"));
            Assert.Throws<CommandException>(() => w.HandItemToThread("tag", "thread02"));
            Assert.That(w.Execute("도구별칭.살펴보기()").Success, Is.False);
        }

        [Test]
        public void TerminalOnlyOffersItemsCarriedByReadyThreads()
        {
            var w = Start();
            w.ReplyToConsultationChoice(0);
            Run(w, "thread03.move(dock)");
            string[] Hints(string prefix) => w.Complete(prefix).Select(option => option.Replacement).ToArray();
            Assert.That(Hints("hq."), Has.None.Contains("sendItem"));
            Assert.That(Hints("hq."), Has.None.Contains("inventory"));
            Assert.That(w.Execute("hq.inventory").Success, Is.False);
            w.Language = CommandLocale.Korean;
            Assert.That(w.Execute("지휘소.보관품").Success, Is.False);
            Assert.That(w.Execute("지휘소.물건전달(검표기, 스레드01)").Success, Is.False);
            w.Language = CommandLocale.English;
            Assert.That(w.Execute("hq.sendItem(tag, thread01)").Success, Is.False);
            Assert.That(w.ThreadHandoffDenial(w.Agent("thread03")), Is.Not.Null);
            Assert.Throws<CommandException>(() => w.HandItemToThread("tag", "thread03"));
            w.HandItemToThread("tag", "thread01");
            Assert.Throws<CommandException>(() => w.HandItemToThread("tag", "thread02"));
            w.Tick(0.5);
            Assert.That(Hints("hq.requestItem("), Is.EqualTo(new[] { "hq.requestItem(tag" }));
            Assert.That(w.Execute("thread01.drop(tag)").Success, Is.False);
            Assert.That(w.Agent("thread01").State, Is.EqualTo(AgentState.Ready));
            Assert.Throws<CommandException>(() => w.ReceiveNewItem("tag"));
        }

        [Test]
        public void InterruptedPickupReleasesReservationAndInvalidSavedOwnerIsRejected()
        {
            var w = Start();
            w.ReplyToConsultationChoice(0);
            w.HandItemToThread("tag", "thread02");
            var bad = w.Capture();
            bad.agents.Single(a => a.id == "thread02").transferItemId = "key";
            Assert.Throws<CommandException>(() => Create().Restore(bad));
            w.Disconnect("thread02");
            w.CompleteParcel("thread02", "tag");
            Assert.That(w.IsInClinic("tag"), Is.True);
            Assert.That(w.ConsultationChoiceDenial(0, "tag"), Is.Null);
            Assert.That(w.Agent("thread02").State, Is.EqualTo(AgentState.Disconnected));
            w.ReplyToConsultationChoice(0, "tag");
            Assert.That(w.GetTrigger("returned"), Is.True);
        }

        [Test]
        public void OnlyThePreviousRecipientCanBringTheSameItemBack()
        {
            var w = Start();
            w.ReplyToConsultationChoice(0);
            w.ReplyToConsultationChoice(0, "tag");
            w = Reload(w);
            foreach (var profile in new[] { "Park", "Lee" })
            {
                var old = w.CurrentAppointment;
                w.AdvanceVisitPresentation(old.id, VisitPhase.Closing);
                w.AdvanceVisitPresentation(old.id, VisitPhase.Departing);
                w.RegisterWalkIn(new PatientAppointment { id = "again" + profile, profileId = profile,
                    dialogue = new[] { new ConsultationLine { sentence = "가져왔어요.", responses = new[] { "주세요.", "다음에요." },
                        responseRoutes = new[] { new ConsultationResponseRoute { exchange = ConsultationExchange.FromGuest, itemId = "tag" },
                            new ConsultationResponseRoute() } } } });
                w.Tick(0.1);
                w.AdvanceVisitPresentation(w.CurrentAppointment.id, VisitPhase.Arriving);
                if (profile == "Park")
                {
                    Assert.Throws<CommandException>(() => w.ReplyToConsultationChoice(0));
                    w.ReplyToConsultationChoice(1);
                }
                else w.ReplyToConsultationChoice(0);
            }
            Assert.That(w.ClinicItemIds(), Is.EqualTo(new[] { "tag" }));
            Assert.That(w.Capture().fieldObjects.Count(item => item.objectId == "tag"), Is.EqualTo(1));
        }

        [Test]
        public void DecliningOrTimingOutDoesNotGrantAnything()
        {
            var w = Start();
            w.ReplyToConsultationChoice(1);
            Assert.That(w.IsDiscovered("tag"), Is.False);
            Assert.That(w.ClinicItemIds(), Is.Empty);
            Assert.That(w.GetTrigger("agreed"), Is.False);
            w = Start();
            w.Tick(60);
            Assert.That(w.ClinicItemIds(), Is.Empty);
            Assert.That(w.GetTrigger("agreed"), Is.False);
        }
    }
}
