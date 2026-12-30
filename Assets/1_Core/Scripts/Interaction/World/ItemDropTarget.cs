using System;
using UnityEngine;

namespace Codetective.Interaction
{
    // Only participates in placement hit testing. Ordinary clicks pass through to the room.
    public sealed class ItemDropTarget : MonoBehaviour
    {
        public string Caption { get; set; }
        public Action<HoldableItem> Receive { get; set; }
        public bool CanReceive => isActiveAndEnabled && Receive != null;
    }
}
