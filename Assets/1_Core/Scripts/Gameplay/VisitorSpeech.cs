using System;
using Codetective.Operations;

namespace Codetective.Gameplay
{
    // Silent delivery. Step through the displayed version of the sentence once.
    // Only a dialogue change restarts speech, even if a line awaits a reply.
    internal sealed class VisitorSpeech
    {
        private string text = "";
        private int cursor;
        private float syllable, elapsed;
        private bool boundary;
        public float SentencePause { get; set; } = .26f;
        public int PhraseIndex { get; private set; }
        public float PhraseTime { get; private set; }
        public float Delivery { get; private set; }
        public bool Finished => cursor == text.Length && Expression <= 0;
        public float Mouth { get; private set; }
        public float Emphasis { get; private set; }
        public float Expression { get; private set; }
        public ConsultationEmotion Emotion { get; private set; }

        public void Begin(ConsultationLine line)
        {
            Emotion = line?.emotion ?? ConsultationEmotion.Neutral;
            text = line?.sentence ?? "";
            cursor = 0;
            PhraseIndex = 0;
            boundary = false;
            Mouth = Emphasis = Expression = elapsed = syllable = PhraseTime = Delivery = 0;
        }

        private static bool Stop(char c) => c == '.' || c == '?' || c == '!' || c == '…';

        private float Duration(char c)
        {
            float pause = SentencePause > 0 ? SentencePause : .26f;
            if (Stop(c)) return c == '…' ? pause * 1.4f : pause;
            return char.IsPunctuation(c) ? pause * .56f : char.IsWhiteSpace(c) ? .055f : .135f;
        }

        public void Tick(float delta, float sip)
        {
            float dt = Math.Max(0, delta) * (1 - sip);
            elapsed += dt;
            PhraseTime += dt;
            syllable += dt;
            while (cursor < text.Length && syllable >= Duration(text[cursor]))
            {
                char current = text[cursor++];
                syllable -= Duration(current);
                boundary |= Stop(current);
                if (boundary && cursor < text.Length && char.IsLetterOrDigit(text[cursor]))
                {
                    PhraseIndex++;
                    PhraseTime = syllable;
                    boundary = false;
                }
            }

            float open = 0;
            if (cursor < text.Length && char.IsLetterOrDigit(text[cursor]))
            {
                float phase = syllable / Duration(text[cursor]);
                open = (4 * phase * (1 - phase)) * (.56f + (text[cursor] % 7) * .064f);
            }
            Mouth = open * (1 - sip);
            float tail = cursor == text.Length ? Math.Max(0, 1 - syllable / .48f) : 1;
            Expression = Math.Min(1, elapsed / .32f) * tail;
            // Set the hand back down during a full stop. In particular, a
            // short "네." should not jump to the start of the next gesture.
            float release = boundary ? 0 : cursor < text.Length && Stop(text[cursor])
                ? Math.Max(0, 1 - syllable / Duration(text[cursor])) : 1;
            Delivery = Expression * release * (1 - sip);
            Emphasis = Delivery * (.5f + .5f * (float)Math.Sin(PhraseTime * 5.8f));
        }

        public static float Offset(string channel, ConsultationEmotion mood, float amount, float mouth)
        {
            bool worried = mood == ConsultationEmotion.Worried;
            bool smile = mood == ConsultationEmotion.Warm;
            bool curious = mood == ConsultationEmotion.Curious;
            bool firm = mood == ConsultationEmotion.Firm;
            switch (channel)
            {
                case "clinicspeak": return mouth * 100;
                case "lips_size": return mouth * 24;
                case "mouth_width": return (smile ? 28 : 0) * amount - mouth * 12;
                case "mouthcorners_height": return (smile ? 77 : worried ? -42 : firm ? -26 : 0) * amount;
                case "brows_angle": return (worried ? 58 : firm ? -50 : 0) * amount;
                case "brows_height": return (curious ? 55 : smile ? 21 : firm ? -19 : 0) * amount;
                case "eyes_size": return (curious ? 32 : smile ? -21 : mood == ConsultationEmotion.Pensive ? -33 : 0) * amount;
                default: return 0;
            }
        }
    }
}
