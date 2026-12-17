// Renders a moving marker for every fleet currently on a mission -
// Stage 1f (visible ships, galaxy-map half). Mirrors GalaxyMapRenderer's
// "one GameObject per entity, spawned/destroyed on Render()" shape, but
// this one also moves its markers every frame (Update()), since a fleet's
// position is not stored on FleetEntity itself (see "Why Exploration data,
// not Fleet data" below) - it's derived every frame from the active
// mission's timestamps.
//
// Lives in Fleet.Presentation (not Galaxy.Presentation) because this is
// fleet visualization, not sector visualization - GalaxyMapPresenter (the
// existing owner of the map's camera and SGT scene) holds a reference to
// this renderer and drives its Initialize/Show/Hide alongside its own,
// rather than this class reaching into Galaxy.Presentation itself. That
// keeps the dependency direction the same as the rest of the project:
// Galaxy.Presentation already knows about Fleet (via IFleetService passed
// into GalaxyMapScreen) - it now also knows about this renderer. Fleet.
// Presentation does NOT reference Galaxy.Presentation.
//
// Why Exploration data, not Fleet data: FleetEntity only stores
// TargetSectorId + Status (Idle/Moving/...), no current position and no
// "where it started from". MissionEntity (Exploration.Domain) is the
// actual source of OriginSectorId/TargetSectorId/StartedAtUtc/ArrivesAtUtc/
// ReturnArrivesAtUtc - this renderer reads IExplorationService.
// GetActiveMissions() every Render() and interpolates each fleet's
// position from those timestamps via IClock, the same UTC-timestamp
// pattern MASTER.md Section 8 requires project-wide (no frame counters).

using System;
using System.Collections.Generic;
using GalacticEmpire.Core;
using GalacticEmpire.Feature.Exploration.Application;
using GalacticEmpire.Feature.Exploration.Domain;
using GalacticEmpire.Feature.Galaxy.Application;
using GalacticEmpire.Feature.Galaxy.Domain;
using UnityEngine;

namespace GalacticEmpire.Feature.Fleet.Presentation
{
    /// <summary>Spawns and moves one marker per fleet currently on a mission.</summary>
    public sealed class FleetMapRenderer : MonoBehaviour
    {
        [Header("Fleet Marker Visuals")]
        [SerializeField] private GameObject _fleetMarkerPrefab;
        [SerializeField] private float _markerScale = 1.2f;
        [SerializeField] private Color _outboundColor = new Color(0.9f, 0.9f, 0.2f);
        [SerializeField] private Color _returnColor = new Color(0.3f, 0.9f, 0.5f);
        [SerializeField] private Color _arrivedColor = new Color(0.9f, 0.4f, 0.2f);

        private IExplorationService _explorationService;
        private IGalaxyService _galaxyService;
        private IClock _clock;

        // One entry per mission currently being rendered, keyed by MissionEntity.Id -
        // same key-by-id-and-diff approach as GalaxyMapRenderer would use if it had
        // to update in place instead of only spawning once per map open.
        private readonly Dictionary<Guid, GameObject> _markersByMissionId = new();

        /// <summary>Call this from GalaxyMapPresenter after VContainer injection, alongside GalaxyMapRenderer.Initialize.</summary>
        public void Initialize(IExplorationService explorationService, IGalaxyService galaxyService, IClock clock)
        {
            _explorationService = explorationService;
            _galaxyService = galaxyService;
            _clock = clock;
        }

        private void Update()
        {
            // Initialize() runs after VContainer injection, which can land
            // after this component's own Awake/Update start ticking (same
            // ordering gotcha CHANGELOG.md's Phase 7 Etap 1 notes already
            // hit once with ScreenBase/GameBootstrapper) - guard instead of
            // assuming injection already happened.
            if (_explorationService == null || _galaxyService == null)
                return;

            RefreshMarkers();
        }

        private void RefreshMarkers()
        {
            var galaxy = _galaxyService.GetGalaxy();
            if (galaxy == null)
                return;

            var activeMissions = _explorationService.GetActiveMissions();
            var seenMissionIds = new HashSet<Guid>();

            foreach (var mission in activeMissions)
            {
                seenMissionIds.Add(mission.Id);

                var origin = galaxy.GetSector(mission.OriginSectorId);
                var target = galaxy.GetSector(mission.TargetSectorId);
                if (origin == null || target == null)
                    continue; // sector removed/not found - skip this frame rather than throw

                GameObject marker;
                if (!_markersByMissionId.TryGetValue(mission.Id, out marker) || marker == null)
                {
                    marker = SpawnMarker();
                    _markersByMissionId[mission.Id] = marker;
                }

                var (worldPosition, color) = ComputeMarkerState(mission, origin, target);
                marker.transform.localPosition = worldPosition;

                var renderer = marker.GetComponent<SpriteRenderer>();
                if (renderer != null)
                    renderer.color = color;
            }

            // Remove markers for missions no longer active (completed, or
            // removed on loss/draw per features/exploration.md's
            // NotifyEncounterResolved fix) - same cleanup shape as
            // GalaxyMapRenderer.Clear(), but per-marker instead of all at once.
            RemoveStaleMarkers(seenMissionIds);
        }

