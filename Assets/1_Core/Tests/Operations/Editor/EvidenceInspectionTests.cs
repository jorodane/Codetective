using System;
using System.Linq;
using Codetective.Operations;
using NUnit.Framework;

namespace Codetective.Tests.Operations
{
    public sealed class EvidenceInspectionTests
    {
        [Test]
        public void ADocumentHasTwoIndependentSidesAndCannotBeOpenedByAMention()
        {
            var r = new KernelRuntime { Language = CommandLocale.Korean };
            var file = new Entity("file", "전표", r.Schemas.Require("Document")) { CaseActionsOnly = true };
            file.SetValue("description", Datum.Text("아직 공개되지 않은 값"));
            r.Register(file, false);
            r.RegisterMail(new StoryMail { id = "memo", subject = "전표", body = "[[file|전표]]" });
            r.ReadMail("memo");
            Assert.That(r.IsIdentityOnly("file"), Is.True);
            Assert.That(r.CanExamine("file"), Is.False);
            Assert.That(r.Execute("file.조사하기()").Success, Is.False);
            Assert.That(r.Complete("file.").Any(c => c.Replacement.Contains("조사하기")), Is.False);
            r.Discover("file");
            Assert.That(r.Complete("file.").Any(c => c.Replacement == "file.조사하기()"), Is.True);
            Assert.That(r.Execute("file.조사하기()").Success, Is.True);
            var view = r.ActiveInspection;
            Assert.That(view.Side, Is.EqualTo(EvidenceSide.Front));
            Assert.That(view.Feedback, Does.Not.Contain("공개되지"));
            Assert.That(r.InspectPart(360, 200).Message, Does.Not.Contain("공개되지"));
            Assert.That(view.Show(EvidenceSide.Left), Is.False);
            view.Tilt(true);
            Assert.That(view.Side, Is.EqualTo(EvidenceSide.Front));
            view.Turn(-1);
            Assert.That(view.Side, Is.EqualTo(EvidenceSide.Back));
            Assert.That(view.Selected, Is.Empty);
            Assert.That(view.PartAt(360, 200), Is.Null);
            view.Turn(-1);
            Assert.That(view.Side, Is.EqualTo(EvidenceSide.Front));
            file.SetEntityAccess(PlayerAccess.Internal);
            Assert.That(r.InspectPart(360, 200).Success, Is.False);
            Assert.That(view.ReferenceId, Is.Empty);
        }

        [Test]
        public void RotationIsDiscreteAndLookingAtTheEndDoesNotChangeTheStoredYaw()
        {
            var r = new KernelRuntime();
            r.CreateInstance("Tool", "driver", "Driver");
            r.RegisterInspection("driver", new EvidenceLayout { shape = EvidenceShape.CrossDriver });
            Assert.That(r.Execute("driver.examine()").Success, Is.True);
            var view = r.ActiveInspection;
            for (int i = 1; i <= 4; i++)
            {
                view.Turn(1);
                Assert.That(view.Side, Is.EqualTo((EvidenceSide)(i % 4)));
                view.Tilt(true);
                Assert.That(view.Side, Is.EqualTo(EvidenceSide.Top));
                view.Tilt(false);
                Assert.That(view.Side, Is.EqualTo(EvidenceSide.Bottom));
            }
            view.Turn(-1);
            Assert.That(view.Side, Is.EqualTo(EvidenceSide.Left));
            Assert.That(view.Show((EvidenceSide)999), Is.False);
            Assert.That(r.Minute, Is.EqualTo(540));
            Assert.That(r.Threads.Any(t => t.State == AgentState.Executing), Is.False);
            r.Restore(r.Capture());
            Assert.That(r.ActiveInspection, Is.Null);
        }

