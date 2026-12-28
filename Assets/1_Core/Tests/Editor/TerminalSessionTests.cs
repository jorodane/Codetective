using System.Linq;
using System.Text;
using Codetective.Operations;
using NUnit.Framework;

namespace Codetective.Terminal.Tests
{
    public sealed class TerminalSessionTests
    {
        [Test]
        public void AssignmentsCreateSeparateNamedSlots()
        {
            var session = new TerminalSession();
            Assert.That(session.Execute("단서 = 1").Success, Is.True);
            Assert.That(session.Execute("용의자 = 1").Success, Is.True);
            Assert.That(session.Memory.Select(slot => slot.Name), Is.EqualTo(new[] { "단서", "용의자" }));
            Assert.That(session.Memory[0].Id, Is.Not.EqualTo(session.Memory[1].Id));
            Assert.That(session.Memory[0], Is.Not.SameAs(session.Memory[1]));
        }

        [Test]
        public void ReassignmentUpdatesTheOriginalSlot()
        {
            var session = new TerminalSession();
            session.Execute("clue = 1");
            var original = session.Memory[0];
            Assert.That(session.Execute("clue = 2").Success, Is.True);
            Assert.That(session.Count, Is.EqualTo(1));
            Assert.That(session.Memory[0], Is.SameAs(original));
            Assert.That(session.Memory[0].Value.number, Is.EqualTo(2));
        }

        [Test]
        public void DeleteRemovesOnlyTheRequestedSlotAndAllowsReallocation()
        {
            var session = new TerminalSession();
            session.Execute("a = 1");
            session.Execute("b = 1");
            var removed = session.Memory[0];
            var remaining = session.Memory[1];
            Assert.That(session.Execute("free a").Success, Is.True);
            Assert.That(session.Memory.Single(), Is.SameAs(remaining));
            Assert.That(session.Execute("a = 1").Success, Is.True);
            Assert.That(session.Memory.Last(), Is.Not.SameAs(removed));
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("save")]
        [TestCase("free")]
        [TestCase("save one two")]
        [TestCase("save clue")]
        [TestCase("암호 연습")]
        [TestCase("code clue = 2")]
        [TestCase("free clue extra")]
        [TestCase("실행 clue")]
        [TestCase("free missing")]
        [TestCase("save\nsecond")]
        [TestCase("save a\nfree a")]
        public void InvalidCommandsDoNotChangeExistingMemory(string line)
        {
            var session = new TerminalSession();
            session.Execute("clue = 1");
            var original = session.Memory.Single();
            Assert.That(session.Execute(line).Success, Is.False);
            Assert.That(session.Memory.Single(), Is.SameAs(original));
        }

        [Test]
        public void WhitespaceAndKoreanNamesAreSupported()
        {
            var session = new TerminalSession();
            Assert.That(session.Execute("  사건_01\t= 1  ").Success, Is.True);
            Assert.That(session.Execute("free 사건_01").Success, Is.True);
            Assert.That(session.Count, Is.Zero);
        }

        [Test]
        public void KoreanUnicodeFormsReferToTheSameSlot()
        {
            var session = new TerminalSession();
            session.Execute("증거 = 1");
            Assert.That(session.Execute("증거".Normalize(NormalizationForm.FormD) + " = 2").Success, Is.True);
            Assert.That(session.Memory.Single().Value.number, Is.EqualTo(2));
            Assert.That(session.Complete("free " + "증".Normalize(NormalizationForm.FormD)).Single().DisplayText,
                Is.EqualTo("증거"));
            Assert.That(session.Execute("free " + "증거".Normalize(NormalizationForm.FormD)).Success, Is.True);
        }

        [Test]
        public void CommandCompletionAddsSpaceForTheArgument()
        {
            var session = new TerminalSession();
            Assert.That(session.Complete("").Select(item => item.DisplayText), Is.EqualTo(new[] { "free", "help", "screen : Screen settings" }));
            Assert.That(session.Complete("co"), Is.Empty);
            Assert.That(session.Complete("fr").Single().ReplacementText, Is.EqualTo("free "));
            Assert.That(session.Complete("he").Single().ReplacementText, Is.EqualTo("help"));
            Assert.That(session.Complete("없는명령"), Is.Empty);
        }