        /// <summary>
        /// Interpolated position and a status color for one mission. Arrived
        /// missions (awaiting an encounter resolution) sit still at the
        /// target - there's no further movement to show until
        /// NotifyEncounterResolved fires (handled by ExplorationService,
        /// not this renderer).
        /// </summary>
        private (Vector3 position, Color color) ComputeMarkerState(MissionEntity mission, SectorEntity origin, SectorEntity target)
        {
            var now = _clock.UtcNow;

            switch (mission.Status)
            {
                case MissionStatus.OutboundTravel:
                {
                    float t = ComputeProgress(mission.StartedAtUtc, mission.ArrivesAtUtc, now);
                    return (Vector3.Lerp(ToVector3(origin.Position), ToVector3(target.Position), t), _outboundColor);
                }

                case MissionStatus.Arrived:
                {
                    return (ToVector3(target.Position), _arrivedColor);
                }

                case MissionStatus.ReturnTravel:
                {
                    // Return leg's own start time is ArrivesAtUtc (when the
                    // outbound leg landed and StartReturn was called) -
                    // mirrors ExplorationService's own per-hop speed
                    // formula being symmetric for both legs (VISION.md
                    // decision 2), so the same lerp works in reverse.
                    float t = ComputeProgress(mission.ArrivesAtUtc, mission.ReturnArrivesAtUtc ?? mission.ArrivesAtUtc, now);
                    return (Vector3.Lerp(ToVector3(target.Position), ToVector3(origin.Position), t), _returnColor);
                }

                default:
                    return (ToVector3(target.Position), _arrivedColor);
            }
        }

        private static float ComputeProgress(DateTime startUtc, DateTime endUtc, DateTime nowUtc)
        {
            double totalSeconds = (endUtc - startUtc).TotalSeconds;
            if (totalSeconds <= 0)
                return 1f;

            double elapsedSeconds = (nowUtc - startUtc).TotalSeconds;
            return (float)Math.Clamp(elapsedSeconds / totalSeconds, 0.0, 1.0);
        }

        private static Vector3 ToVector3(Vector2 position) => new Vector3(position.x, position.y, -0.1f);

        private GameObject SpawnMarker()
        {
            var go = _fleetMarkerPrefab != null
                ? Instantiate(_fleetMarkerPrefab, transform)
                : CreateDefaultMarkerObject();

            go.transform.localScale = Vector3.one * _markerScale;
            go.name = "FleetMarker";

            return go;
        }

        private GameObject CreateDefaultMarkerObject()
        {
            var go = new GameObject("FleetMarker");
            go.transform.SetParent(transform);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = CreateTriangleSprite();

            return go;
        }

        /// <summary>Simple programmatic triangle so a fleet marker reads as directional, distinct from a sector's circle.</summary>
        private static Sprite CreateTriangleSprite()
        {
            int size = 48;
            var texture = new Texture2D(size, size);
            var p0 = new Vector2(size / 2f, size - 2);
            var p1 = new Vector2(2, 2);
            var p2 = new Vector2(size - 2, 2);

            for (int x = 0; x < size; x++)
            {
                for (int y = 0; y < size; y++)
                {
                    var point = new Vector2(x, y);
                    texture.SetPixel(x, y, IsInsideTriangle(point, p0, p1, p2) ? Color.white : Color.clear);
                }
            }

            texture.Apply();
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private static bool IsInsideTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Sign(p, a, b);
            float d2 = Sign(p, b, c);
            float d3 = Sign(p, c, a);

            bool hasNeg = d1 < 0 || d2 < 0 || d3 < 0;
            bool hasPos = d1 > 0 || d2 > 0 || d3 > 0;

            return !(hasNeg && hasPos);
        }

        private static float Sign(Vector2 p1, Vector2 p2, Vector2 p3)
        {
            return (p1.x - p3.x) * (p2.y - p3.y) - (p2.x - p3.x) * (p1.y - p3.y);
        }

        private void RemoveStaleMarkers(HashSet<Guid> seenMissionIds)
        {
            List<Guid> staleIds = null;

            foreach (var kvp in _markersByMissionId)
            {
                if (seenMissionIds.Contains(kvp.Key))
                    continue;

                staleIds ??= new List<Guid>();
                staleIds.Add(kvp.Key);

                if (kvp.Value != null)
                    Destroy(kvp.Value);
            }

            if (staleIds != null)
                foreach (var id in staleIds)
                    _markersByMissionId.Remove(id);
        }

        /// <summary>Removes all markers - call when the map screen closes, same lifecycle as GalaxyMapPresenter destroying its camera.</summary>
        public void Clear()
        {
            foreach (var marker in _markersByMissionId.Values)
                if (marker != null) Destroy(marker);

            _markersByMissionId.Clear();
        }
    }
}
