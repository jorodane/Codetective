using UnityEngine;
using UnityEngine.UI;

namespace Codetective.Terminal
{
    // Keep uGUI navigation, click and submit behavior. Highlight the mesh itself
    // so keyboard focus remains legible on a dim monitor or a dark room overlay.
    public class ConsoleButton : Button
    {
        public Text Caption { get; set; }

        protected override void DoStateTransition(SelectionState state, bool instant)
        {
            base.DoStateTransition(state, instant);
            if (transition == Transition.None || !(targetGraphic is ConsoleSurface surface)) return;
            surface.Show(state switch
            {
                SelectionState.Disabled => ConsoleSurface.Response.Disabled,
                SelectionState.Highlighted => ConsoleSurface.Response.Hover,
                SelectionState.Selected => ConsoleSurface.Response.Focus,
                SelectionState.Pressed => ConsoleSurface.Response.Press,
                _ => ConsoleSurface.Response.Rest
            });
            if (Caption != null) Caption.canvasRenderer.SetAlpha(state == SelectionState.Disabled ? 0.56f : 1);
        }
    }
}
