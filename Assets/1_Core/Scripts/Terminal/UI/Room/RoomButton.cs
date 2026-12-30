using System;
using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Room
{
    public sealed class RoomButton : Button
    {
        private Text caption;
        public static RoomButton Attach(RectTransform rect, Text label, RoomFinish style, Action action)
        {
            RoomSurface face = rect.gameObject.AddComponent<RoomSurface>();
            var button = rect.gameObject.AddComponent<RoomButton>();
            button.transition = Transition.None;
            button.targetGraphic = face;
            button.caption = label;
            button.SetFinish(style);
            button.onClick.AddListener(() => action());
            return button;
        }

        public void SetFinish(RoomFinish style)
        {
            ((RoomSurface)targetGraphic).SetFinish(style);
            caption.color = style switch
            {
                RoomFinish.PaperKey or RoomFinish.BrassKey => RoomSurface.Ink,
                RoomFinish.Clue => RoomSurface.Brass,
                _ => RoomSurface.Ivory
            };
        }

        protected override void DoStateTransition(SelectionState state, bool instant)
        {
            if (targetGraphic == null || !(targetGraphic is RoomSurface surface)) return;
            surface.Highlight(state != SelectionState.Normal && state != SelectionState.Disabled, state == SelectionState.Pressed);
            if (caption != null) caption.canvasRenderer.SetAlpha(state == SelectionState.Disabled ? 0.62f : 1f);
        }
    }
}
