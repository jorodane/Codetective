using System;
using System.Collections.Generic;
using System.Linq;

namespace Codetective.Operations
{
    public enum ConsultationExchange { None, FromGuest, ToGuest, Keepsake }

    [Serializable]
    public sealed class ConsultationReaction
    {
        public string trigger = "", sentence = "";
        public ConsultationReaction Copy() => (ConsultationReaction)MemberwiseClone();
    }

    [Serializable]
    public sealed class ConsultationResponseRoute
    {
        // Empty inherits the line's ordinary next route. An explicit end
        // allows a choice to finish the session instead of taking that route.
        public string nextLineId = "";
        public bool endConsultation;
        public ConsultationExchange exchange;
        public string itemId = "", remember = "";
        public bool ChangesStory => exchange != ConsultationExchange.None || !string.IsNullOrWhiteSpace(remember);
        public ConsultationResponseRoute Copy() => (ConsultationResponseRoute)MemberwiseClone();
    }

    /// <summary>Shared playback/validation for appointments and random episodes.
    /// Existing assets without an entry ID are ordinary sequential dialogue.</summary>
    public static class ConsultationFlow
    {
        public static ConsultationResponseRoute Route(ConsultationLine line, int index) =>
            index >= 0 && index < (line?.responseRoutes?.Length ?? 0) ? line.responseRoutes[index] : null;

        public static bool ValidResponses(ConsultationLine line) => line.responses == null ||
            !line.responses.Any(string.IsNullOrWhiteSpace);

        private static int Index(ConsultationLine[] lines, string id)
        {
            if (string.IsNullOrEmpty(id)) return lines.Length;
            int index = Array.FindIndex(lines, line => line.id == id);
            if (index < 0) throw new CommandException("연결된 상담 대사가 없습니다: " + id);
            return index;
        }

        public static int Entry(ConsultationLine[] lines, string entryId) =>
            string.IsNullOrEmpty(entryId) ? 0 : Index(lines, entryId);

        public static int Next(ConsultationLine[] lines, string entryId, int cursor, int response = -1)
        {
            if (cursor < 0 || cursor >= lines.Length) return lines.Length;
            if (string.IsNullOrEmpty(entryId)) return Math.Min(cursor + 1, lines.Length);
            ConsultationLine line = lines[cursor];
            ConsultationResponseRoute[] routes = line.responseRoutes ?? Array.Empty<ConsultationResponseRoute>();
            ConsultationResponseRoute choice = response >= 0 && response < routes.Length ? routes[response] : null;
            if (choice?.endConsultation == true) return lines.Length;
            return Index(lines, !string.IsNullOrEmpty(choice?.nextLineId) ? choice.nextLineId : line.nextLineId);
        }

        public static void Validate(ConsultationLine[] lines, string entryId)
        {
            if (lines == null || lines.Any(line => line == null || !ValidResponses(line)))
                throw new CommandException("상담 대사와 응답 선택지를 확인하세요.");
            foreach (var line in lines)
            {
                var reactions = line.reactions ?? Array.Empty<ConsultationReaction>();
                if (reactions.Any(r => r == null || string.IsNullOrWhiteSpace(r.trigger) || string.IsNullOrWhiteSpace(r.sentence)) ||
                    reactions.Select(r => r.trigger).Distinct().Count() != reactions.Length)
                    throw new CommandException("기억에 따른 대사와 중복된 조건을 확인하세요. " + line.id);
                var routes = line.responseRoutes ?? Array.Empty<ConsultationResponseRoute>();
                if (routes.Any(r => r?.ChangesStory == true) && routes.Length != line.ResponseCount)
                    throw new CommandException("응답과 선택 결과 수가 맞지 않습니다: " + line.id);
                foreach (var route in routes)
                    if (route != null && (!Enum.IsDefined(typeof(ConsultationExchange), route.exchange) ||
                        route.exchange != ConsultationExchange.None && !CommandParser.IsIdentifier(route.itemId)))
                        throw new CommandException("응답에 주고받을 물건을 지정하세요: " + line.id);
                if (routes.Length > 0 && routes.All(r => r != null && r.exchange != ConsultationExchange.None))
                    throw new CommandException("물건 없이도 진행할 수 있는 응답이 하나 이상 필요합니다: " + line.id);
            }
            if (string.IsNullOrEmpty(entryId)) return;
            if (lines.Length == 0 || lines.Any(line => !CommandParser.IsIdentifier(line.id) || string.IsNullOrWhiteSpace(line.sentence)) ||
                lines.Select(line => line.id).Distinct(StringComparer.Ordinal).Count() != lines.Length)
                throw new CommandException("상담 대사의 ID와 내용을 확인하세요.");
            foreach (ConsultationLine line in lines)
            {
                Index(lines, line.nextLineId);
                ConsultationResponseRoute[] routes = line.responseRoutes ?? Array.Empty<ConsultationResponseRoute>();
                if (routes.Length != 0 && routes.Length != line.ResponseCount)
                    throw new CommandException("응답 선택지와 분기 수가 맞지 않습니다: " + line.id);
                foreach (ConsultationResponseRoute route in routes)
                {
                    if (route == null) continue;
                    if (route.endConsultation && !string.IsNullOrEmpty(route.nextLineId))
                        throw new CommandException("응답의 다음 대사와 상담 종료 중 하나만 지정하세요: " + line.id);
                    Index(lines, route.nextLineId);
                }
            }
            var visited = new HashSet<int>();
            var visiting = new HashSet<int>();
            void Visit(int index)
            {
                if (index == lines.Length || visited.Contains(index)) return;
                if (!visiting.Add(index)) throw new CommandException("상담 분기가 순환합니다: " + lines[index].id);
                if (lines[index].ResponseCount == 0) Visit(Next(lines, entryId, index));
                else for (int i = 0; i < lines[index].ResponseCount; i++) Visit(Next(lines, entryId, index, i));
                visiting.Remove(index);
                visited.Add(index);
            }
            Visit(Entry(lines, entryId));
            if (visited.Count != lines.Length)
                throw new CommandException("상담 시작점에서 이어지지 않는 대사가 있습니다.");
        }
    }

