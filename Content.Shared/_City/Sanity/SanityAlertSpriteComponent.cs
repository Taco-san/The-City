namespace Content.Shared._City.Sanity;

/// <summary>
/// Marks the client alert view entity used to render a signed Sanity (SP) counter in the HUD alerts bar.
/// Defined in Shared so both server and client can load its prototype.
/// </summary>
[RegisterComponent]
public sealed partial class SanityAlertSpriteComponent : Component
{
    /// <summary>
    /// Horizontal spacing in pixels between rendered glyph layers.
    /// </summary>
    [DataField]
    public int GlyphPitch = 6;

    /// <summary>
    /// Ordered sprite layer map keys used to render the signed SP value (up to 3 characters: sign + 2 digits).
    /// </summary>
    [DataField]
    public List<string> GlyphLayers = new() { "glyph0", "glyph1", "glyph2" };
}