        [Test]
        public void ClickTargetsAreLocalToTheirFaceAndNeverGrantAnUnseenLinkedObject()
        {
            var r = new KernelRuntime();
            r.CreateInstance("Item", "clock", "기록계");
            r.Register(new Entity("screw", "나사", r.Schemas.Require("Item")), false);
            var part = new InspectionPart { id = "slot", label = "홈", x = 100, y = 100, w = 25, h = 20,
                note = "가로로 긴 홈", referenceId = "screw" };
            r.RegisterInspection("clock", new EvidenceLayout { faces = new[] { new InspectionFace
            {
                parts = new[] { new InspectionPart { id = "lid", x = 40, y = 40, w = 200, h = 200 }, part }
            } } });
            part.x = 200;
            Assert.That(r.Execute("clock.examine()").Success, Is.True);
            var view = r.ActiveInspection;
            Assert.That(view.PartAt(100, 100), Is.EqualTo("slot"));
            Assert.That(view.PartAt(150, 150), Is.EqualTo("lid"));
            Assert.That(r.InspectPart(111, 112).Message, Is.EqualTo("가로로 긴 홈"));
            Assert.That(r.IsDiscovered("screw"), Is.False);
            Assert.That(view.ReferenceId, Is.Empty);
            r.Discover("screw");
            r.InspectPart(111, 112);
            Assert.That(view.ReferenceId, Is.EqualTo("screw"));
            view.Show(EvidenceSide.Back);
            Assert.That(view.ReferenceId, Is.Empty);
            Assert.That(view.PartAt(111, 112), Is.Null);
            Assert.That(r.InspectPart(float.NaN, 20).Success, Is.False);
            Assert.That(r.InspectPart(720.1f, 23).Success, Is.False);
            r.CloseInspection();
            Assert.That(r.InspectPart(111, 112).Success, Is.False);
        }

        [Test]
        public void OnlyTheSelectedPartFiresAndASecondPartCanUnlockItsResponse()
        {
            var r = new KernelRuntime();
            var file = r.CreateInstance("Document", "folder", "봉투");
            r.CreateInstance("Document", "letter", "편지", false);
            r.RegisterInspection(file.Id, new EvidenceLayout { shape = EvidenceShape.Envelope,
                faces = new[] {
                    new InspectionFace { parts = new[] { new InspectionPart { id = "stamp", x = 528, y = 106, w = 56, h = 48 } } },
                    new InspectionFace { side = EvidenceSide.Back, parts = new[] {
                        new InspectionPart { id = "flap", x = 330, y = 208, w = 60, h = 40, note = "봉인", referenceId = "letter" } } }
                } });
            file.AddCaseFunction(new OperationDefinition { Code = "examine", CaseNodeId = "inspectEnvelope", Overrides = true,
                CaseArgumentsOnly = true, ReturnKind = DataKind.Any,
                Responses = new[] {
                    new ActionResponseDefinition { partId = "stamp", variantId = "readStamp", result = Datum.Text("소인"),
                        onReport = new StoryEffects { triggers = new[] { new TriggerValue { id = "stamped", value = true } } } },
                    new ActionResponseDefinition { partId = "flap", variantId = "openLetter", result = Datum.Text("편지 발견"),
                        condition = new StoryCondition { triggersOn = new[] { "stamped" } }, discoveries = new[] { "letter" } }
                } }, "examine()");
            Assert.That(r.Execute("folder.examine()").Success, Is.True);
            var view = r.ActiveInspection;
            view.Turn(1);
            Assert.That(r.InspectPart(360, 225).Message, Is.EqualTo("봉인"));
            Assert.That(r.GetTrigger("stamped"), Is.False);
            Assert.That(view.ReferenceId, Is.Empty);
            view.Turn(1);
            Assert.That(r.InspectPart(550, 125).Message, Is.EqualTo("소인"));
            Assert.That(r.GetTrigger("stamped"), Is.True);
            Assert.That(r.IsDiscovered("letter"), Is.False);
            view.Turn(1);
            Assert.That(r.InspectPart(360, 225).Message, Is.EqualTo("편지 발견"));
            Assert.That(r.IsDiscovered("letter"), Is.True);
            Assert.That(view.ReferenceId, Is.EqualTo("letter"));
        }

