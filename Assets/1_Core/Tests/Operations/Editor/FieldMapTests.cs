using System.Linq;
using Codetective.Operations;
using NUnit.Framework;

namespace Codetective.Tests.Operations
{
    public sealed class FieldMapTests
    {
        private KernelRuntime world;
        private ThreadAgent First => world.Agent("thread01");
        private FieldRoomView Room(string id) => world.FieldMap().Single(r => r.Id == id);
        private static KernelRuntime Create()
        {
            KernelRuntime r = ClinicScenario.Create();
            r.CreateInstance("Place", "dock", "부두");
            r.CreateInstance("Place", "office", "사무실");
            r.CreateInstance("Place", "secret", "비밀창고", false);
            r.RegisterFieldRoom("dock", "a", new FieldLayout { entryMeters = 60 });
            r.RegisterFieldRoom("office", "a", new FieldLayout { column = 1 });
            r.RegisterFieldRoom("secret", "a", new FieldLayout { column = 2 });
            r.ConnectFieldRooms("dock", "office", 120);
            r.ConnectFieldRooms("office", "secret", 15);
            r.ValidateFieldMap();
            r.CreateInstance("Person", "worker", "직원");
            r.CreateInstance("Item", "wrench", "렌치");
            r.CreateInstance("Item", "safeBox", "금고");
            r.RegisterFieldObject("worker", new FieldPlacement { placeId = "dock", x = 20, y = 50,
                patrolMinutes = 2, alternateX = 70, alternateY = 35 });
            r.RegisterFieldObject("wrench", new FieldPlacement { placeId = "dock", form = "정상" });
            r.RegisterFieldObject("safeBox", new FieldPlacement { placeId = "office", fixedObject = true,
                form = "잠김", changeTrigger = "unlock", changedForm = "열림" });
            return r;
        }
        [SetUp] public void Setup() => world = Create();
        private void Send(string command)
        {
            ExecutionResult result = world.Execute(command);
            Assert.That(result.Success, Is.True, command + " / " + result.Message);
        }
        private void Reload()
        {
            KernelSnapshot save = world.Capture();
            world = Create();
            world.Restore(save);
        }

        [Test]
        public void APassageDoesNotRevealItsDestinationAndMovingDoesNotExecuteAnEntryAction()
        {
            Assert.That(world.FieldMap().Select(r => r.Id), Is.EquivalentTo(new[] { "dock", "office" }));
            var stub = Room("office").Exits.Single(e => e.otherId == "");
            Assert.That(stub.meters, Is.Zero);
            Assert.That(stub.side, Is.EqualTo(1));
            Assert.That(world.TravelMinutes(First.Id, "secret"), Is.Negative);
            Assert.That(Room("dock").Last, Is.Null);
            string command = CommandObjectReference.Write(First.Id) + ".move(" + CommandObjectReference.Write("office") + ")";
            var result = world.ExecuteLinkedInput(command, "스레드01.이동(사무실)");
            Assert.That(result.Success, Is.True, result.Message);
            world.Tick(2.25);
            Assert.That(First.Travelling, Is.True);
            Assert.That(Room("dock").Last, Is.Null);
            Assert.That(Room("office").Last, Is.Null);
            Reload();
            Assert.That(First.MinutesLeft, Is.EqualTo(0.75).Within(0.0001));
            world.Tick(0.75);
            Assert.That(Room("office").Live, Is.True);
            Assert.That(Room("office").Last.contacts.Single().form, Is.EqualTo("잠김"));
            Assert.That(First.State, Is.EqualTo(AgentState.Ready));
            Assert.That(First.Report.kind, Is.EqualTo(DataKind.Empty));
            world.Discover("secret");
            Assert.That(world.TravelMinutes(First.Id, "secret"), Is.EqualTo(0.25));
            Assert.That(Room("secret").Last, Is.Null);
        }