        [Test]
        public void WaitingAnswersAreCompletionCandidatesUntilAnExactAnswerIsEntered()
        {
            var runtime = new KernelRuntime();
            runtime.RegisterTerminalConversation(new TerminalConversationDefinition
            {
                id = "answer-completion",
                steps = new[] { new TerminalConversationStep
                {
                    id = "question",
                    lines = new[] { new TerminalDialogueLine { text = "Select an answer." } },
                    answers = new[] { "y", "n", "confirm", "동의" }.Select(key => new TerminalAnswer { key = key }).ToArray()
                } }
            });
            var session = new TerminalSession(runtime);
            runtime.EnterTerminalPage("kernel");
            Assert.That(session.Complete("conf"), Is.Empty);

            runtime.AdvanceTerminalConversation(1000);
            Assert.That(session.Complete("").Take(4).Select(candidate => candidate.DisplayText),
                Is.EqualTo(new[] { "[y]", "[n]", "[confirm]", "[동의]" }));
            Assert.That(session.Complete("CONF").Single().ReplacementText, Is.EqualTo("confirm"));
            Assert.That(session.Complete("도", isComposing: true).First().ReplacementText, Is.EqualTo("동의"));
            Assert.That(session.Complete("answer conf").Single().ReplacementText, Is.EqualTo("answer confirm"));
            Assert.That(session.Complete("answer "), Is.Empty);
            Assert.That(session.Complete("confirm"), Is.Empty);
            Assert.That(runtime.TerminalAwaitingAnswer, Is.True);

            Assert.That(session.Execute("n").Success, Is.True);
            Assert.That(session.Complete("conf"), Is.Empty);
        }

        [Test]
        public void DeleteCompletionUsesLiveMemoryAndFiltersAndSortsNames()
        {
            var session = new TerminalSession();
            Assert.That(session.Complete("free "), Is.Empty);
            session.Execute("case_b = 1");
            session.Execute("case_a = 1");
            session.Execute("other = 1");
            Assert.That(session.Complete("free case").Select(item => item.ReplacementText),
                Is.EqualTo(new[] { "free case_a", "free case_b" }));
            Assert.That(session.Complete("free ").Count, Is.EqualTo(3));
            session.Execute("free case_a");
            Assert.That(session.Complete("free case").Single().ReplacementText, Is.EqualTo("free case_b"));
        }

        [Test]
        public void CompletionNeverCreatesSlotsOrSuggestsDeclarations()
        {
            var session = new TerminalSession();
            session.Execute("clue = 1");
            Assert.That(session.Complete("save "), Is.Empty);
            Assert.That(session.Complete("free clue extra"), Is.Empty);
            Assert.That(session.Complete("free\nclue"), Is.Empty);
            Assert.That(session.Count, Is.EqualTo(1));
        }

        [TestCase(CommandLocale.Korean, "연습", "지휘소", "장소")]
        [TestCase(CommandLocale.English, "practice", "headquarters", "Place")]
        public void LessonAcceptsAnObjectReferenceInTheFirstAssignment(CommandLocale language, string name, string label, string category)
        {
            KernelRuntime runtime = ClinicScenario.Create(); runtime.Language = language;
            runtime.RegisterTerminalConversation(new TerminalConversationDefinition { id = "practice", koreanVariableBase = "연습", unlockCommandsByStep = true,
                steps = new[] {
                    new TerminalConversationStep { id = "bind", goal = new TerminalCommandGoal { kind = TerminalGoalKind.BindReference, targetId = "hq" } }
                } });
            runtime.EnterTerminalPage("kernel");
            var session = new TerminalSession(runtime);
            string prefix = name + " = ";
            Assert.That(session.Complete(prefix, linkObjects: true), Is.Empty);
            Assert.That(session.ExecuteLinkedInput(prefix + runtime.ObjectName("hq"), prefix + label).Success, Is.False);
            Assert.That(session.Count, Is.Zero);
            Assert.That(session.ExecuteLinkedInput(prefix + CommandObjectReference.Write("hq"), prefix + label).Success, Is.True);
            Assert.That(runtime.Data[name].value.id, Is.EqualTo("hq"));
            Assert.That(runtime.TerminalConversationActive, Is.False);
            Assert.That(session.Complete(name.Substring(0, 1)).Single().DisplayText, Is.EqualTo(name + " : " + category));
        }