        [Test]
        public void AStateReplacesBothTheDrawingAndItsPartsAndTheLastMatchingReportWins()
        {
            var r = new KernelRuntime();
            r.CreateInstance("Item", "caseBox", "상자");
            InspectionFace Face(string after, string id, string text) => new InspectionFace {
                after = after, blank = true,
                parts = new[] { new InspectionPart { id = id, x = 50, y = 50, w = 50, h = 50 } },
                marks = new[] { new FrameMark { kind = FrameStroke.Text, text = text, x = 50, y = 50, w = 50, h = 50 } }
            };
            r.RegisterInspection("caseBox", new EvidenceLayout { faces = new[] {
                Face("opened", "latch", "걸쇠"), Face("", "seal", "봉인"), Face("emptied", "bottom", "바닥")
            } });
            var effect = new ActionResponseDefinition();
            r.BindInspectionTool("caseBox", "latch", effect);
            Assert.That(effect.condition.Matches(r), Is.False);
            Assert.That(r.Execute("caseBox.examine()").Success, Is.True);
            var view = r.ActiveInspection;
            r.InspectPart(75, 75);
            Assert.That(view.Selected, Is.EqualTo("seal"));
            Assert.That(view.Drawing.Single().text, Is.EqualTo("봉인"));
            r.SetTrigger("opened", true);
            Assert.That(view.Selected, Is.Empty);
            Assert.That(view.Drawing.Single().text, Is.EqualTo("걸쇠"));
            Assert.That(effect.condition.Matches(r), Is.True);
            view.Show(EvidenceSide.Top);
            r.SetTrigger("emptied", true);
            Assert.That(view.Side, Is.EqualTo(EvidenceSide.Top));
            view.Show(EvidenceSide.Front);
            Assert.That(view.Drawing.Single().text, Is.EqualTo("바닥"));
            Assert.That(view.PartAt(75, 75), Is.EqualTo("bottom"));
            Assert.That(effect.condition.Matches(r), Is.False);
            r.SetTrigger("emptied", false);
            Assert.That(view.PartAt(75, 75), Is.EqualTo("latch"));
            r.SetTrigger("opened", false);
            Assert.That(view.PartAt(75, 75), Is.EqualTo("seal"));
        }

        [Test]
        public void ToolChoicesBelongToTheSelectedPartAndAnExplicitLinkWinsOverAShadowedName()
        {
            var r = ClinicScenario.Create();
            r.Language = CommandLocale.Korean;
            var device = r.CreateInstance("Item", "testMachine", "기록계");
            var driver = r.CreateInstance("Tool", "testDriver", "드라이버");
            var spanner = r.CreateInstance("Tool", "testSpanner", "스패너");
            r.Store("드라이버", r.Reference(spanner));
            r.RegisterInspection(device.Id, new EvidenceLayout { faces = new[] { new InspectionFace {
                parts = new[] {
                    new InspectionPart { id = "screw", label = "나사", w = 80, h = 80 },
                    new InspectionPart { id = "bolt", label = "볼트", x = 120, w = 80, h = 80 } }
            } } });
            ActionResponseDefinition Response(string part, string tool)
            {
                var response = new ActionResponseDefinition { argumentIds = new[] { tool }, variantId = part,
                    result = Datum.Text(part), onReport = new StoryEffects {
                        triggers = new[] { new TriggerValue { id = part, value = true } } } };
                r.BindInspectionTool(device.Id, part, response);
                return response;
            }
            device.AddCaseFunction(new OperationDefinition { Code = "disassemble", CaseNodeId = "open",
                Overrides = true, CaseArgumentsOnly = true, DispatchToThread = true, Minutes = 1,
                Parameters = new[] { new OperationInput { Name = "tool", SchemaId = "Tool" } },
                ReturnKind = DataKind.Any, Responses = new[] { Response("screw", driver.Id), Response("bolt", spanner.Id) }
            }, "disassemble(Any:Tool)");
            Assert.That(r.Execute("testMachine.조사하기()").Success, Is.True);
            r.InspectPart(150, 40);
            var bolt = r.InspectionTools();
            var boltCommand = bolt.Complete(bolt.Prefix).Single();
            Assert.That(boltCommand.Label, Does.Contain("스패너"));
            Assert.That(bolt.Accepts(bolt.Prefix + "드라이버)"), Is.True);
            r.InspectPart(40, 40);
            Assert.That(r.UseInspectionTool(bolt, boltCommand.Replacement, "").Success, Is.False);
            var screw = r.InspectionTools();
            Assert.That(screw.Draft.Text, Does.EndWith("나사.분해하기("));
            Assert.That(screw.Accepts(screw.Prefix), Is.False);
            Assert.That(screw.Accepts(screw.Prefix + "드라이버)"), Is.False);
            var choice = screw.Complete(screw.Prefix).Single();
            Assert.That(choice.Replacement, Does.EndWith(CommandObjectReference.Write(driver.Id) + ")"));
            var sent = r.UseInspectionTool(screw, choice.Replacement, choice.Label);
            Assert.That(sent.Success, Is.True, sent.Message);
            Assert.That(r.InspectionTools(), Is.Null);
            r.Tick(1.1);
            Assert.That(r.GetTrigger("screw"), Is.True);
            Assert.That(r.GetTrigger("bolt"), Is.False);
        }

