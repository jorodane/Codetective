using System;
using UnityEngine;

namespace Codetective.Gameplay
{
    [CreateAssetMenu(menuName = "Codetective/Story/Dialogue Presentation", fileName = "DialoguePresentation")]
    public sealed class DialoguePresentationDefinition : ScriptableObject
    {
        public AudioClip[] acknowledgements = Array.Empty<AudioClip>();
        public DialoguePlacement[] placements = Array.Empty<DialoguePlacement>();
        [Tooltip("Automatic adapts columns to the answer text. List uses one column; Grid wraps answers in rows.")]
        public ConsultationResponseArrangement responseArrangement = ConsultationResponseArrangement.Automatic;
    }
    [Serializable] public sealed class DialoguePlacement
    {
        public string angleId;
        public Vector2 size = new Vector2(560, 216);
    }
}
