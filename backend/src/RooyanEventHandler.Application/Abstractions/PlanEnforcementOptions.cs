namespace RooyanEventHandler.Application.Abstractions;

/// <summary>
/// Master switch for subscription/plan enforcement (owner decision).
/// OFF (default) = the whole limitation system is dormant: gates and the
/// lifecycle worker behave exactly like the pre-plan code (no behavior change).
/// Flip the single boolean (<c>Plans:EnforcementEnabled = true</c>) to activate.
/// </summary>
public sealed class PlanEnforcementOptions
{
    /// <summary>When false, all subscription gates and the lifecycle worker are no-ops.</summary>
    public bool EnforcementEnabled { get; set; }
}
