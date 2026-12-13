// Application-layer contract for player progress. GameEntryPoint is the
// only caller of ReportMilestone - see GameEntryPoint.cs wiring notes for
// why (no feature's Application layer raises its own events, so cross-
// feature milestone reporting happens at the composition root, same as
// IExplorationService.SetEncounterCheck / IGalaxyService.SetSectorClearCheck).

using GalacticEmpire.Feature.Progression.Domain;

namespace GalacticEmpire.Feature.Progression.Application
{
    public interface IProgressionService
    {
        // Returns current progress, creating an empty one on first call
        // (get-or-create, same shape as IStationService.EnsureStation).
        ProgressionEntity GetProgress();

        // Marks a milestone complete. Idempotent - safe to call every time
        // the underlying action happens, not just the first time.
        ProgressionEntity ReportMilestone(MilestoneType milestone);

        // Resets progress to zero milestones - called from GameEntryPoint's
        // startup Clear() pass, same pattern as every other repository.
        void ClearProgress();
    }
}
