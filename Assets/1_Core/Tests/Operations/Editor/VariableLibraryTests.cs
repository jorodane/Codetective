using System.Linq;
using Codetective.Operations;
using Codetective.Terminal;
using NUnit.Framework;

namespace Codetective.Tests.Operations
{
    public sealed class VariableLibraryTests
    {
        [Test]
        public void TwoNamesForOnePersonCanBeFiledRenamedAndRemovedIndependently()
        {
            var game = ClinicScenario.Create();
            var session = new TerminalSession(game);
            Entity witness = game.CreateInstance("Person", "witness", "맥기", false);
            game.CollectEvidence(game.Reference(witness));
            game.ReferenceEvidence("witness", "신고자");
            Assert.That(game.ExecuteLinkedInput("목격자 = 신고자", "목격자 = 신고자").Success, Is.True);
            MemorySlot first = session.Memory.First();
            int folder = game.CreateLibraryFolder("진술 확인");
            game.MoveLibraryVariable(first.Id, folder);
            game.RenameLibraryVariable(first.Id, "제보자");
            Assert.That(session.Memory.First(), Is.SameAs(first));
            Assert.That(first.Name, Is.EqualTo("제보자"));
            Assert.That(game.Evidence.Single().References, Is.EqualTo(new[] { "제보자", "목격자" }));
            Assert.That(game.LibraryVariables.Select(s => s.folderId), Is.EqualTo(new[] { folder, 0 }));
            Assert.That(game.LibraryVariables.Select(s => s.value.id), Is.EqualTo(new[] { "witness", "witness" }));
            Assert.That(game.Execute("신고자").Success, Is.False);
            Assert.That(game.Execute("제보자").Value.id, Is.EqualTo("witness"));
            Assert.That(game.Complete("제보").Any(c => c.Replacement == "제보자."), Is.True);
            game.DeleteLibraryVariable(first.Id);
            Assert.That(game.Execute("목격자").Value.id, Is.EqualTo("witness"));
            game.DeleteLibraryVariable(game.Data["목격자"].id);
            Assert.That(game.LibraryVariables, Is.Empty);
            Assert.That(game.Evidence.Single().References, Is.Empty);
            Assert.That(game.ViewData(witness.Id).Name, Is.EqualTo("맥기"));
        }

        [Test]
        public void ReassigningOneNameDoesNotRedirectTheOtherNameOrCopyItsFolder()
        {
            var game = ClinicScenario.Create();
            Assert.That(game.Execute("첫째 = hq").Success, Is.True);
            int folder = game.CreateLibraryFolder("첫날");
            game.MoveLibraryVariable(game.Data["첫째"].id, folder);
            Assert.That(game.Execute("둘째 = 첫째").Success, Is.True);
            Assert.That(game.Execute("첫째 = 5").Success, Is.True);
            Assert.That(game.Execute("첫째").Value.number, Is.EqualTo(5));
            Assert.That(game.Execute("둘째").Value.id, Is.EqualTo("hq"));
            Assert.That(game.LibraryVariables.Select(s => s.folderId), Is.EqualTo(new[] { folder, 0 }));
            Assert.That(game.Evidence, Is.Empty);
        }

        [Test]
        public void ListingUsesOnlyPlayerSlotsAndChecksVisibilityEvenInsideCollections()
        {
            var game = ClinicScenario.Create();
            Entity item = game.CreateInstance("Item", "permit", "통행증", false);
            game.CollectEvidence(game.Reference(item));
            game.StoreInitialReference("기본", game.Reference(item));
            Assert.That(game.LibraryVariables, Is.Empty);
            game.Store("실물", game.Reference(item));
            game.Store("목록", Datum.List(game.Reference(item), Datum.Number(7)));
            game.Store("가설", Datum.Text("같은 사람일까?"));
            Assert.That(game.LibraryVariables.Count, Is.EqualTo(3));
            int hidden = game.Data["실물"].id;
            item.SetEntityAccess(PlayerAccess.Internal);
            Assert.That(game.LibraryVariables.Single().name, Is.EqualTo("가설"));
            Assert.Throws<CommandException>(() => game.RenameLibraryVariable(hidden, "이름"));
            Assert.Throws<CommandException>(() => game.DeleteLibraryVariable(hidden));
            game.Store("기본", Datum.Number(4));
            Assert.That(game.LibraryVariables.Select(s => s.name), Is.EquivalentTo(new[] { "기본", "가설" }));
        }

