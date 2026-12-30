#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Codetective.Gameplay;
using Codetective.Interaction;
using Codetective.Operations;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Codetective.Terminal.Tests.UI
{
    public sealed class ClinicItemPresentationTests
    {
        // Scene components live in Assembly-CSharp, outside the test assembly's references.
        private static Type SceneType(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("Codetective.Gameplay." + name)).First(t => t != null);
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private Component controller, view;
        private GameObject root;
        private KernelRuntime world;
        private ItemCarryController carry;
        private ItemPlacementSurface desk, drawer;
        private SlidingDrawer door;
        private HoldableItem Pass => carry.RegisteredItem(KernelRuntime.ParcelStorageId("nightPass"));
        private void Call(string method) => controller.GetType().GetMethod(method, Instance).Invoke(controller, null);
        private void Set(string name, object value) => controller.GetType().GetField(name, Instance).SetValue(controller, value);
        private Transform Child(string name)
        {
            Transform t = new GameObject(name).transform;
            t.SetParent(root.transform, false);
            return t;
        }

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("Item delivery");
            root.transform.position = Vector3.up * 50;
            var host = Child("Game").gameObject;
            host.SetActive(false);
            controller = host.AddComponent(SceneType("KernelGameController"));
            world = ClinicScenario.Create();
            world.CreateInstance("Item", "nightPass", "야간조 통근증", false);
            carry = root.AddComponent<ItemCarryController>();
            carry.Initialize(Child("Hand"));
            controller.GetType().GetProperty("Runtime").SetValue(controller, world);
            controller.GetType().GetProperty("Carry").SetValue(controller, carry);
            Set("scenario", AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset"));
            desk = Child("Desktop").gameObject.AddComponent<ItemPlacementSurface>();
            desk.Initialize("desk.top", null, new Bounds(Vector3.zero, new Vector3(1, 0.1f, 0.6f)));
            Set("desktopPlacement", desk);
            var anchor = Child("Coffee");
            anchor.localPosition = Vector3.right * 0.2f;
            Set("coffeeAnchor", anchor);
            door = Child("Drawer").gameObject.AddComponent<SlidingDrawer>();
            door.transform.localPosition = Vector3.down;
            door.Initialize(world, "drawer");
            door.SetInteractionEnabled(true);
            drawer = door.gameObject.AddComponent<ItemPlacementSurface>();
            drawer.Initialize("drawer", door, new Bounds(Vector3.zero, new Vector3(0.4f, 0.1f, 0.4f)));
            var surfaces = (List<ItemPlacementSurface>)controller.GetType().GetField("storageSurfaces", Instance).GetValue(controller);
            surfaces.Add(drawer);
            surfaces.Add(desk);
            var parent = Child("Overlay");
            view = (Component)SceneType("ItemInspectionView").GetMethod("Create", BindingFlags.Static | BindingFlags.Public)
                .Invoke(null, new object[] { parent, Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"), controller });
        }

        [TearDown]
        public void TearDown()
        {
            if (Pass != null) Object.DestroyImmediate(Pass.gameObject);
            Object.DestroyImmediate(root);
        }

        private void Click(string part)
        {
            Button button = root.GetComponentsInChildren<Button>().Single(b => b.GetComponentInChildren<Text>().text.Contains(part));
            Assert.That(button.interactable, Is.True);
            button.onClick.Invoke();
        }

        private void Inspect()
        {
            Assert.That(carry.TryPickup(Pass), Is.True);
            view.GetType().GetMethod("Show", Instance).Invoke(view, new object[] { Pass });
            Click("건네기");
        }

        [TestCase("pocketBook")]
        [TestCase("cardSleeve")]
        [TestCase("stretchLaces")]
        [TestCase("handWarmer")]
        [TestCase("lunchBox")]
        public void SuppliesStartInADrawerAndCanBeExaminedButNotSentToTheField(string id)
        {
            var scenario = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");
            var gift = scenario.profiles.RoomProp(id);
            world.RegisterClinicSupply(id, gift.title);
            Call("SyncClinicItems");
            var item = carry.RegisteredItem(KernelRuntime.ParcelStorageId(id));
            Assert.That(item, Is.Not.Null);
            try
            {
                Assert.That(item.Storage, Is.SameAs(drawer));
                Assert.That(carry.TryPickup(item), Is.False);
                world.SetDrawerOpen("drawer", true);
                door.Initialize(world, "drawer");
                Assert.That(item.Description, Is.EqualTo(gift.description));
                Assert.That(item.GetComponentsInChildren<MeshRenderer>().Length, Is.GreaterThan(1));
                Assert.That(carry.TryPickup(item), Is.True);
                view.GetType().GetMethod("Show", Instance).Invoke(view, new object[] { item });
                var actions = root.GetComponentsInChildren<Button>().Select(b => b.GetComponentInChildren<Text>().text).ToArray();
                Assert.That(actions, Does.Not.Contain("건네기").And.Not.Contain("사용하기"));
                Click("뒷면 보기");
                Assert.That(carry.BeginPlacement(), Is.True);
                Assert.That(carry.TryPlaceOn(drawer), Is.True);
                Call("SyncClinicItems");
                Assert.That(item.Storage, Is.SameAs(drawer));
                Assert.That(drawer.ItemCount, Is.EqualTo(1));
            }
            finally
            {
                if (carry.HeldItem == item) carry.PutDown();
                if (item != null) Object.DestroyImmediate(item.gameObject);
            }
        }

        [Test]
        public void ThePassIsDeliveredToTheDeskAndOnlyLeavesWhenTheChosenThreadArrives()
        {
            world.ReceiveNewItem("nightPass");
            Call("SyncClinicItems");
            var original = Pass;
            Assert.That(Pass.Storage, Is.SameAs(desk));
            var stripe = Pass.GetComponentsInChildren<MeshRenderer>().Single(r => r.sharedMaterial.name == "Black");
            Assert.That(Pass.transform.InverseTransformPoint(stripe.bounds.center).y, Is.LessThan(0), "Magnetic stripe on the reverse");
            Assert.That(Pass.DisplayName, Is.EqualTo("야간조 통근증"));
            Assert.That(drawer.ItemCount, Is.Zero);
            var spot = original.transform.position;
            Inspect();
            Click(world.ObjectName("thread02"));
            Assert.That(original.transform.position, Is.EqualTo(spot));
            Assert.That(carry.HeldItem, Is.Null);
            Assert.That(Pass, Is.SameAs(original));
            Assert.That(Pass.Storage, Is.SameAs(desk));
            Assert.That(carry.TryPickup(Pass), Is.False);
            world.Tick(0.5);
            Call("SyncClinicItems");
            Assert.That(Pass, Is.Null);
            Assert.That(world.ThreadInventory("thread02"), Contains.Item("nightPass"));
            Assert.That(desk.ItemCount, Is.Zero);
        }

        [Test]
        public void SuppliesAreWithinReachOnTheBottomLayerWithoutDisplacingSavedItems()
        {
            world.ReceiveNewItem("nightPass");
            world.SetItemStorage(KernelRuntime.ParcelStorageId("nightPass"), drawer.Id);
            Call("RegisterClinicItems");
            Call("RestoreStoredItems");
            int original = Pass.DrawerSlot;
            var scenario = AssetDatabase.LoadAssetAtPath<KernelScenarioDefinition>("Assets/1_Core/Operations/ClinicScenario.asset");
            foreach (var item in scenario.profiles.supplies) world.RegisterClinicSupply(item.id, item.title);
            Call("SyncClinicItems");
            Assert.That(Pass.DrawerSlot, Is.EqualTo(original));
            Assert.That(drawer.ItemCount, Is.EqualTo(1 + scenario.profiles.supplies.Length));
            int cells = ItemPlacementSurface.DrawerSize.x * ItemPlacementSurface.DrawerSize.z;
            Assert.That(drawer.Contents.All(item => item.DrawerSlot > 0 && item.DrawerSlot <= cells), Is.True);
        }

        private ItemDropTarget Recipient()
        {
            var recipient = Child("Recipient").gameObject.AddComponent<ItemDropTarget>();
            recipient.Receive = item => controller.GetType().GetMethod("OfferToVisitor", Instance)
                .Invoke(controller, new object[] { item });
            return recipient;
        }

        [Test]
        public void DirectDragRestoresTheDeclinedSlotAndRemovesOnlyTheAcceptedSupply()
        {
            world.RegisterClinicSupply("pocketBook", "주머니 수첩");
            world.RegisterClinicSupply("cardSleeve", "카드집");
            world.RegisterClinicDay(new ClinicDayPlan { appointments = new[] { new PatientAppointment
            {
                id = "guest", wishes = new[] { new GuestWish { itemId = "pocketBook", reply = "고맙습니다." } },
                dialogue = new[] { new ConsultationLine { sentence = "인사" } }
            } } });
            world.Tick(1);
            world.AdvanceVisitPresentation(world.CurrentAppointment.id, VisitPhase.Arriving);
            Call("SyncClinicItems");
            world.SetDrawerOpen("drawer", true);
            door.Initialize(world, "drawer");
            var recipient = Recipient();
            var sleeve = carry.RegisteredItem(KernelRuntime.ParcelStorageId("cardSleeve"));
            var book = carry.RegisteredItem(KernelRuntime.ParcelStorageId("pocketBook"));
            int slot = sleeve.DrawerSlot;
            Vector3 spot = sleeve.transform.localPosition;
            Assert.That(carry.BeginDrag(sleeve), Is.True);
            Assert.That(carry.TryDropOn(recipient), Is.True);
            Assert.That(carry.IsDragging, Is.False);
            Assert.That(carry.HeldItem, Is.Null);
            Assert.That(sleeve.Storage, Is.SameAs(drawer));
            Assert.That(sleeve.DrawerSlot, Is.EqualTo(slot));
            Assert.That(sleeve.transform.localPosition, Is.EqualTo(spot));
            Assert.That(carry.BeginDrag(book), Is.True);
            Assert.That(carry.TryDropOn(recipient), Is.True);
            Assert.That(carry.HeldItem, Is.Null);
            Assert.That(drawer.ItemCount, Is.EqualTo(1));
            Assert.That(world.ClinicItemIds(), Is.EqualTo(new[] { "cardSleeve" }));
            Assert.That(world.CurrentConsultation.sentence, Is.EqualTo("인사"));
            Assert.That(controller.GetType().GetProperty("GuestRemark", Instance).GetValue(controller), Is.EqualTo("고맙습니다."));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RestoredDrawerMustBeOpenedBeforeGivingTheActualPassToTheGuest(bool drag)
        {
            world.RegisterClinicDay(new ClinicDayPlan { appointments = new[] { new PatientAppointment
            {
                id = "collect", profileId = "June", patientName = "준", dialogue = new[] { new ConsultationLine {
                    sentence = "통근증이요.", responses = new[] { "여기 있어요.", "잠시만요." },
                    responseRoutes = new[] { new ConsultationResponseRoute { exchange = ConsultationExchange.ToGuest,
                        itemId = "nightPass", remember = "returned" }, new ConsultationResponseRoute() }
                } }
            } } });
            world.Tick(0.1);
            world.AdvanceVisitPresentation(world.CurrentAppointment.id, VisitPhase.Arriving);
            world.ReceiveNewItem("nightPass");
            world.SetItemStorage(KernelRuntime.ParcelStorageId("nightPass"), drawer.Id);
            Call("RegisterClinicItems");
            Call("RestoreStoredItems");
            Call("PlaceClinicItems");
            Assert.That(Pass.Storage, Is.SameAs(drawer));
            Assert.That(carry.TryPickup(Pass), Is.False);
            Assert.That(world.ConsultationChoiceDenial(0), Does.Contain("집어서"));
            world.SetDrawerOpen("drawer", true);
            door.Initialize(world, "drawer");
            if (drag)
            {
                Assert.That(carry.BeginDrag(Pass), Is.True);
                Assert.That(carry.TryDropOn(Recipient()), Is.True);
            }
            else
            {
                Inspect();
                Click("여기 있어요.");
            }
            Assert.That(world.GetTrigger("returned"), Is.True);
            Assert.That(carry.HeldItem, Is.Null);
            Assert.That(Pass, Is.Null);
            Assert.That(drawer.ItemCount, Is.Zero);
            Assert.That(world.StoredItems, Is.Empty);
        }

        [Test]
        public void DeliveryLeavesTheInspectedObjectsReturnSpotFree()
        {
            var book = Child("Book").gameObject.AddComponent<HoldableItem>();
            book.Configure("book", "수첩", HeldItemUse.Custom);
            book.ConfigurePaper(new Vector3(0.15f, 0.025f, 0.1f));
            carry.Register(book);
            Assert.That(carry.RestoreStorage(book, desk), Is.True);
            var spot = book.transform.position;
            Assert.That(carry.TryPickup(book), Is.True);
            world.ReceiveNewItem("nightPass");
            Call("SyncClinicItems");
            Assert.That(Pass.Storage, Is.SameAs(desk));
            carry.PutDown();
            Assert.That(book.Storage, Is.SameAs(desk));
            Assert.That(book.transform.position, Is.EqualTo(spot));
            Assert.That(desk.ItemCount, Is.EqualTo(2));
        }

        [Test]
        public void FullDesktopKeepsDeliveryVisibleAndNeverAutoFillsADrawer()
        {
            desk.Initialize("desk.top", null, new Bounds(Vector3.zero, new Vector3(0.15f, 0.1f, 0.1f)));
            var book = Child("Book").gameObject.AddComponent<HoldableItem>();
            book.Configure("book", "수첩", HeldItemUse.Custom);
            book.ConfigurePaper(new Vector3(0.15f, 0.025f, 0.1f));
            carry.Register(book);
            Assert.That(carry.RestoreStorage(book, desk), Is.True);
            world.ReceiveNewItem("nightPass");
            Call("SyncClinicItems");
            Assert.That(drawer.ItemCount, Is.Zero);
            Assert.That(Pass.gameObject.activeInHierarchy, Is.True);
            Assert.That(Pass.GetComponent<BoxCollider>().bounds.min.y, Is.GreaterThanOrEqualTo(book.transform.position.y));
            Assert.That(carry.TryPickup(Pass), Is.True);
        }
    }
}
#endif
