// Persists player progress as a ScriptableObject asset. Mirrors
// GalaxyRepositorySO exactly - SerializedScriptableObject (Odin's own base
// class, not plain ScriptableObject) serializes the ProgressionEntity
// record directly, no manual conversion to a separate serializable shape
// needed (Odin handles records and their properties, including
// IReadOnlyCollection<MilestoneType>, itself). Odin Inspector shows live
// milestone state during Play mode.

using GalacticEmpire.Core;
using GalacticEmpire.Feature.Progression.Application;
using GalacticEmpire.Feature.Progression.Domain;
using Sirenix.OdinInspector;
using UnityEngine;

namespace GalacticEmpire.Feature.Progression.Infrastructure
{
    /// <summary>Stores player progress as a Unity asset.</summary>
    [CreateAssetMenu(fileName = "ProgressionRepository", menuName = "GalacticEmpire/Progression/Progression Repository")]
    public sealed class ProgressionRepositorySO : SerializedScriptableObject, IProgressionRepository
    {
        [TitleGroup("Progression State")]
        [ShowInInspector, ReadOnly]
        private ProgressionEntity _progression;

        [TitleGroup("Progression State")]
        [ShowInInspector, ReadOnly, LabelText("Completed")]
        private int CompletedCount => _progression?.CompletedCount ?? 0;

        [TitleGroup("Progression State")]
        [ShowInInspector, ReadOnly, LabelText("Total Milestones")]
        private int TotalCount => ProgressionEntity.TotalMilestoneCount;

        /// <summary>Returns current progress, null if not created yet.</summary>
        public ProgressionEntity Get() => _progression;

        /// <summary>Saves progress after a milestone completes.</summary>
        public void Save(ProgressionEntity progression)
        {
            _progression = progression;
            GELogger.Info(LogCategory.Progression,
                $"Progression saved: {progression.CompletedCount}/{ProgressionEntity.TotalMilestoneCount} milestones.");
        }

        /// <summary>True if progress has been created already.</summary>
        public bool HasProgression() => _progression != null;

        /// <summary>Removes saved progress - resets state at game start.</summary>
        public void Clear()
        {
            _progression = null;
        }

        [TitleGroup("Debug")]
        [Button("Reset Progress", ButtonSizes.Medium), GUIColor(1f, 0.4f, 0.4f)]
        [ShowIf("HasProgression")]
        private void ResetProgress()
        {
            Clear();
            GELogger.Warning(LogCategory.Progression, "Progression reset.");
        }
    }
}