    [Serializable]
    public sealed class ConsultationEpisode
    {
        public string id;
        public string entryLineId = "";
        public ConsultationLine[] lines = Array.Empty<ConsultationLine>();
        public ConsultationEpisode Copy() => new ConsultationEpisode { id = id, entryLineId = entryLineId, lines = lines.Select(line => line.Copy()).ToArray() };
    }

    public sealed partial class KernelRuntime
    {
        private readonly Dictionary<string, ConsultationEpisode[]> consultationPools = new Dictionary<string, ConsultationEpisode[]>(StringComparer.Ordinal);
        private int consultationSeed = Guid.NewGuid().GetHashCode() | 1;
        private ConsultationLine[] activeEpisodeLines;

        public void RegisterConsultationPool(string id, ConsultationEpisode[] episodes)
        {
            if (!CommandParser.IsIdentifier(id) || consultationPools.ContainsKey(id) || episodes == null || episodes.Length == 0 ||
                episodes.Any(episode => episode == null || !CommandParser.IsIdentifier(episode.id) || episode.lines == null || episode.lines.Length == 0 ||
                    episode.lines.Any(line => line == null || string.IsNullOrWhiteSpace(line.sentence) ||
                        !string.IsNullOrWhiteSpace(line.keyword) || !string.IsNullOrWhiteSpace(line.fact) ||
                        !ConsultationFlow.ValidResponses(line) || line.responseRoutes?.Any(r => r?.ChangesStory == true) == true)) ||
                episodes.Select(episode => episode.id).Distinct(StringComparer.Ordinal).Count() != episodes.Length)
                throw new CommandException("일상 상담의 에피소드와 응답을 확인하세요: " + id);
            foreach (ConsultationEpisode episode in episodes) ConsultationFlow.Validate(episode.lines, episode.entryLineId);
            consultationPools.Add(id, episodes.Select(episode => episode.Copy()).ToArray());
        }

        private void SelectVisitEpisode(AppointmentProgress visit, PatientAppointment definition)
        {
            activeEpisodeLines = null;
            if (string.IsNullOrEmpty(definition.episodePoolId)) return;
            ConsultationEpisode[] episodes = consultationPools[definition.episodePoolId];
            int seed = consultationSeed;
            foreach (char character in visit.id) seed = unchecked(seed * 31 + character);
            ConsultationEpisode selected = EpisodeFor(visit) ?? episodes[new Random(unchecked(seed * 31 + Day)).Next(episodes.Length)];
            visit.episodeId = selected.id;
            visit.lineCount = selected.lines.Length;
            BindVisitEpisode(visit, selected);
        }

        private void BindVisitEpisode(AppointmentProgress visit, ConsultationEpisode episode)
        {
            activeEpisodeLines = episode.lines.Select(line => line.Copy()).ToArray();
            foreach (ConsultationLine line in activeEpisodeLines)
            {
                line.profileId = visit.profileId;
                line.speaker = visit.patientName;
            }
        }

        private ConsultationEpisode EpisodeFor(AppointmentProgress visit)
        {
            if (string.IsNullOrEmpty(visit.episodeId) || !appointmentDefinitions.TryGetValue(visit.id, out PatientAppointment definition) ||
                string.IsNullOrEmpty(definition.episodePoolId) || !consultationPools.TryGetValue(definition.episodePoolId, out ConsultationEpisode[] episodes))
                return null;
            return episodes.FirstOrDefault(episode => episode.id == visit.episodeId);
        }
    }
}
