using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    // A stores case copies by original ID. B supplies programs, even without a user alias.
    public sealed class LibraryFile
    {
        public string Id { get; }
        public bool Program { get; }
        public int SizeKB { get; }
        public int ScratchKB { get; }

        public int ProgramDisk { get; }
        internal LibraryFile(string id, bool program, int size, int scratch, int disk)
        { Id = id; Program = program; SizeKB = size; ScratchKB = scratch; ProgramDisk = disk; }

        public static bool IsProgram(EntitySchema schema) => schema?.Lineage().Any(s => s.Id == "Program") == true;
        public static bool IsFile(EntitySchema schema) => schema?.Lineage().Any(s => s.Id == "DigitalFile") == true;
    }

    public sealed partial class KernelRuntime
    {
        public const int DiskCapacityKB = 1200;
        public const int ProgramCapacityKB = 1440;
        private readonly Dictionary<string, LibraryFile> digitalFiles = new Dictionary<string, LibraryFile>(StringComparer.Ordinal);

        public void RegisterLibraryFile(string id, int sizeKB, int scratchKB = 0, int programDisk = 0)
        {
            var schema = Entity(id)?.Schema;
            bool program = LibraryFile.IsProgram(schema);
            if ((!program && !LibraryFile.IsFile(schema)) || digitalFiles.ContainsKey(id))
                throw new CommandException("프로그램 또는 디지털 파일 원본을 확인하세요. " + id);
            if (program && programDisk == 0) programDisk = 1; // pre-drive case documents
            if (sizeKB <= 0 || scratchKB < 0 || programDisk < 0 ||
                !program && (scratchKB != 0 || programDisk != 0 || sizeKB > DiskCapacityKB))
                throw new CommandException("파일 크기와 디스크 번호를 확인하세요. " + id);
            if (program)
            {
                var suite = digitalFiles.Values.Where(f => f.ProgramDisk == programDisk);
                if (suite.Sum(f => (long)f.SizeKB) + sizeKB + suite.Select(f => f.ScratchKB).Append(scratchKB).Max() > ProgramCapacityKB)
                    throw new CommandException($"B{programDisk:00}의 프로그램과 최대 임시 공간이 {ProgramCapacityKB} KB를 초과합니다. {id}");
            }
            digitalFiles.Add(id, new LibraryFile(id, program, sizeKB, scratchKB, programDisk));
            IssueProgramDisk(id);
        }

        // Merely reading the name of a file does not grant a downloadable original.
        public LibraryFile AvailableFile(string id) =>
            !string.IsNullOrEmpty(id) && digitalFiles.TryGetValue(id, out var file) && IsDiscovered(id) && !IsIdentityOnly(id) &&
            IsPlayerVisible(Entity(id)) ? file : null;

        public IEnumerable<LibraryFile> AvailableFiles => digitalFiles.Values.Where(f => AvailableFile(f.Id) != null)
            .OrderByDescending(f => f.Program).ThenBy(f => KnownName(f.Id), StringComparer.Ordinal);

        public bool OnDisk(string id) => id != null && digitalFiles.TryGetValue(id, out var file) &&
            (file.Program ? mountedB == ProgramDiskId(file.ProgramDisk) && AvailableFile(id) != null :
            data.Values.Any(s => s.localFile && s.value.id == id));
        public IEnumerable<LibraryFile> MountedPrograms => AvailableFiles.Where(f => f.Program && OnDisk(f.Id));
        public int ProgramUsedKB => MountedPrograms.Sum(f => f.SizeKB) + DiskScratchKB;
        public int ProgramFreeKB => mountedB == "" ? 0 : ProgramCapacityKB - ProgramUsedKB;
        private bool InUse(string id) => analysis?.Uses(id) == true;
        public int DiskScratchKB => analysis == null ? 0 : digitalFiles[analysis.programId].ScratchKB;
        public int DiskUsedKB => DiskUsage(null);
        public int DiskFreeKB => HasWorkingDisk ? DiskCapacityKB - DiskUsedKB : 0;

        private int DiskUsage(DataSlot replacing)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var slot in data.Values)
                if (slot != replacing && slot.localFile && !digitalFiles[slot.value.id].Program) ids.Add(slot.value.id);
            // Keep the opened copies until the process exits, even if its aliases are overwritten.
            if (analysis != null)
            {
                ids.Add(analysis.fileId);
                if (analysis.HasReference) ids.Add(analysis.referenceId);
            }
            return ids.Sum(id => digitalFiles[id].SizeKB);
        }

        private void RequireDiskSpace(int neededKB, int availableKB)
        {
            if (neededKB <= availableKB) return;
            throw new CommandException(Language == CommandLocale.Korean ?
                $"디스크 공간이 {neededKB - availableKB} KB 부족합니다. 필요 {neededKB} KB / 남음 {availableKB} KB" :
                $"Disk short by {neededKB - availableKB} KB. Need {neededKB} KB / free {availableKB} KB.");
        }

        private bool PrepareLocalCopy(Datum value, DataSlot replacing)
        {
            if (!value.CanReferenceEntity || AvailableFile(value.id) is not LibraryFile file) return false;
            if (file.Program) return true; // optional shortcut, execution still needs the right disk
            if (!HasWorkingDisk) throw new CommandException("A 드라이브에 사건 디스켓을 넣으세요.");
            if (!OnDisk(file.Id) && !InUse(file.Id))
                RequireDiskSpace(file.SizeKB, DiskCapacityKB - DiskUsage(replacing));
            return true;
        }

        public string SuggestedFileName(string id)
        {
            if (AvailableFile(id) == null) throw new CommandException("원본을 먼저 확보하세요.");
            string label = new string(KnownName(id).Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
            string stem = (Language == CommandLocale.Korean ? "내" : "my_") + label;
            string name = stem;
            for (int i = 2; data.ContainsKey(name) || roots.ContainsKey(name) || protocols.ContainsKey(name); i++)
                name = stem + i;
            return name;
        }

        public DataSlot ImportLibraryFile(string id, string name, int folder = 0)
        {
            if (folder != 0) RequireFolder(folder);
            if (AvailableFile(id) == null) throw new CommandException("원본을 먼저 확보하세요.");
            name = Normalize(name).Trim();
            if (data.ContainsKey(name)) throw new CommandException("이미 사용 중인 변수 이름입니다.");
            CheckName(name);
            var result = ExecuteLinkedInput(name + " = " + CommandObjectReference.Write(id), name + " = " + KnownName(id));
            if (!result.Success) throw new CommandException(result.Message);
            data[name].folderId = folder;
            LibraryChanged();
            CheckCaseOutcomes();
            return CloneSlot(data[name]);
        }

        // Check that the authored job fits after all unrelated files are removed.
        public void ValidateProgramInputs(string programId, params string[] fileIds)
        {
            if (string.IsNullOrEmpty(programId) || !digitalFiles.TryGetValue(programId, out var program) || !program.Program ||
                fileIds == null || fileIds.Length < 1 || fileIds.Length > 2)
                throw new CommandException("프로그램과 입력 파일을 확인하세요. " + programId);
            if (fileIds.Length == 2 && fileIds[0] == fileIds[1])
                throw new CommandException("대조할 두 파일은 원본이 서로 달라야 합니다.");
            int required = 0;
            foreach (string id in fileIds)
            {
                if (string.IsNullOrEmpty(id) || !digitalFiles.TryGetValue(id, out var file) || file.Program)
                    throw new CommandException("입력 파일을 확인하세요. " + programId + " / " + id);
                required += file.SizeKB;
            }
            if (required > DiskCapacityKB)
                throw new CommandException($"입력 파일에 {required} KB가 필요합니다. A 드라이브 한도 {DiskCapacityKB} KB / {programId}");
        }
    }
}
