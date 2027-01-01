using System;
using Codetective.Operations;
using UnityEngine;

namespace Codetective.Gameplay
{
    // One clock per seated visitor. A line change, a gift or a sip never
    // consumes the investigation's random stream or advances the consultation.
    internal sealed class VisitorActing
    {
        private readonly VisitorRoutine routine;
        private readonly VisitorGesture focused, familiar;
        private readonly VisitorGesture[] talking, idle, listening;
        private readonly float intensity, pause;
        private int talkIndex, idleIndex, listenIndex, phrase;
        private bool returning, expectsReply, resting, listenNext, still;
        private float attention, ease, signature, lineTime, actionTime, nextAction;
        private VisitorGesture accent, action, offer;
        private float offerTime;
        private bool habit;

        public VisitorActing(VisitorRoutine routine)
        {
            this.routine = routine;
            var library = routine.library;
            focused = VisitorGesture.Find(library.seats, routine.focused.id);
            familiar = VisitorGesture.Find(library.seats, routine.familiar.id);
            intensity = Mathf.Clamp(routine.intensity, .5f, 1.3f);
            pause = Mathf.Clamp(routine.pauseBetweenActions, 1, 8);
            idle = Resolve(library.idle, routine.idle);
            listening = Resolve(library.listening, routine.listening);
            var common = Resolve(library.speaking, routine.speaking);
            // A null entry is the character's original procedural habit.
            var sequence = new System.Collections.Generic.List<VisitorGesture> { null };
            var personal = routine.personal ?? Array.Empty<VisitorGesture>();
            int n = 0;
            for (int i = 0; i < common.Length || n < personal.Length; i++)
            {
                if (n < personal.Length && (i % 2 == 0 || i >= common.Length))
                {
                    var entry = personal[n++];
                    if (entry != null && !entry.cueOnly && entry.HasPose) sequence.Add(entry);
                }
                if (i < common.Length) sequence.Add(common[i]);
            }
            talking = sequence.ToArray();
        }

        private static VisitorGesture[] Resolve(VisitorGesture[] pool, VisitorActionRef[] choices)
        {
            if (choices == null) return Array.Empty<VisitorGesture>();
            var result = new System.Collections.Generic.List<VisitorGesture>();
            foreach (var slot in choices)
            {
                var found = VisitorGesture.Find(pool, slot.id);
                if (found != null && !found.cueOnly && !result.Contains(found)) result.Add(found);
            }
            return result.ToArray();
        }

        public void StartVisit(int earlierVisits, int heardLines)
        {
            returning = earlierVisits > 0;
            ease = returning ? 1 : 0;
            talkIndex = (earlierVisits * 2 + heardLines) % talking.Length;
            idleIndex = earlierVisits + heardLines;
            listenIndex = earlierVisits * 2 + heardLines;
        }

        public void Begin(ConsultationLine line)
        {
            expectsReply = line?.ResponseCount > 0;
            listenNext = expectsReply;
            still = line == null || line.gestureId == "still";
            accent = still ? null : routine.library.Expression(line.emotion);
            phrase = 0;
            lineTime = actionTime = 0;
            resting = false;
            offer = null;
            if (still) { habit = false; action = null; return; }
            if (line.gestureId == "habit") { habit = true; action = null; }
            else if (routine.SpeechGesture(line.gestureId) is VisitorGesture cue) { action = cue; habit = false; }
            else NextSpeech();
        }

        private void NextSpeech()
        {
            var previous = action;
            bool wasHabit = habit;
            action = talking[talkIndex++ % talking.Length];
            if (talking.Length > 1 && action == previous && (action != null || wasHabit))
                action = talking[talkIndex++ % talking.Length];
            habit = action == null;
            actionTime = 0;
        }

        public void Respond(bool accepted, bool coffee)
        {
            offer = routine.library.Offer(accepted, coffee);
            offerTime = 0;
        }

        private void NextRest()
        {
            var group = listenNext ? listening : idle;
            if (group.Length != 0)
                action = group[(listenNext ? listenIndex++ : idleIndex++) % group.Length];
            else action = null;
            listenNext = !listenNext;
            actionTime = 0;
            nextAction = (action?.duration ?? 0) + pause * (expectsReply ? .72f : 1);
        }

        public void Tick(VisitorSpeech voice, float dt, bool responding)
        {
            if (responding)
            {
                offerTime += dt;
                return;
            }
            signature = Mathf.MoveTowards(signature, habit ? 1 : 0, dt / .42f);
            lineTime += dt;
            actionTime += dt;
            // Only settle in after the opening so a new arrival is recognizable.
            bool leanIn = expectsReply || voice.Emotion == ConsultationEmotion.Curious || voice.Emotion == ConsultationEmotion.Firm;
            bool relax = !leanIn && (returning || voice.Emotion == ConsultationEmotion.Warm || lineTime > 7);
            attention = Mathf.MoveTowards(attention, leanIn && lineTime > .7f ? 1 : 0, dt / 1.2f);
            ease = Mathf.MoveTowards(ease, relax && lineTime > .5f ? 1 : 0, dt / 1.65f);

            if (voice.Finished)
            {
                if (!resting)
                {
                    resting = true;
                    habit = false;
                    // Finish the gesture instead of stopping it mid-arc.
                    nextAction = Mathf.Max(actionTime, action?.duration ?? 0) + (expectsReply ? .32f : .86f);
                }
                if (actionTime >= nextAction) NextRest();
            }
            else if (!still && voice.PhraseIndex != phrase)
            {
                phrase = voice.PhraseIndex;
                // A run of short sentences should never look like a metronome.
                if (habit || actionTime > (action?.duration ?? 0) + .14f) NextSpeech();
            }
        }

        public float HabitWeight(bool responding) => habit && !responding ? 1 : 0;
        public string CurrentId(bool responding)
        {
            if (responding) return offer != null && offerTime < offer.duration ? offer.id : null;
            return habit ? "habit" : action != null && actionTime < action.duration ? action.id : null;
        }

        public void Compose(ref VisitorPose pose, float strength, bool responding)
        {
            // The two hands of the signature gesture need their original relation.
            float seats = strength * (1 - .78f * signature);
            pose.Seat(familiar, Mathf.SmoothStep(0, 1, ease) * seats);
            pose.Seat(focused, Mathf.SmoothStep(0, 1, attention) * seats);
            if (responding) pose.Layer(offer, offerTime, strength);
            else
            {
                pose.Layer(accent, lineTime, strength);
                pose.Layer(action, actionTime, intensity * strength);
            }
        }
    }
}