        [TestCase(CommandLocale.Korean, "지휘소", "통신확인")]
        [TestCase(CommandLocale.English, "headquarters", "checkComms")]
        public void DisplayedCaptionsCompleteAndExecuteLikeLinksWithoutExposingUnshownNames(CommandLocale language, string name, string action)
        {
            var runtime = ClinicScenario.Create(); runtime.Language = language;
            var session = new TerminalSession(runtime);
            string assignment = "practice = " + name;
            Assert.That(session.ExecuteLinkedInput(assignment, assignment).Success, Is.False);
            session.SetDisplayedReferences("transcript", new[] { new DisplayedObjectReference("hq", name) });
            TerminalCompletion candidate = session.Complete("practice = " + name.Substring(0, 1), linkObjects: true)
                .Single(completion => completion.DisplayedReference.HasValue);
            Assert.That(candidate.ReplacementText, Is.EqualTo("practice = " + CommandObjectReference.Write("hq")));
            Assert.That(candidate.DisplayedReference.Value.Label, Is.EqualTo(name));
            Assert.That(session.ExecuteLinkedInput(assignment, assignment).Success, Is.True);
            Assert.That(runtime.Data["practice"].value.id, Is.EqualTo("hq"));
            string command = name + "." + action + "()";
            Assert.That(session.Complete(name + "." + action.Substring(0, 1), linkObjects: true).Any(c => c.ReplacementText == command), Is.True);
            Assert.That(session.ExecuteLinkedInput(command, command).Success, Is.True);
            Assert.That(session.IsCompletedLinkedCommand(command), Is.True);
            session.SetDisplayedReferences("transcript", null);
            Assert.That(session.ExecuteLinkedInput(command, command).Success, Is.False);
            Assert.That(session.ExecuteLinkedInput("practice." + action + "()", "practice." + action + "()").Success, Is.True);
        }

        [Test]
        public void APlayerCipherShadowsTheSameCaptionButChoosingTheDisplayedCandidateBindsTheOtherObject()
        {
            var runtime = ClinicScenario.Create();
            runtime.Store("Maggie", runtime.Reference(runtime.Entity("archive")));
            var session = new TerminalSession(runtime);
            session.SetDisplayedReferences("mail", new[] { new DisplayedObjectReference("hq", "Maggie") });
            const string command = "copy = Maggie";
            TerminalCompletion[] candidates = session.Complete(command, linkObjects: true).ToArray();
            Assert.That(candidates.First().ReplacementText, Is.EqualTo(command));
            TerminalCompletion explicitLink = candidates.Single(candidate => candidate.DisplayedReference.HasValue);
            Assert.That(explicitLink.ReplacementText, Is.EqualTo("copy = " + CommandObjectReference.Write("hq")));
            Assert.That(session.ExecuteLinkedInput(command, command).Success, Is.True);
            Assert.That(runtime.Data["copy"].value.id, Is.EqualTo("archive"));
            var draft = new TerminalReferenceDraft(); draft.Update(command);
            InlineCompletion chosen = draft.DecodeCompletion(explicitLink.ReplacementText, _ => explicitLink.DisplayedReference.Value.Label);
            Assert.That(chosen.Text, Is.EqualTo(command)); Assert.That(chosen.References.Spans.Single().Id, Is.EqualTo("hq"));
            draft.Set(chosen.References);
            Assert.That(session.ExecuteLinkedInput(draft.Encode(draft.Content.Text), draft.Content.Text).Success, Is.True);
            Assert.That(runtime.Data["copy"].value.id, Is.EqualTo("hq"));
            Assert.That(session.Complete("Maggie.checkC", linkObjects: true), Is.Empty);
            Assert.That(session.Complete(CommandObjectReference.Write("hq") + ".checkC", linkObjects: true)
                .Any(candidate => candidate.ReplacementText.EndsWith(".checkComms()")), Is.True);
            Assert.That(session.ExecuteLinkedInput("Maggie = 7", "Maggie = 7").Success, Is.True);
            Assert.That(runtime.Data["Maggie"].value.number, Is.EqualTo(7));
        }