        [Test]
        public void OnlyTheLastThreadLeavingFreezesTheViewAndAnUnwatchedChangeSurvivesSave()
        {
            Send("스레드01.이동(dock)");
            Send("thread02.move(dock)");
            world.Tick(1);
            Assert.That(Room("dock").Occupants, Has.Length.EqualTo(2));
            Assert.That(Room("dock").Last.contacts.Single(c => c.person).x, Is.EqualTo(20));
            Send("thread01.move(office)");
            world.Tick(1);
            Assert.That(Room("dock").Live, Is.True);
            Assert.That(Room("dock").Last.contacts.Single(c => c.person).x, Is.EqualTo(70));
            world.Disconnect("thread02");
            world.Tick(1);
            world.SetFieldPosition("worker", "office", 21, 41);
            world.SetFieldPosition("wrench", "dock", 9, 77, "파손");
            world.Tick(2);
            Reload();
            var dock = Room("dock");
            Assert.That(dock.Live, Is.False);
            Assert.That(dock.Last.minute, Is.EqualTo(542));
            Assert.That(dock.Last.contacts.Single(c => c.person).x, Is.EqualTo(70));
            Assert.That(dock.Last.contacts.Single(c => c.id == "wrench").form, Is.EqualTo("정상"));
            Assert.That(Room("office").Last.contacts.Single(c => c.person).x, Is.EqualTo(21));
            dock.Last.contacts[0].label = "spoof";
            Assert.That(Room("dock").Last.contacts[0].label, Is.Not.EqualTo("spoof"));
            Send("thread01.move(dock)");
            world.SetTrigger("unlock", true);
            world.Tick(2);
            Assert.That(Room("dock").Last.contacts.Single().form, Is.EqualTo("파손"));
            Assert.That(Room("office").Last.contacts.Single(c => c.id == "safeBox").form, Is.EqualTo("잠김"));
            Send("thread01.move(office)");
            world.Tick(2);
            Assert.That(Room("office").Last.contacts.Single(c => c.id == "safeBox").form, Is.EqualTo("열림"));
        }

        [Test]
        public void PausingTravelAndRecallingAnAssignmentDoNotOpenRemoteSight()
        {
            Send("thread01.move(office)");
            world.Tick(1);
            world.Interrupt(First.Id, "hold");
            world.Tick(4);
            Assert.That(First.MinutesLeft, Is.EqualTo(2));
            Assert.That(Room("office").Last, Is.Null);
            world.Resume(First.Id);
            world.Tick(2);
            Assert.That(Room("office").Live, Is.True);
            Send("thread01.move(dock)");
            world.Tick(1);
            world.Recall(First.Id);
            world.Tick(4);
            Assert.That(First.Travelling, Is.False);
            Assert.That(Room("dock").Last, Is.Null);
            Assert.That(Room("office").Live, Is.True);
        }

        [Test]
        public void TravelAndWorkConsumeSeparateTimeAndCheckTheSceneAgainAtCompletion()
        {
            Send("office.look()");
            world.Tick(2.9);
            Assert.That(Room("office").Live, Is.False);
            world.Tick(0.1);
            Assert.That(Room("office").Live, Is.True);
            Assert.That(First.MinutesLeft, Is.EqualTo(1).Within(0.0001));
            world.Tick(1);
            Assert.That(First.State, Is.EqualTo(AgentState.Ready));
            Assert.That(First.Report.id, Is.EqualTo("office"));
            Assert.That(world.Execute("thread01.pickUp(safeBox)").Success, Is.False);
            Send("thread02.move(dock)");
            world.Tick(1);
            Send("thread02.pickUp(wrench)");
            world.Tick(0.25);
            world.SetFieldPosition("wrench", "office", 35, 32);
            world.Tick(0.25);
            Assert.That(world.ThreadInventory("thread02"), Is.Empty);
            Assert.That(world.Agent("thread02").State, Is.EqualTo(AgentState.Waiting));
        }

        [Test]
        public void CarryingAnItemRemovesItsMarkerAndOnlyTheHolderCanDropIt()
        {
            Assert.That(world.Execute("thread01.pickUp(wrench)").Success, Is.False);
            Send("thread01.move(dock)");
            world.Tick(1);
            Send("스레드01.줍기(wrench)");
            world.Tick(0.49);
            Assert.That(world.ThreadInventory(First.Id), Is.Empty);
            world.Tick(0.01);
            Assert.That(world.ThreadInventory(First.Id), Is.EqualTo(new[] { "wrench" }));
            Assert.That(Room("dock").Last.contacts.Any(p => p.id == "wrench"), Is.False);
            Assert.That(world.Execute("thread02.drop(wrench)").Success, Is.False);
            Assert.That(world.Execute("thread02.pickUp(wrench)").Success, Is.False);
            Send("thread01.move(office)");
            world.Tick(0.5);
            Reload();
            Assert.That(world.Execute("thread01.inventory").Value.Elements.Single().id, Is.EqualTo("wrench"));
            Assert.That(world.FieldLocation("wrench"), Does.Contain("thread01"));
            world.Tick(1.5);
            Send("스레드01.내려놓기(wrench)");
            world.Tick(0.5);
            Assert.That(world.ThreadInventory(First.Id), Is.Empty);
            Assert.That(Room("office").Last.contacts.Any(c => c.id == "wrench"), Is.True);
            Assert.That(world.FieldLocation("wrench"), Does.Contain("사무실"));
        }