        [Test]
        public void APhysicalPickupNeedsAnAvailableThreadInTheRoom()
        {
            var r = ClinicScenario.Create();
            r.CreateInstance("Place", "lab", "실험실");
            r.RegisterFieldRoom("lab", "a", new FieldLayout { entryMeters = 60 });
            var box = r.CreateInstance("Item", "caseBox", "상자");
            r.RegisterFieldObject("caseBox", new FieldPlacement { placeId = "lab", fixedObject = true });
            r.CreateInstance("Document", "sheet", "종이", false);
            r.RegisterInspection("caseBox", new EvidenceLayout { faces = new[] { new InspectionFace {
                parts = new[] { new InspectionPart { id = "sheet", w = 120, h = 120,
                    referenceId = "sheet", requiresPresence = true } } } } });
            box.AddCaseFunction(new OperationDefinition { Code = "examine", CaseNodeId = "takeSheet", Overrides = true,
                CaseArgumentsOnly = true, ReturnKind = DataKind.Any, Responses = new[] {
                    new ActionResponseDefinition { partId = "sheet", variantId = "take", discoveries = new[] { "sheet" } }
                } }, "examine()");
            Assert.That(r.Execute("caseBox.examine()").Success, Is.True);
            Assert.That(r.InspectPart(60, 60).Success, Is.False);
            r.MoveThread("thread01", "lab");
            r.Tick(0.5);
            Assert.That(r.InspectPart(60, 60).Success, Is.False);
            Assert.That(r.IsDiscovered("sheet"), Is.False);
            r.Tick(0.51);
            Assert.That(r.InspectPart(60, 60).Success, Is.True);
            Assert.That(r.ActiveInspection.ReferenceId, Is.EqualTo("sheet"));
        }

        [Test]
        public void InvalidFacesMarksPartIdsAndReferencesAreRejectedAtRegistration()
        {
            var r = new KernelRuntime();
            r.CreateInstance("Document", "note", "서류");
            var f = new InspectionFace { side = EvidenceSide.Top };
            void Reject(params InspectionFace[] faces) => Assert.Throws<CommandException>(() =>
                r.RegisterInspection("note", new EvidenceLayout { faces = faces }));
            Reject(f);
            f.side = EvidenceSide.Back;
            Reject(f, f);
            f.marks = new[] { new FrameMark { x = 2, y = 2, w = -3 } };
            Reject(f);
            f.marks = Array.Empty<FrameMark>();
            var p = new InspectionPart { id = "crease", x = 30, y = 100, w = 300, h = 1, referenceId = "missing" };
            f.parts = new[] { p };
            Reject(f);
            p.referenceId = "";
            Reject(f, new InspectionFace { parts = new[] { p } });
            p.w = int.MaxValue;
            Reject(f);
        }

        [Test]
        public void AllBuiltInDrawingsFitTheSharedSurfaceAndBothBitsHaveDifferentEnds()
        {
            var layout = new EvidenceLayout();
            foreach (EvidenceShape shape in Enum.GetValues(typeof(EvidenceShape)))
            {
                layout.shape = shape;
                foreach (EvidenceSide side in Enum.GetValues(typeof(EvidenceSide)))
                    foreach (var mark in InspectionDrawing.Create(layout, false, side, "Test", (_, t) => t))
                        InspectionDrawing.Trace(mark, (x, y, u, v) =>
                        {
                            Assert.That(InspectionDrawing.Inside(x, y) && InspectionDrawing.Inside(u, v), Is.True, shape + "/" + side);
                        });
            }
            int Lines(EvidenceShape shape) => InspectionDrawing.Create(new EvidenceLayout { shape = shape },
                false, EvidenceSide.Bottom, "", (_, t) => t).Count;
            Assert.That(Lines(EvidenceShape.CrossDriver), Is.GreaterThan(Lines(EvidenceShape.FlatDriver)));
        }
    }
}