        [Test]
        public void ExactDisplayedNameComesBeforeLongerCipherPrefixesAndDottedCaptionsDoNotShadowCipherPaths()
        {
            var runtime = ClinicScenario.Create(); runtime.Language = CommandLocale.English;
            runtime.Store("NameLong", runtime.Reference(runtime.Entity("archive")));
            runtime.Store("alias", runtime.Reference(runtime.Entity("hq")));
            runtime.Entity("hq").Operations.Add(new Operation { Code = "status", Property = true,
                ReturnKind = DataKind.Text, Invoke = invocation => Datum.Text("connected") });
            var session = new TerminalSession(runtime);
            session.SetDisplayedReferences("mail", new[] { new DisplayedObjectReference("hq", "Name"),
                new DisplayedObjectReference("archive", "alias.status"), new DisplayedObjectReference("archive", "Dr. O'Neil") });
            Assert.That(session.Complete("copy = Name", linkObjects: true).First().ReplacementText, Is.EqualTo("copy = " + CommandObjectReference.Write("hq")));
            var candidates = session.Complete("copy = alias.status", linkObjects: true);
            Assert.That(candidates.First().ReplacementText, Is.EqualTo("copy = alias.status"));
            Assert.That(candidates.Single(c => c.DisplayedReference.HasValue).ReplacementText, Is.EqualTo("copy = " + CommandObjectReference.Write("archive")));
            Assert.That(session.ExecuteLinkedInput("copy = alias.status", "copy = alias.status").Success, Is.True);
            Assert.That(runtime.Data["copy"].value.text, Is.EqualTo("connected"));
            Assert.That(session.ExecuteLinkedInput("copy = " + CommandObjectReference.Write("archive"), "copy = alias.status").Success, Is.True);
            Assert.That(runtime.Data["copy"].value.id, Is.EqualTo("archive"));
            Assert.That(session.Complete("other = Dr. O'", linkObjects: true).Single(c => c.DisplayedReference.HasValue).ReplacementText,
                Is.EqualTo("other = " + CommandObjectReference.Write("archive")));
            Assert.That(session.ExecuteLinkedInput("other = Dr. O'Neil", "other = Dr. O'Neil").Success, Is.True);
            Assert.That(runtime.Data["other"].value.id, Is.EqualTo("archive"));
        }

        [Test]
        public void MultiwordCaptionsWorkInAssignmentsMemberAccessAndTypedArgumentsButNotInsideStrings()
        {
            var runtime = ClinicScenario.Create();
            Entity person = runtime.CreateInstance("Person", "victimId", "Victim", exposeRoot: false);
            runtime.Discover(person.Id);
            runtime.Entity("hq").Operations.Add(new Operation { Code = "identify", Parameters = new[] { new Parameter("person", DataKind.Person) },
                ReturnKind = DataKind.Person, Invoke = invocation => invocation.Arguments[0] });
            var session = new TerminalSession(runtime);
            session.SetDisplayedReferences("mail", new[] { new DisplayedObjectReference("hq", "Operations HQ"), new DisplayedObjectReference(person.Id, "Victor Hale") });
            Assert.That(session.Complete("witness = Victor H", linkObjects: true).Single(c => c.DisplayedReference.HasValue).ReplacementText,
                Is.EqualTo("witness = " + CommandObjectReference.Write(person.Id)));
            Assert.That(session.ExecuteLinkedInput("witness = Victor Hale", "witness = Victor Hale").Success, Is.True);
            Assert.That(runtime.Data["witness"].value.id, Is.EqualTo(person.Id));
            Assert.That(session.Complete("Operations HQ.iden", linkObjects: true).Any(c => c.ReplacementText == "Operations HQ.identify("), Is.True);
            Assert.That(session.Complete("Operations HQ.identify(Victor H", linkObjects: true).Single(c => c.DisplayedReference.HasValue).ReplacementText,
                Is.EqualTo("Operations HQ.identify(" + CommandObjectReference.Write(person.Id)));
            Assert.That(session.ExecuteLinkedInput("found = Operations HQ.identify(Victor Hale)", "found = Operations HQ.identify(Victor Hale)").Success, Is.True);
            Assert.That(runtime.Data["found"].value.id, Is.EqualTo(person.Id));
            Assert.That(session.ExecuteLinkedInput("note = \"Victor Hale\"", "note = \"Victor Hale\"").Success, Is.True);
            Assert.That(runtime.Data["note"].value.text, Is.EqualTo("Victor Hale"));
        }

