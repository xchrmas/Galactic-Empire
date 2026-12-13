// Aggregate root for player progress. Immutable sealed record, same shape
// as every other Domain entity in the project (MissionEntity, SectorEntity,
// etc) - Complete() returns a new instance rather than mutating in place.
//
// Deliberately a flat set, not an ordered sequence or a counter: milestones
// don't depend on each other (a player could in theory install a module
// before ever dispatching a fleet, if blueprints ship pre-slotted ships -
// nothing in Fleet.Domain prevents that), so there's no "current step" to
// track, only "which of these six has happened at least once". Idempotent
// by construction - completing an already-completed milestone returns an
// equal instance, not an error, since GameEntryPoint has no way to know in
// advance whether a given report is the first.
//
// Uses plain IReadOnlyCollection<T>/HashSet<T> (System.Collections.Generic),
// not System.Collections.Immutable - matches the project's existing Domain
// convention (FleetEntity.Ships is IReadOnlyList<T> over a regular List<T>,
// not an immutable collection type). IReadOnlySet<T> itself is NOT used -
// it requires .NET Standard 2.1+/.NET 5+, and this project compiles against
// an older target (same constraint that already ruled out
// System.Collections.Immutable here). IReadOnlyCollection<T> plus a
// Contains() helper below gives the same read-only, set-membership-testing
// surface the callers actually need. Complete() still never mutates the
// existing set in place - it copies into a new HashSet before adding.

using System;
using System.Collections.Generic;
using System.Linq;

namespace GalacticEmpire.Feature.Progression.Domain
{
    public sealed record ProgressionEntity
    {
        public Guid Id { get; init; }
        public IReadOnlyCollection<MilestoneType> CompletedMilestones { get; init; }

        public static ProgressionEntity CreateEmpty()
        {
            return new ProgressionEntity
            {
                Id = Guid.NewGuid(),
                CompletedMilestones = new HashSet<MilestoneType>()
            };
        }

        /// <summary>
        /// Marks a milestone complete. Returns an equal-content instance if
        /// the milestone was already completed - the caller never needs to
        /// check IsCompleted first.
        /// </summary>
        public ProgressionEntity Complete(MilestoneType milestone)
        {
            if (IsCompleted(milestone))
                return this;

            var updated = new HashSet<MilestoneType>(CompletedMilestones) { milestone };
            return this with { CompletedMilestones = updated };
        }

        public bool IsCompleted(MilestoneType milestone) => CompletedMilestones.Contains(milestone);

        public int CompletedCount => CompletedMilestones.Count;

        public static readonly int TotalMilestoneCount = Enum.GetValues(typeof(MilestoneType)).Length;
    }
}
