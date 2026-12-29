using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    [Serializable]
    public sealed class FloppyDisk
    {
        public string id, title;
        public int number;
        public bool program;
        // Only unmounted A disks contain archived state. The working copy lives in KernelRuntime.
        public DataSlot[] slots = Array.Empty<DataSlot>();
        public LibraryFolder[] folders = Array.Empty<LibraryFolder>();
        public string lastReport = "";
        public string Code => (program ? "B" : "A") + number.ToString("00");
        public string Label => Code + "  " + title;

        internal FloppyDisk Copy(bool contents = true)
        {
            var copy = new FloppyDisk { id = id, title = title, number = number, program = program };
            if (contents)
            {
                copy.slots = (slots ?? Array.Empty<DataSlot>()).Select(KernelRuntime.CloneSlot).ToArray();
                copy.folders = (folders ?? Array.Empty<LibraryFolder>()).Select(f => f.Copy()).ToArray();
                copy.lastReport = lastReport ?? "";
            }
            return copy;
        }
    }

    public sealed partial class KernelRuntime
    {
        // The empty ID is the pre-mission workspace, also available while A is empty.
        private readonly Dictionary<string, FloppyDisk> disks = new Dictionary<string, FloppyDisk>(StringComparer.Ordinal)
            { [""] = new FloppyDisk { id = "", title = "" } };
        private string mountedA = "", mountedB = "";
        private DataSlot transfer;
        public string CopiedVariable => transfer?.name ?? "";
        public void CopyLibraryVariable(int id)
        {
            var slot = LibraryVariable(id);
            if (slot.pendingCombination || slot.value.kind == DataKind.Task || slot.value.kind == DataKind.Empty)
                throw new CommandException("완성된 자료만 복사할 수 있습니다.");
            transfer = CloneSlot(slot);
            LibraryChanged();
        }

        public int PasteLibraryVariable(string name, int folder = 0)
        {
            if (string.IsNullOrEmpty(CopiedVariable) || !IsPlayerVisible(transfer.value))
                throw new CommandException("붙여넣을 자료가 없습니다.");
            name = Normalize(name).Trim();
            if (folder != 0) RequireFolder(folder);
            if (data.ContainsKey(name)) throw new CommandException("이미 사용 중인 변수 이름입니다.");
            Store(name, transfer.value.Copy());
            var slot = data[name];
            slot.folderId = folder;
            slot.declaredType = transfer.declaredType;
            LibraryChanged();
            CheckCaseOutcomes();
            return slot.id;
        }

        public int MediaRevision { get; private set; }
        public const int DiskTitleLimit = 24;
        public IEnumerable<FloppyDisk> Floppies => disks.Values.Where(d => d.id != "").OrderBy(d => d.program)
            .ThenBy(d => d.number).Select(d => d.Copy(false));
        public FloppyDisk EnclosedDisk(string mailId)
        {
            var report = caseReports.Values.FirstOrDefault(d => d.mailId == mailId && OwnsCaseDisk(d));
            return report != null && disks.TryGetValue(CaseDiskId(report), out var disk) ? disk.Copy(false) : null;
        }
        public string MountedId(bool program) => program ? mountedB : mountedA;
        public FloppyDisk MountedDisk(bool program) => MountedId(program) == "" ? null : disks[MountedId(program)].Copy(false);
        public bool HasWorkingDisk => mountedA != "" || !caseReports.Values.Any(OwnsCaseDisk);
        public IEnumerable<LibraryFile> LibrarySources(bool allCases)
        {
            var report = allCases || mountedA == "" ? null :
                caseReports.Values.FirstOrDefault(d => CaseDiskId(d) == mountedA);
            return AvailableFiles.Where(f => f.Program ? OnDisk(f.Id) : report == null || report.objectIds.Contains(f.Id));
        }
        public bool CanSwapDisk(bool program) => analysis == null && (program || !data.Values.Any(s => s.pendingCombination));
        private static string ProgramDiskId(int number) => "floppy.b." + number;
        private static string CaseDiskId(CaseReportDefinition report) => "floppy.a." + report.caseId;
        private static bool OwnsCaseDisk(CaseReportDefinition report) => report.chapter > 0 &&
            string.IsNullOrEmpty(report.profileId) && string.IsNullOrEmpty(report.returnedCaseId);

        private string IssueCaseDisk(CaseReportDefinition report)
        {
            string id = CaseDiskId(report);
            if (disks.ContainsKey(id)) return id;
            string title = report.title ?? report.caseId;
            int prefix = title.IndexOf(" · ", StringComparison.Ordinal);
            if (prefix >= 0) title = title.Substring(prefix + 3);
            disks.Add(id, new FloppyDisk { id = id, number = report.chapter, title = title });
            MediaRevision++;
            Revision++;
            return id;
        }

        private void IssueProgramDisk(string id)
        {
            if (AvailableFile(id) is not LibraryFile file || !file.Program) return;
            string key = ProgramDiskId(file.ProgramDisk);
            if (disks.ContainsKey(key)) return;
            disks.Add(key, new FloppyDisk { id = key, program = true, number = file.ProgramDisk,
                title = file.ProgramDisk == 1 ? "감식 도구" : file.ProgramDisk == 2 ? "통신 도구" :
                       file.ProgramDisk == 3 ? "전표 연계" : "프로그램" });
            MediaRevision++;
            Revision++;
        }

        public void LabelDisk(string id, string title)
        {
            var disk = RequireDisk(id);
            title = Normalize(title).Trim();
            if (title.Length == 0 || title.Length > DiskTitleLimit || title.Any(char.IsControl))
                throw new CommandException($"라벨은 1~{DiskTitleLimit}자로 입력하세요.");
            if (disk.title == title) return;
            disk.title = title;
            MediaRevision++;
            LibraryChanged();
        }

        private FloppyDisk RequireDisk(string id)
        {
            if (string.IsNullOrEmpty(id) || !disks.TryGetValue(id, out var disk))
                throw new CommandException("보유한 디스켓을 선택하세요.");
            return disk;
        }

        public void InsertDisk(string id)
        {
            if (SwapDrive(RequireDisk(id).program, id)) LibraryChanged();
        }

        public void EjectDisk(bool program)
        {
            if (SwapDrive(program, "")) LibraryChanged();
        }

        private bool SwapDrive(bool program, string id)
        {
            if (MountedId(program) == id) return false;
            if (!CanSwapDisk(program)) throw new CommandException("작업이 끝나면 디스켓을 교체할 수 있습니다.");
            if (program) mountedB = id;
            else
            {
                var old = disks[mountedA];
                var next = disks[id];
                old.slots = data.Values.Where(s => !s.initialReference).ToArray();
                old.folders = libraryFolders.Values.ToArray();
                old.lastReport = LastProgramReport;
                foreach (var slot in old.slots) data.Remove(slot.name);
                libraryFolders.Clear();
                foreach (var slot in next.slots) data.Add(slot.name, slot);
                foreach (var folder in next.folders) libraryFolders.Add(folder.id, folder);
                LastProgramReport = next.lastReport;
                next.slots = Array.Empty<DataSlot>();
                next.folders = Array.Empty<LibraryFolder>();
                next.lastReport = "";
                mountedA = id;
            }
            MediaRevision++;
            if (id != "") SetItemStorage(id, null);
            return true;
        }

        private void RestoreFloppies(KernelSnapshot snapshot)
        {
            transfer = string.IsNullOrEmpty(snapshot.floppyTransfer?.name) ? null : CloneSlot(snapshot.floppyTransfer);
            if (transfer != null) transfer.value = NormalizeReference(transfer.value);
            disks.Clear();
            disks.Add("", new FloppyDisk { id = "", title = "" });
            mountedA = mountedB = "";
            MediaRevision++;
            if (snapshot.floppies == null || snapshot.floppies.Length == 0)
            {
                // Keep an old, undivided library in the pre-mission workspace. Never pick a case for it.
                foreach (var report in caseReports.Values.Where(d => OwnsCaseDisk(d) && caseReportProgress.ContainsKey(d.caseId)))
                    IssueCaseDisk(report);
                foreach (var file in AvailableFiles.Where(f => f.Program)) IssueProgramDisk(file.Id);
                return;
            }

            mountedA = snapshot.mountedA ?? "";
            mountedB = snapshot.mountedB ?? "";
            var slotIds = new HashSet<int>(data.Values.Select(s => s.id));
            var savedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var saved in snapshot.floppies)
            {
                if (saved?.id == null || !savedIds.Add(saved.id))
                    throw new CommandException("저장된 디스켓 번호를 확인하세요.");
                var disk = saved.Copy();
                if (disk.program && (disk.id != ProgramDiskId(disk.number) || disk.number <= 0) ||
                    !disk.program && disk.id != "" && !caseReports.Values.Any(d => OwnsCaseDisk(d) && CaseDiskId(d) == disk.id) ||
                    (disk.program || disk.id == mountedA) && (disk.slots.Length != 0 || disk.folders.Length != 0))
                    throw new CommandException("저장된 디스켓 구성이 올바르지 않습니다.");
                var folders = new Dictionary<int, LibraryFolder>();
                foreach (var folder in disk.folders)
                {
                    if (folder.id <= 0 || folder.id == int.MaxValue || folders.ContainsKey(folder.id))
                        throw new CommandException("디스켓 폴더 번호를 확인하세요.");
                    folders.Add(folder.id, folder);
                }
                foreach (var folder in disk.folders)
                {
                    int remaining = folders.Count;
                    for (int parent = folder.parentId; parent != 0; parent = folders[parent].parentId)
                        if (!folders.ContainsKey(parent) || remaining-- == 0) throw new CommandException("디스켓 폴더 경로를 확인하세요.");
                    nextLibraryFolderId = Math.Max(nextLibraryFolderId, folder.id + 1);
                }
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var slot in disk.slots)
                {
                    if (slot.id <= 0 || slot.id == int.MaxValue || string.IsNullOrEmpty(slot.name) ||
                        !slotIds.Add(slot.id) || !names.Add(slot.name) || slot.initialReference || slot.pendingCombination ||
                        data.TryGetValue(slot.name, out var existing) && existing.initialReference ||
                        slot.folderId != 0 && !folders.ContainsKey(slot.folderId) ||
                        slot.localFile && (!slot.value.CanReferenceEntity || !digitalFiles.ContainsKey(slot.value.id)))
                        throw new CommandException("보관된 디스켓의 변수를 확인하세요.");
                    slot.value = NormalizeReference(slot.value);
                    nextDataId = Math.Max(nextDataId, slot.id + 1);
                }
                disks[disk.id] = disk;
            }
            if (mountedA != "" && RequireDisk(mountedA).program || mountedB != "" && !RequireDisk(mountedB).program)
                throw new CommandException("드라이브와 디스켓 규격이 다릅니다.");
        }
    }
}