        [Test]
        public void AmbiguousOrCurrentlyUnavailableDisplayedNamesNeverSelectAnArbitraryObject()
        {
            var runtime = ClinicScenario.Create();
            Entity unseen = runtime.CreateInstance("Person", "unseen", "Secret", exposeRoot: false);
            var session = new TerminalSession(runtime);
            session.SetDisplayedReferences("mail", new[] { new DisplayedObjectReference("hq", "Shared"),
                new DisplayedObjectReference("archive", "Shared"), new DisplayedObjectReference(unseen.Id, "Unseen") });
            Assert.That(session.Complete("copy = Shared", linkObjects: true).Count(c => c.DisplayedReference.HasValue), Is.EqualTo(2));
            Assert.That(session.ExecuteLinkedInput("copy = Shared", "copy = Shared").Success, Is.False);
            Assert.That(runtime.Data.ContainsKey("copy"), Is.False);
            Assert.That(session.Complete("copy = Unseen", linkObjects: true), Is.Empty);
            Assert.That(session.ExecuteLinkedInput("copy = Unseen", "copy = Unseen").Success, Is.False);
            Assert.That(session.ExecuteLinkedInput("copy = " + CommandObjectReference.Write("archive"), "copy = Shared").Success, Is.True);
            Assert.That(runtime.Data["copy"].value.id, Is.EqualTo("archive"));
        }

        [Test]
        public void AScalarCipherCannotFallThroughToAnEntityWithTheSameId()
        {
            var runtime = ClinicScenario.Create();
            Entity site = runtime.CreateInstance("Place", "shared", "Shared", exposeRoot: false); runtime.Discover(site.Id);
            runtime.Store("shared", Datum.Number(42));
            var session = new TerminalSession(runtime);
            session.SetDisplayedReferences("transcript", new[] { new DisplayedObjectReference(site.Id, "shared") });
            Assert.That(session.ExecuteLinkedInput("number = shared", "number = shared").Success, Is.True);
            Assert.That(runtime.Data["number"].value.number, Is.EqualTo(42));
            Assert.That(session.Complete("shared.", linkObjects: true), Is.Empty);
            Assert.That(session.ExecuteLinkedInput("site = " + CommandObjectReference.Write(site.Id), "site = shared").Success, Is.True);
            Assert.That(runtime.Data["site"].value.id, Is.EqualTo(site.Id));
        }

        [Test]
        public void TutorialPermissionsUnlockInOrderForHelpCompletionAndExecution()
        {
            KernelRuntime runtime = ClinicScenario.Create();
            runtime.Language = CommandLocale.English;
            runtime.RegisterTerminalConversation(new TerminalConversationDefinition
            {
                id = "practice", unlockCommandsByStep = true,
                steps = new[]
                {
                    new TerminalConversationStep { id = "help", goal = new TerminalCommandGoal { kind = TerminalGoalKind.Help } },
                    new TerminalConversationStep { id = "bind", goal = new TerminalCommandGoal { kind = TerminalGoalKind.BindReference, targetId = "hq" } },
                    new TerminalConversationStep { id = "invoke", goal = new TerminalCommandGoal { kind = TerminalGoalKind.Invoke, targetId = "hq", operation = "checkComms", argumentCount = 0 } },
                    new TerminalConversationStep { id = "free", goal = new TerminalCommandGoal { kind = TerminalGoalKind.Free } }
                }
            });
            var session = new TerminalSession(runtime);
            Assert.That(session.Complete("").Select(c => c.DisplayText), Is.EqualTo(new[] { "help", "screen : Screen settings" }));
            Assert.That(session.Execute("var early").Success, Is.False);
            Assert.That(session.Execute("code early = hq").Success, Is.False);
            Assert.That(session.Count, Is.Zero);

            runtime.EnterTerminalPage("kernel");
            Assert.That(session.Execute("help").Message, Does.Not.Contain("code").And.Not.Contain("free"));
            Assert.That(session.Complete("co"), Is.Empty);
            Assert.That(session.Complete("practice = h", linkObjects: true), Is.Empty);
            Assert.That(session.Execute("code practice").Success, Is.False);
            Assert.That(session.Complete("hq.").Count, Is.Zero);
            Assert.That(session.Execute("hq.checkComms()").Success, Is.False);
            Assert.That(session.Execute("practice = hq").Success, Is.True);

            Assert.That(session.Complete("practice.").Select(c => c.ReplacementText), Is.EqualTo(new[] { "practice.checkComms()" }));
            Assert.That(session.Execute("hq.requestCoffee()").Success, Is.False);
            Assert.That(session.Execute("free practice").Success, Is.False);
            Assert.That(session.Execute("practice.checkComms()").Success, Is.True);

            Assert.That(session.Complete("free ").Single().ReplacementText, Is.EqualTo("free practice"));
            Assert.That(session.Execute("free practice").Success, Is.True);
            Assert.That(runtime.TerminalConversationActive, Is.False);
            Assert.That(session.Complete("hq.").Select(c => c.ReplacementText), Does.Contain("hq.requestCoffee()"));
        }

