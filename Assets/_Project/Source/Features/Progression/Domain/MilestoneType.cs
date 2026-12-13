// One milestone per first-time player action that matters for a guided
// start (VISION.md Stage 1e). Each is reported once, from GameEntryPoint,
// the only place that already sees every feature's events - see
// ProgressionService.Complete for why this stays a flat set rather than an
// ordered sequence.

namespace GalacticEmpire.Feature.Progression.Domain
{
    public enum MilestoneType
    {
        FirstDispatch,          // sent a fleet to a sector for the first time
        FirstDiscovery,         // a fleet reached an undiscovered sector
        FirstBattleWon,         // won a real-time encounter against an NPC garrison
        FirstClaim,             // claimed a sector (Stage 1d)
        FirstShipBuilt,         // built a new fleet from a blueprint
        FirstModuleInstalled    // installed a module into a ship slot (Stage 1c)
    }
}
