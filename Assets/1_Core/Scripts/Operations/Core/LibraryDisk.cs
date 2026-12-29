using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    // A file belongs to the investigation. The small working disk holds copies, keyed
    // by original ID, so shortcuts in different folders never duplicate the bytes.
    public sealed class LibraryFile
    {
        public string Id { get; }
        public bool Program { get; }
        public int SizeKB { get; }
        public int ScratchKB { get; }

        internal LibraryFile(string id, bool program, int size, int scratch)
        { Id = id; Program = program; SizeKB = size; ScratchKB = scratch; }

        public static bool IsProgram(EntitySchema schema) => schema?.Lineage().Any(s => s.Id == "Program") == true;
        public static bool IsFile(EntitySchema schema) => schema?.Lineage().Any(s => s.Id == "DigitalFile") == true;
    }

    public sealed partial class KernelRuntime
    {
        public const int DiskCapacityKB = 1440;
        private readonly Dictionary<string, LibraryFile> digitalFiles = new Dictionary<string, LibraryFile>(StringComparer.Ordinal);

        public void RegisterLibraryFile(string id, int sizeKB, int scratchKB = 0)
        {
            var schema = Entity(id)?.Schema;
            bool program = LibraryFile.IsProgram(schema);
            if ((!program && !LibraryFile.IsFile(schema)) || digitalFiles.ContainsKey(id))
                throw new CommandException("프로그램 또는 디지털 파일 원본을 확인하세요. " + id);
            if (sizeKB <= 0 || sizeKB > DiskCapacityKB || scratchKB < 0 || scratchKB > DiskCapacityKB - sizeKB ||
                !program && scratchKB != 0)
                throw new CommandException("파일 크기와 임시 작업 공간을 확인하세요. " + id);
            digitalFiles.Add(id, new LibraryFile(id, program, sizeKB, scratchKB));
        }

        // Merely reading the name of a file does not grant a downloadable original.
        public LibraryFile AvailableFile(string id) =>
            !string.IsNullOrEmpty(id) && digitalFiles.TryGetValue(id, out var file) && IsDiscovered(id) && !IsIdentityOnly(id) &&
            IsPlayerVisible(Entity(id)) ? file : null;

        public IEnumerable<LibraryFile> AvailableFiles => digitalFiles.Values.Where(f => AvailableFile(f.Id) != null)
            .OrderByDescending(f => f.Program).ThenBy(f => KnownName(f.Id), StringComparer.Ordinal);

        public bool OnDisk(string id) => data.Values.Any(s => s.localFile && s.value.id == id);
        private bool InUse(string id) => analysis != null && (id == analysis.programId || id == analysis.fileId);
        public int DiskScratchKB => analysis == null ? 0 : digitalFiles[analysis.programId].ScratchKB;
        public int DiskUsedKB => DiskUsage(null);
        public int DiskFreeKB => DiskCapacityKB - DiskUsedKB;

        private int DiskUsage(DataSlot replacing)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var slot in data.Values)
                if (slot != replacing && slot.localFile) ids.Add(slot.value.id);
            // Keep the opened copies until the process exits, even if its aliases are overwritten.
            if (analysis != null) { ids.Add(analysis.programId); ids.Add(analysis.fileId); }
            return DiskScratchKB + ids.Sum(id => digitalFiles[id].SizeKB);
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

        // Authoring checks one program and one input. All other copies can be removed.
        public void ValidateProgramPair(string programId, string fileId)
        {
            if (!digitalFiles.TryGetValue(programId, out var program) || !program.Program ||
                !digitalFiles.TryGetValue(fileId, out var file) || file.Program)
                throw new CommandException("프로그램과 입력 파일을 확인하세요. " + programId + " / " + fileId);
            if (program.SizeKB + program.ScratchKB + file.SizeKB > DiskCapacityKB)
                throw new CommandException($"디스크 {DiskCapacityKB} KB에 프로그램, 입력 파일과 작업 공간이 함께 들어가지 않습니다. {programId} / {fileId}");
        }
    }
}
