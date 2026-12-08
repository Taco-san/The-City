using Content.Shared.CCVar;
using Robust.Shared.Configuration;

namespace Content.Server._City.Info;

/// <summary>
/// Overrides rules CVars for The-City so the rules accept button has no wait timer during testing.
/// </summary>
public sealed partial class CityRulesSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;

    /// <inheritdoc />
    public override void Initialize()
    {
        base.Initialize();
        _cfg.OverrideDefault(CCVars.RulesWaitTime, 0f);
    }
}
