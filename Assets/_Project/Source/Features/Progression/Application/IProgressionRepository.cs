// Persistence contract for player progress. Unlike MissionRepository
// (in-memory only, Exploration's deliberate gap), progress must survive
// across Editor Play sessions and eventually a real build - same shape as
// IGalaxyRepository/IFleetRepository/IStationRepository, all backed by a
// ScriptableObject in Infrastructure (see ProgressionRepositorySO).
// Only one ProgressionEntity exists per game, same "one aggregate, get or
// create" shape as Galaxy/Station.

using GalacticEmpire.Feature.Progression.Domain;

namespace GalacticEmpire.Feature.Progression.Application
{
    public interface IProgressionRepository
    {
        // Returns the current progress, null if none has been created yet
        ProgressionEntity Get();

        // Saves progress after a milestone completes
        void Save(ProgressionEntity progression);

        // True if progress has been created already
        bool HasProgression();

        // Removes saved progress - used to reset state at game start so
        // Editor Play sessions always start from zero milestones, same
        // pattern as IGalaxyRepository.Clear()/IStationRepository.Clear()
        void Clear();
    }
}