        [Test]
        public void NamesAreCaseSensitiveAndSessionsAreIndependent()
        {
            var session = new TerminalSession();
            session.Execute("Case = 1");
            session.Execute("case = 1");
            Assert.That(session.Count, Is.EqualTo(2));
            Assert.That(session.Complete("free C").Single().DisplayText, Is.EqualTo("Case"));
            Assert.That(new TerminalSession().Count, Is.Zero);
        }

        [Test]
        public void CompletionDoesNotTruncateLargeMemoryLists()
        {
            var session = new TerminalSession();
            for (int i = 0; i < 40; i++)
                session.Execute("var_" + i.ToString("D2") + " = 1");
            Assert.That(session.Complete("free var_").Count, Is.EqualTo(40));
            Assert.That(session.Complete("free var_").Last().ReplacementText, Is.EqualTo("free var_39"));
        }

        [Test]
        public void HelpListsAllCommandsWithoutChangingMemory()
        {
            var session = new TerminalSession();
            session.Execute("단서 = 1");
            var original = session.Memory.Single();
            CommandResult result = session.Execute("help");
            Assert.That(result.Success, Is.True);
            Assert.That(result.Message, Does.Contain("<name> = <target>").And.Not.Contain("empty substitution"));
            Assert.That(result.Message, Does.Contain("free <name>"));
            Assert.That(result.Message, Does.Contain("help"));
            Assert.That(session.Memory.Single(), Is.SameAs(original));
            Assert.That(session.Execute("help extra").Success, Is.False);
        }

        [Test]
        public void TheClickedObjectIdentitySurvivesAnIdenticalLabelAndStillRequiresDiscovery()
        {
            var runtime = ClinicScenario.Create();
            Entity second = runtime.CreateInstance("Place", "case.01:별관", "지휘소", exposeRoot: false);
            ObjectReferenceText text = ObjectReferenceText.Parse("[[hq|지휘소]]와 [[case.01:별관|지휘소]]");
            Assert.That(text.Text, Is.EqualTo("지휘소와 지휘소"));
            Assert.That(text.Spans.Select(span => span.Id), Is.EqualTo(new[] { "hq", second.Id }));
            ObjectReferenceSpan choice = text.Spans[1];
            var draft = new TerminalReferenceDraft();
            draft.Update("연습 =");
            draft.Insert(4, 4, choice.Id, text.Text.Substring(choice.Start, choice.Length));
            Assert.That(draft.Content.Text, Is.EqualTo("연습 = 지휘소"));
            string command = draft.Encode(draft.Content.Text);
            Assert.That(runtime.ExecuteLinkedInput(command, draft.Content.Text).Success, Is.False);
            runtime.Discover(second.Id);
            Assert.That(runtime.ExecuteLinkedInput(command, draft.Content.Text).Value.id, Is.EqualTo(second.Id));
            Assert.That(runtime.Data["연습"].value.id, Is.EqualTo(second.Id));
        }

