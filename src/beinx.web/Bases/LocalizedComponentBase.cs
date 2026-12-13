using Microsoft.AspNetCore.Components;

namespace beinx.web.Bases;

public abstract class LocalizedComponentBase : ComponentBase
{
    // Rerender even components with no changing parameters, keeping their edit state.
    [CascadingParameter(Name = "Language")]
    public string Language { get; set; } = "en";
}
