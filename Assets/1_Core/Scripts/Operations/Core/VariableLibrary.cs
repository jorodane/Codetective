using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    [Serializable]
    public sealed class LibraryFolder
    {
        public int id, parentId;
        public string name;
        internal LibraryFolder Copy() => (LibraryFolder)MemberwiseClone();
    }

    public sealed partial class KernelRuntime
    {
        // Folder zero is the root. Membership belongs to the slot, never to its current value.
        private readonly Dictionary<int, LibraryFolder> libraryFolders = new Dictionary<int, LibraryFolder>();
        private int nextLibraryFolderId = 1;
        public const int LibraryFolderNameLimit = 32;

        public IReadOnlyList<LibraryFolder> LibraryFolders => libraryFolders.Values.OrderBy(f => f.id).Select(f => f.Copy()).ToArray();
        public IReadOnlyList<DataSlot> LibraryVariables => data.Values.Where(InLibrary).OrderBy(s => s.id).Select(CloneSlot).ToArray();
        private bool InLibrary(DataSlot slot) => !slot.initialReference && IsPlayerVisible(slot.value);

        private DataSlot LibraryVariable(int id)
        {
            DataSlot slot = data.Values.FirstOrDefault(s => s.id == id);
            if (slot == null || !InLibrary(slot)) throw new CommandException("현재 열람할 수 없는 변수입니다.");
            return slot;
        }

        public void RenameLibraryVariable(int id, string name)
        {
            DataSlot slot = LibraryVariable(id);
            name = Normalize(name).Trim();
            if (slot.name == name) return;
            CheckName(name);
            if (data.ContainsKey(name)) throw new CommandException("이미 사용 중인 변수 이름입니다.");
            if (terminalConversations.Values.Any(definition => definition.unlockCommandsByStep &&
                terminalConversationProgress.TryGetValue(definition.id, out var progress) && HasConversationInProgress(progress) &&
                definition.steps.Any(step => GoalDataName(step.goal, progress) == slot.name)))
                throw new CommandException("안내가 끝난 뒤에 연습용 변수의 이름을 변경할 수 있습니다.");

            // Keep the slot identity, declared type and any pending Thread delivery.
            data.Remove(slot.name);
            slot.name = name;
            data.Add(name, slot);
            LibraryChanged();
            CheckCaseOutcomes();
        }

        public void DeleteLibraryVariable(int id)
        {
            string name = LibraryVariable(id).name;
            // The tutorial can require this exact command. Use its permissions, log and progress checks.
            ExecutionResult result = Execute(CommandVocabulary.KeywordName("free", Language) + " " + name);
            if (!result.Success) throw new CommandException(result.Message);
        }

        public void MoveLibraryVariable(int id, int folderId)
        {
            DataSlot slot = LibraryVariable(id);
            if (folderId != 0) RequireFolder(folderId);
            if (slot.folderId == folderId) return;
            slot.folderId = folderId;
            LibraryChanged();
        }

        private void LibraryChanged() { Revision++; NarrativeUpdated(); }

        private LibraryFolder RequireFolder(int id) => libraryFolders.TryGetValue(id, out LibraryFolder folder)
            ? folder : throw new CommandException("자료실에 해당 폴더가 없습니다.");

        private string FolderName(string name, int parentId, int except = 0)
        {
            name = Normalize(name).Trim();
            if (name.Length == 0 || name.Length > LibraryFolderNameLimit || name.Any(char.IsControl) || name.Contains("/") || name.Contains("\\"))
                throw new CommandException($"폴더 이름은 /와 \\를 제외하고 1~{LibraryFolderNameLimit}자로 입력하세요.");
            if (libraryFolders.Values.Any(f => f.id != except && f.parentId == parentId && f.name == name))
                throw new CommandException("같은 위치에 이 이름의 폴더가 있습니다.");
            return name;
        }

        public int CreateLibraryFolder(string name, int parentId = 0)
        {
            if (parentId != 0) RequireFolder(parentId);
            string label = FolderName(name, parentId);
            if (nextLibraryFolderId == int.MaxValue) throw new CommandException("새 폴더를 더 만들 수 없습니다.");
            int id = nextLibraryFolderId++;
            libraryFolders.Add(id, new LibraryFolder { id = id, name = label, parentId = parentId });
            LibraryChanged();
            return id;
        }

        public void RenameLibraryFolder(int id, string name)
        {
            LibraryFolder folder = RequireFolder(id);
            name = FolderName(name, folder.parentId, id);
            if (folder.name == name) return;
            folder.name = name;
            LibraryChanged();
        }

        public void MoveLibraryFolder(int id, int parentId)
        {
            LibraryFolder folder = RequireFolder(id);
            if (parentId == folder.parentId) return;
            CheckFolderParent(id, parentId);
            FolderName(folder.name, parentId);
            folder.parentId = parentId;
            LibraryChanged();
        }

        private void CheckFolderParent(int id, int parentId)
        {
            // A damaged save can also point into a cycle that does not contain this folder.
            int remaining = libraryFolders.Count;
            for (int current = parentId; current != 0; current = RequireFolder(current).parentId)
                if (current == id || remaining-- == 0) throw new CommandException("자기 자신이나 하위 폴더로 이동할 수 없습니다.");
        }

        public void DeleteLibraryFolder(int id)
        {
            LibraryFolder folder = RequireFolder(id);
            LibraryFolder[] children = libraryFolders.Values.Where(f => f.parentId == id).ToArray();
            // Reject conflicting sibling names before moving anything.
            foreach (LibraryFolder child in children) FolderName(child.name, folder.parentId, id);
            foreach (LibraryFolder child in children) child.parentId = folder.parentId;
            foreach (DataSlot slot in data.Values.Where(s => s.folderId == id)) slot.folderId = folder.parentId;
            libraryFolders.Remove(id);
            LibraryChanged();
        }

        private void RestoreLibraryFolders(KernelSnapshot snapshot)
        {
            libraryFolders.Clear();
            foreach (LibraryFolder entry in snapshot.libraryFolders ?? Array.Empty<LibraryFolder>())
            {
                if (entry == null || entry.id <= 0 || entry.id == int.MaxValue || libraryFolders.ContainsKey(entry.id))
                    throw new CommandException("저장된 폴더 번호가 유효하지 않거나 중복됩니다.");
                LibraryFolder folder = entry.Copy();
                folder.name = FolderName(folder.name, folder.parentId);
                libraryFolders.Add(folder.id, folder);
            }
            foreach (LibraryFolder folder in libraryFolders.Values) CheckFolderParent(folder.id, folder.parentId);
            foreach (DataSlot slot in data.Values)
                if (slot.folderId != 0 && !libraryFolders.ContainsKey(slot.folderId)) slot.folderId = 0;
            nextLibraryFolderId = Math.Max(snapshot.nextLibraryFolderId, libraryFolders.Keys.DefaultIfEmpty().Max() + 1);
        }
    }
}
