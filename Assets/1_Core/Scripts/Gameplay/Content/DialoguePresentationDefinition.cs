using System;
using System.Linq;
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
        [Tooltip("Reusable, room-wide consultation animations. Dialogue nodes choose one by its stable ID.")]
        public ConsultationMotionAsset[] motions = Array.Empty<ConsultationMotionAsset>();

        public ConsultationMotionAsset Motion(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            var matches = (motions ?? Array.Empty<ConsultationMotionAsset>()).Where(motion => motion != null && motion.motionId == id).Distinct().ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }
    }
    [Serializable] public sealed class DialoguePlacement
    {
        public string angleId;
        public Vector2 size = new Vector2(560, 216);
    }
}