        [Test]
        public void RenamesUseCommandRulesAndStaleActionsCannotAffectAReusedName()
        {
            var game = ClinicScenario.Create();
            game.Store("단서1", Datum.Number(1)); game.Store("단서2", Datum.Number(2));
            DataSlot first = game.Data["단서1"];
            int changes = 0;
            game.NarrativeChanged += () => changes++;
            int folder = game.CreateLibraryFolder("가설");
            game.MoveLibraryVariable(first.id, folder);
            foreach (string invalid in new[] { "", "새 이름", "1", "help", "화면", "hq", "단서2" })
                Assert.Throws<CommandException>(() => game.RenameLibraryVariable(first.id, invalid), invalid);
            Assert.That(game.Data["단서1"], Is.SameAs(first));
            Assert.That(game.Data["단서2"].value.number, Is.EqualTo(2));
            Assert.That(changes, Is.EqualTo(2));
            game.RenameLibraryVariable(first.id, "  새이름  ");
            Assert.That(changes, Is.EqualTo(3));
            game.Execute("새이름 = 3");
            Assert.That(game.Data["새이름"].folderId, Is.EqualTo(folder));
            game.Execute("삭제 새이름");
            game.Execute("새이름 = 4");
            Assert.Throws<CommandException>(() => game.DeleteLibraryVariable(first.id));
            Assert.That(game.Data["새이름"].value.number, Is.EqualTo(4));
            Assert.That(game.Data["새이름"].folderId, Is.Zero);
        }

        [Test]
        public void RemovingAFolderPromotesItsContentsAndNeverOverwritesASibling()
        {
            var game = new KernelRuntime();
            int root = game.CreateLibraryFolder("사건");
            int folder = game.CreateLibraryFolder("보류", root);
            int child = game.CreateLibraryFolder("문서", folder);
            int other = game.CreateLibraryFolder("문서", root);
            game.Store("기록", Datum.Text("신문"));
            game.MoveLibraryVariable(game.Data["기록"].id, folder);
            Assert.Throws<CommandException>(() => game.CreateLibraryFolder(" 문서 ", root));
            Assert.Throws<CommandException>(() => game.MoveLibraryFolder(root, child));
            Assert.Throws<CommandException>(() => game.MoveLibraryVariable(game.Data["기록"].id, -1));
            Assert.Throws<CommandException>(() => game.DeleteLibraryFolder(folder));
            Assert.That(game.Data["기록"].folderId, Is.EqualTo(folder));
            game.RenameLibraryFolder(other, "녹취");
            game.DeleteLibraryFolder(folder);
            Assert.That(game.Data["기록"].folderId, Is.EqualTo(root));
            Assert.That(game.LibraryFolders.Single(f => f.id == child).parentId, Is.EqualTo(root));
            game.MoveLibraryFolder(child, other);
            Assert.That(game.LibraryFolders.Single(f => f.id == child).parentId, Is.EqualTo(other));
            game.DeleteLibraryFolder(root);
            Assert.That(game.Data["기록"].folderId, Is.Zero);
            Assert.That(game.Data["기록"].value.text, Is.EqualTo("신문"));
        }

        [Test]
        public void LoadingRejectsACycleEvenWhenTheFirstFolderIsOutsideTheLoop()
        {
            var game = new KernelRuntime();
            KernelSnapshot save = game.Capture();
            save.libraryFolders = new[]
            {
                new LibraryFolder { id = 1, name = "기록", parentId = 2 },
                new LibraryFolder { id = 2, name = "신고", parentId = 3 },
                new LibraryFolder { id = 3, name = "자료", parentId = 2 }
            };
            Assert.Throws<CommandException>(() => game.Restore(save));
        }

        [Test]
        public void FolderTreeAndMembershipSurviveSavesAndResetWhenOpeningAnOlderSave()
        {
            var game = new KernelRuntime();
            game.Store("가설", Datum.Text("오후"));
            int folder = game.CreateLibraryFolder("사건");
            game.CreateLibraryFolder("빈 폴더", folder);
            game.MoveLibraryVariable(game.Data["가설"].id, folder);
            KernelSnapshot snapshot = game.Capture();
            game.DeleteLibraryFolder(folder);
            game.Restore(snapshot);
            snapshot.libraryFolders[0].name = "수정";
            Assert.That(game.LibraryFolders.First().name, Is.EqualTo("사건"));
            Assert.That(game.LibraryFolders.Last().parentId, Is.EqualTo(folder));
            Assert.That(game.LibraryVariables.Single().folderId, Is.EqualTo(folder));
            game.LibraryVariables.Single().value.text = "변경";
            Assert.That(game.Data["가설"].value.text, Is.EqualTo("오후"));
            Assert.That(game.CreateLibraryFolder("다음 사건"), Is.EqualTo(3));
            snapshot.libraryFolders = null; snapshot.nextLibraryFolderId = 0;
            game.Restore(snapshot);
            Assert.That(game.LibraryFolders, Is.Empty);
            Assert.That(game.LibraryVariables.Single().folderId, Is.Zero);
            Assert.That(game.CreateLibraryFolder("첫 폴더"), Is.EqualTo(1));
        }
    }
}
