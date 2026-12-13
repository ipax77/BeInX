using Microsoft.AspNetCore.Components.Forms;

namespace beinx.web.Forms;

// InputBase notifies the EditContext synchronously. Distinguish typing from
// selections and code-list changes without changing validation semantics.
internal static class DraftInput
{
    internal static void Apply(EditContext context, Action update)
    {
        context.Properties[typeof(DraftInput)] = true;
        try { update(); }
        finally { context.Properties.Remove(typeof(DraftInput)); }
    }

    internal static bool IsTyping(EditContext context) => context.Properties.TryGetValue(typeof(DraftInput), out _);
}
