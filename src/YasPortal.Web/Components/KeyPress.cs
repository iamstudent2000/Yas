using Microsoft.AspNetCore.Components.Web;

namespace YasPortal.Web.Components;

// Small helper for clickable cards and headings: they work with the keyboard too (Tab to reach, Enter or Space to open).
public static class KeyPress
{
    // True when the key pressed should act like a click on the focused card or heading (Enter or Space).
    public static bool Activates(KeyboardEventArgs e) => e.Key is "Enter" or " ";
}