        [Test]
        public void InsertingAVariableKeepsTheNameEditableAndAdjacentCluesLinked()
        {
            var draft = new TerminalReferenceDraft();
            draft.Set(ObjectReferenceText.Parse("조합([[part|심]], [[grip|자루]])"));
            ObjectReferenceSpan second = draft.Content.Spans[1];
            int caret = draft.Insert(second.Start, second.End, null, "내손잡이");
            Assert.That(draft.Content.Text, Is.EqualTo("조합(심, 내손잡이)"));
            Assert.That(draft.TryDeletion(caret, true, out _), Is.False);
            Assert.That(draft.Encode(draft.Content.Text), Is.EqualTo("조합(" + CommandObjectReference.Write("part") + ", 내손잡이)"));
            draft.Update("결과=");
            draft.Insert(3, 3, null, "내손잡이");
            Assert.That(draft.Encode(draft.Content.Text), Is.EqualTo("결과= 내손잡이"));
        }

        [Test]
        public void EditingCaseProseRetainsObjectLinksAndProducesReadableLabels()
        {
            const string source = "[[reporter|매기]]가 현장에서 [[victim|빅터]]를 봤다.";
            ObjectReferenceText story = ObjectReferenceText.Parse(source);
            Assert.That(story.ToSource(), Is.EqualTo(source));

            const string edited = "어제 매기가 현장에서 빅터를 봤다.";
            story = story.WithText(edited);
            int location = edited.IndexOf("현장", System.StringComparison.Ordinal);
            story = story.InsertReference(location, "현장".Length, "site", "현장");
            Assert.That(story.Text, Is.EqualTo(edited));
            Assert.That(story.ToSource(), Is.EqualTo("어제 [[reporter|매기]]가 [[site|현장]]에서 [[victim|빅터]]를 봤다."));

            story = story.WithText(edited.Replace("빅터", "휴고"));
            ObjectReferenceText restored = ObjectReferenceText.Parse(story.RemoveReference(1).ToSource());
            Assert.That(restored.Text, Is.EqualTo("어제 매기가 현장에서 휴고를 봤다."));
            Assert.That(restored.Spans.Select(span => span.Id), Is.EqualTo(new[] { "reporter", "victim" }));
        }

        [Test]
        public void ThePermissionListKeepsAnInsertedReferenceWhenCompletingItsMember()
        {
            var runtime = ClinicScenario.Create();
            runtime.Language = CommandLocale.Korean;
            var session = new TerminalSession(runtime);
            var draft = new TerminalReferenceDraft();
            draft.Update(".통");
            int caret = draft.Insert(0, 0, "hq", "지휘소");
            Assert.That(caret, Is.EqualTo(3));
            Assert.That(draft.Content.Text, Is.EqualTo("지휘소.통"));
            TerminalCompletion match = session.Complete(draft.Encode(draft.Content.Text), linkObjects: true).Single();
            InlineCompletion completion = draft.DecodeCompletion(match.ReplacementText, runtime.ObjectName);
            Assert.That(completion.Text, Is.EqualTo("지휘소.통신확인()"));
            draft.Set(completion.References);
            Assert.That(session.ExecuteLinkedInput(draft.Encode(draft.Content.Text), draft.Content.Text).Success, Is.True);
            Assert.That(session.ExecuteLinkedInput(draft.Content.Text, draft.Content.Text).Success, Is.False);
            Assert.That(draft.TryDeletion(caret, backwards: true, out ObjectReferenceSpan span), Is.True);
            draft.Update(draft.Content.Text.Remove(span.Start, span.Length), span.Start);
            Assert.That(draft.Content.Text, Is.EqualTo(".통신확인()"));
            Assert.That(draft.Content.Spans, Is.Empty);
        }

        [TestCase("삭제")]
        [TestCase("해제")]
        [TestCase("free")]
        public void LocalizedDeleteUsesTheSameMemoryAsEnglish(string free)
        {
            var session = new TerminalSession();
            Assert.That(session.Execute("단서 = 1").Success, Is.True);
            Assert.That(session.Memory.Single().Name, Is.EqualTo("단서"));
            Assert.That(session.Execute(free + " 단서").Success, Is.True);
            Assert.That(session.Count, Is.Zero);
        }
    }
}
