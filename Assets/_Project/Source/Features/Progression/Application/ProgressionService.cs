// Handles progress use cases - get-or-create (same shape as
// IStationService.EnsureStation/IGalaxyService.GetGalaxy) and milestone
// reporting. GameEntryPoint is the only caller of ReportMilestone - see
// IProgressionService.cs for why.

using GalacticEmpire.Core;
using GalacticEmpire.Feature.Progression.Domain;

namespace GalacticEmpire.Feature.Progression.Application
{
    /// <summary>Executes progression use cases - get-or-create, milestone reporting.</summary>
    public sealed class ProgressionService : IProgressionService
    {
        private readonly IProgressionRepository _progressionRepository;

        public ProgressionService(IProgressionRepository progressionRepository)
        {
            _progressionRepository = progressionRepository;
        }

        /// <summary>Returns current progress, creating an empty one on first call.</summary>
        public ProgressionEntity GetProgress()
        {
            if (_progressionRepository.HasProgression())
                return _progressionRepository.Get();

            var progression = ProgressionEntity.CreateEmpty();
            _progressionRepository.Save(progression);
            return progression;
        }

        /// <summary>
        /// Marks a milestone complete. Idempotent - ProgressionEntity.Complete
        /// already no-ops on a repeat, so this never checks IsCompleted first;
        /// it still only logs and re-saves when the milestone actually changed,
        /// to avoid a log line (and a repository write) on every repeat call.
        /// </summary>
        public ProgressionEntity ReportMilestone(MilestoneType milestone)
        {
            var current = GetProgress();

            if (current.IsCompleted(milestone))
                return current;

            var updated = current.Complete(milestone);
            _progressionRepository.Save(updated);

            GELogger.Info(LogCategory.Progression, $"Milestone completed: {milestone}");
            return updated;
        }

        /// <summary>Removes saved progress - resets state at game start.</summary>
        public void ClearProgress()
        {
            _progressionRepository.Clear();
        }
    }
}