        [Test]
        public void AThreadCanTravelAndCarryAParcelInOneProtocolAcrossASave()
        {
            const string source = "protocol deliver(Thread unit, Place origin, Place destination, Item parcel) { " +
                "unit.move(origin); unit.pickUp(parcel); unit.move(destination); return unit.drop(parcel); }";
            var program = world.SaveProtocol(source);
            Assert.That(program.Success, Is.True, program.Message);
            Send("thread01.run(deliver, thread01, dock, office, wrench)");
            world.Tick(2);
            Assert.That(First.Travelling, Is.True, First.Message);
            Assert.That(First.MinutesLeft, Is.EqualTo(1.5).Within(0.0001));
            Assert.That(world.ThreadInventory(First.Id), Does.Contain("wrench"));
            Assert.That(Room("dock").Last.contacts.Any(c => c.id == "wrench"), Is.False);
            Reload();
            world.Tick(2);
            Assert.That(First.State, Is.EqualTo(AgentState.Ready), First.Message);
            Assert.That(First.PlaceId, Is.EqualTo("office"));
            Assert.That(Room("office").Last.contacts.Any(c => c.id == "wrench"), Is.True);
            Assert.That(world.ThreadInventory(First.Id), Is.Empty);
        }

        [Test]
        public void HiddenObjectsAndTheirNamesStayOutOfTheMapAndSavedViews()
        {
            world.CreateInstance("Person", "witness", "증인", false);
            world.RegisterFieldObject("witness", new FieldPlacement { placeId = "dock", appearTrigger = "in" });
            Send("thread01.move(dock)");
            world.Tick(1);
            Assert.That(Room("dock").Last.contacts.Any(c => c.id == "witness"), Is.False);
            world.Discover("witness");
            Assert.That(Room("dock").Last.contacts.Any(c => c.id == "witness"), Is.False);
            world.SetTrigger("in", true);
            Assert.That(Room("dock").Last.contacts.Any(c => c.label == "증인"), Is.True);
            world.Entity("witness").SetEntityAccess(PlayerAccess.Internal);
            Assert.That(Room("dock").Last.contacts.Any(c => c.id == "witness"), Is.False);
            Assert.That(world.FieldLocation("witness"), Is.Empty);
        }

        [Test]
        public void AWorldEventUpdatesOnlyTheOccupiedRoomAndCannotTakeAnItemFromItsCarrier()
        {
            Send("thread01.move(dock)");
            world.Tick(1);
            Send("thread01.pickUp(wrench)");
            world.Tick(0.5);
            world.RegisterWorldEvent(new WorldScheduleEntry {
                id = "leave", minute = 542,
                fieldMoves = new[] { new FieldMove { objectId = "worker", placeId = "office" },
                    new FieldMove { objectId = "wrench", placeId = "office" } }
            });
            world.Tick(0.5);
            Assert.That(Room("dock").Last.contacts, Is.Empty);
            Assert.That(Room("office").Last, Is.Null);
            Assert.That(world.ThreadInventory(First.Id), Is.EqualTo(new[] { "wrench" }));
            Send("thread01.move(office)");
            world.Tick(2);
            Assert.That(Room("office").Last.contacts.Single(c => c.person).label, Is.EqualTo("직원"));
        }

        [Test]
        public void LayoutValidationRejectsOverlappingOrIsolatedRoomsAndDuplicatePassages()
        {
            Assert.Throws<CommandException>(() => world.ConnectFieldRooms("office", "dock", 30));
            world.CreateInstance("Place", "other", "다른방");
            Assert.Throws<CommandException>(() => world.RegisterFieldRoom("other", "a", new FieldLayout { column = 1 }));
            world.RegisterFieldRoom("other", "a", new FieldLayout { column = 1, row = 1 });
            Assert.Throws<CommandException>(() => world.RegisterFieldObject("wrench", new FieldPlacement { placeId = "dock" }));
            Assert.Throws<CommandException>(() => world.ValidateFieldMap());
        }
    }
}
