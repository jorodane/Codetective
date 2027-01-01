using Codetective.Interaction;
using UnityEngine;

namespace Codetective.Gameplay
{
    internal sealed partial class ClinicItem
    {
        private static readonly Color Blue = new Color(0.10f, 0.24f, 0.39f);
        private static readonly Color Rust = new Color(0.71f, 0.19f, 0.09f);

        private void BuildRoomProp(ClinicProp gift, ItemCarryController carry, Font font)
        {
            if (!ClinicPropModels.TryAttach(transform, gift.shape.ToString()))
            {
                BuildSample(carry, font, gift.title);
                return;
            }

            // Printed copy comes from the profile. Dimensions are millimetres on the model.
            void Print(string text, float width, float face, float z, Color color, bool back = false,
                float x = 0, float height = 22)
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                AddLabel(carry, font, width * .001f, face * .001f, z * .001f, color, x * .001f, back, height * .001f);
                ink.text = text;
            }

            switch (gift.shape)
            {
                case ClinicPropShape.Notebook:
                    Print(gift.front, 56, 5.8f, 14, Blue, height: 16);
                    Print(gift.back, 82, 5.5f, 0, Ivory, true);
                    break;
                case ClinicPropShape.CardSleeve:
                    Print(gift.front, 64, .26f, 0, Blue);
                    Print(gift.back, 78, .26f, 0, Blue, true);
                    break;
                case ClinicPropShape.HandWarmer:
                    Print(gift.front, 44, 7, 0, Ivory, x: -12);
                    Print(gift.back, 44, 7, 0, Ivory, true, -12);
                    break;
                case ClinicPropShape.LunchBox:
                    Print(gift.front, 74, 19.1f, 4, Green, height: 18);
                    Print(gift.back, 100, 34, 0, Dark, true);
                    break;
                case ClinicPropShape.PaperBoat:
                    Print(gift.front, 92, 2.15f, -9, Blue, height: 17);
                    Print(gift.back, 85, 2.15f, -9, Rust, true, height: 17);
                    break;
                case ClinicPropShape.Mitten:
                    Print(gift.front, 55, 1.2f, 12, Ivory);
                    Print(gift.back, 55, 1.2f, 12, Ivory, true);
                    break;
                case ClinicPropShape.Tickets:
                    foreach (float x in new[] { -42f, 42f })
                    {
                        Print(gift.front, 64, 1, 20, Ivory, x: x, height: 16);
                        Print("초 대 권", 62, 1, -5, Green, x: x, height: 15);
                        Print(gift.back, 62, 1, -5, Blue, true, x, 15);
                    }
                    break;
                case ClinicPropShape.Coaster:
                    Print(gift.front, 94, 3.5f, 0, Ivory);
                    Print(gift.back, 94, 3.5f, 0, Ivory, true);
                    break;
                case ClinicPropShape.Recipe:
                    Print(gift.front, 141, 1.2f, 20, Blue);
                    Print(gift.back, 141, 1.2f, 0, Blue, true);
                    break;
            }
        }
    }
}
