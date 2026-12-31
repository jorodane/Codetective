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
        public float Mouth { get; private set; }
        public float Emphasis { get; private set; }
        public float Expression { get; private set; }
        public ConsultationEmotion Emotion { get; private set; }

        public void Begin(ConsultationLine line)
        {
            Emotion = line?.emotion ?? ConsultationEmotion.Neutral;
            text = line?.sentence ?? "";
            cursor = 0;
            Mouth = Emphasis = Expression = elapsed = syllable = 0;
        }

        private static float Duration(char c) =>
            char.IsPunctuation(c) ? .26f : char.IsWhiteSpace(c) ? .055f : .135f;

        public void Tick(float delta, float sip)
        {
            float dt = Math.Max(0, delta) * (1 - sip);
            elapsed += dt;
            syllable += dt;
            while (cursor < text.Length && syllable >= Duration(text[cursor]))
                syllable -= Duration(text[cursor++]);

            float open = 0;
            if (cursor < text.Length && char.IsLetterOrDigit(text[cursor]))
            {
                float phase = syllable / Duration(text[cursor]);
                open = (4 * phase * (1 - phase)) * (.56f + (text[cursor] % 7) * .064f);
            }
            Mouth = open * (1 - sip);
            float tail = cursor == text.Length ? Math.Max(0, 1 - syllable / .48f) : 1;
            Expression = Math.Min(1, elapsed / .32f) * tail;
            Emphasis = Expression * (.5f + .5f * (float)Math.Sin(elapsed * 5.8f)) * (1 - sip);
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
