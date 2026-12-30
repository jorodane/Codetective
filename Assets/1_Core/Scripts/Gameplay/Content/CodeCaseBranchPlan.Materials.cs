using System;
using System.Collections.Generic;
using System.Linq;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    public sealed partial class CodeCaseBranchPlan
    {
        public TextTranslation ObjectTranslation(CaseObject item, CommandLocale language)
        {
            if (string.IsNullOrWhiteSpace(item.labelKey)) return null;
            string locale = language == CommandLocale.Korean ? "ko" : "en";
            return document.translations?.FirstOrDefault(t => t?.key == item.labelKey &&
                string.Equals(t.language?.Trim(), locale, StringComparison.OrdinalIgnoreCase));
        }

        // The key belongs to the case. Editing a caption never renames an entity or a player binding.
        public void SetObjectTranslation(CaseObject item, CommandLocale language, string text)
        {
            var row = ObjectTranslation(item, language);
            var rows = document.translations ?? Array.Empty<TextTranslation>();
            if (string.IsNullOrWhiteSpace(text))
            {
                if (row != null) document.translations = rows.Where(t => t != row).ToArray();
                return;
            }
            if (row == null)
            {
                if (string.IsNullOrWhiteSpace(item.labelKey))
                {
                    string key = document.id + "." + item.id + ".name";
                    string available = key;
                    for (int suffix = 2; rows.Any(t => t?.key == available) ||
                        document.objects.Any(o => o?.labelKey == available); suffix++)
                        available = key + "." + suffix;
                    item.labelKey = available;
                }
                row = new TextTranslation { key = item.labelKey, language = language == CommandLocale.Korean ? "ko" : "en" };
                document.translations = rows.Append(row).ToArray();
            }
            row.text = text;
        }

        public void SetObjectCommandName(CaseObject item, CommandLocale locale, string name)
        {
            name = (name ?? "").Trim();
            if (name.Length > 0)
            {
                if (!CommandVocabulary.ValidObjectName(name))
                    throw new CommandException("명령어 이름은 공백과 예약어 없이 문자 또는 _로 시작하세요.");
                if (document.objects.Any(o => o != null && o != item &&
                    (o.id == name || o.names?.Any(n => n?.name == name) == true)) ||
                    catalog.Entities.Values.Any(e => e.Id != item.id && e.AllNames.Contains(name)))
                    throw new CommandException("다른 자료에서 사용 중인 명령어 이름입니다. " + name);
            }
            var names = item.names ?? Array.Empty<LocalizedCommandName>();
            var current = names.FirstOrDefault(n => n?.language == locale && !string.IsNullOrWhiteSpace(n.name));
            if (current == null)
            {
                if (name.Length > 0) item.names = names.Append(new LocalizedCommandName(locale, name)).ToArray();
            }
            else if (name.Length == 0 && string.IsNullOrEmpty(current.description))
                item.names = names.Where(n => n != current).ToArray();
            else current.name = name;
        }

        public RecordingPlayback PreviewRecording(CaseObject tape)
        {
            // Other cards and recordings in a work in progress may still be incomplete.
            var preview = new KernelRuntime { Language = CommandLocale.Korean };
            preview.Texts.Install(document.translations);
            foreach (var id in (tape.recording ?? Array.Empty<RecordingSegment>()).Where(s =>
                s?.kind == RecordingPart.Speech && !string.IsNullOrEmpty(s.speakerId)).Select(s => s.speakerId).Distinct())
            {
                var actor = document.objects.Find(o => o?.id == id);
                if (Schema(id)?.Kind != DataKind.Person) continue;
                var speaker = new Entity(id, Label(id), preview.Schemas.Require("Person"));
                var voice = actor?.fields?.LastOrDefault(f => f?.code == "voice")?.value ?? catalog.Entity(id)?.GetValue("voice");
                if (voice?.kind == DataKind.Text) speaker.SetValue("voice", voice);
                preview.Register(speaker, false);
            }
            return preview.CreateRecordingPlayback(tape.id, Label(tape.id), tape.recording);
        }

        public CaseNode[] PhotoResponses(CaseObject photo) => document.nodes
            .Where(n => n?.kind == CaseNodeKind.Command && n.command?.targetId == photo.id && Template(n)?.Code == "inspectPhoto")
            .SelectMany(Responses).OrderByDescending(n => n.priority).ThenBy(n => n.id, StringComparer.Ordinal).ToArray();

        public CaseNode[] PhotoOrigins(CaseObject photo)
        {
            if (!document.UsesActionFlow || Schema(photo.id)?.Kind != DataKind.Photo) return Array.Empty<CaseNode>();
            var grant = document.nodes.FirstOrDefault(n => n?.kind == CaseNodeKind.Command &&
                n.command?.targetId == photo.id && Template(n)?.Code == "inspectPhoto");
            return grant != null ? new[] { grant } : AcquisitionSources(photo.id).ToArray();
        }

        public CaseNode AddPhotoRegion(CaseObject photo, CaseNode source, PhotoRegion region, string scope,
            float x, float y, IEnumerable<CaseNode> occupied)
        {
            if (!region.Valid || !PhotoOrigins(photo).Contains(source))
                throw new CommandException("사진의 획득 경로와 판독 영역을 확인하세요.");
            var grant = source.kind == CaseNodeKind.Command ? source : null;
            var op = Templates(Schema(photo.id)).First(t => t.Code == "inspectPhoto");
            var command = grant?.command ?? new CaseCommand { targetId = photo.id, templateKey = op.Key, code = op.Code,
                dispatchToThread = op.DispatchToThread, minutes = (float)op.Minutes };
            int number = PhotoResponses(photo).Length + 1;
            var response = AddCommandBranch(command, new[] { source }, scope, x, y, occupied, existingGrant: grant);
            response.title = "사진 판독 " + number;
            response.response.photoRegion = region;
            return response;
        }
    }
}
