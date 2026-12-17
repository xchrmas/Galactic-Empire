// Renders one sprite per ship in the current battle - Stage 1f (visible
// ships, battle half). This is the Renderer half of a genuine
// Renderer/Presenter pair for Battle, reversing the deliberate decision
// documented at the top of BattlePresenter.cs ("deliberately NOT a
// Renderer/Presenter pair... a battle has no spatial layout to render").
// Stage 1f's explicit ask ("Renderer/Presenter pair, like Galaxy and
// Station") is what changes that: this renderer gives the battle an actual
// spatial layout (two ranks of ships facing each other) where previously
// there was none, rather than patching around the old decision.
//
// Owned and driven by BattlePresenter (same shape as GalaxyMapPresenter
// owning GalaxyMapRenderer) - BattlePresenter already has the BattleEntity
// on every tick via RefreshHUD(battle), so this renderer takes the same
// BattleEntity directly as a Render(battle) call, rather than this class
// reaching into Battle.Application itself. BattleRenderer has NO
// constructor-injected dependencies and is not itself VContainer-injected -
// it is pure Presentation, driven by data its owner already has, same
// reasoning ShipBuilderScreen's Variant C used for not needing a
// Renderer/Presenter pair of its own (features/fleet.md).
//
// One GameObject per ShipEntity, keyed by ShipEntity.Id, same spawn/diff/
// cleanup shape as GalaxyMapRenderer and FleetMapRenderer. A ship's position
// is a fixed slot in its fleet's rank (not combat-accurate movement - ships
// don't physically close distance in this combat model, CombatTickService
// resolves damage by round-robin, not position), left rank for the attacker,
// right rank for the defender, facing each other. A ship fades out (alpha
// toward 0) over FadeOutSeconds once it stops appearing in Render()'s
// fleet.Ships - FleetEntity.ApplyBattleDamage filters dead ships OUT of
// Ships entirely rather than keeping them with IsAlive=false, so "missing
// from this tick" is the actual death signal here, not an IsAlive check.
// Fading rather than an abrupt pop communicates a loss without depending on
// any particular tick rate (CombatTickService's cadence is a Config value,
// not read by this renderer).

using System;
using System.Collections.Generic;
using System.Linq;
using GalacticEmpire.Feature.Battle.Domain;
using GalacticEmpire.Feature.Fleet.Domain;
using UnityEngine;

namespace GalacticEmpire.Feature.Battle.Presentation
{
    /// <summary>Spawns and updates one sprite per ship for the battle currently in progress.</summary>
    public sealed class BattleRenderer : MonoBehaviour
    {
        [Header("Layout")]
        [SerializeField] private float _rankSpacingX = 1.2f;
        [SerializeField] private float _shipSpacingY = 0.9f;
        [SerializeField] private float _attackerRankX = -3f;
        [SerializeField] private float _defenderRankX = 3f;

        [Header("Visuals")]
        [SerializeField] private float _shipScale = 0.5f;
        [SerializeField] private Color _attackerColor = new Color(0.3f, 0.6f, 0.95f);
        [SerializeField] private Color _defenderColor = new Color(0.9f, 0.35f, 0.3f);
        [SerializeField] private Color _damagedTint = new Color(1f, 0.5f, 0.2f);
        [SerializeField] private float _fadeOutSeconds = 0.6f;

        private sealed class ShipVisual
        {
            public GameObject GameObject;
            public SpriteRenderer SpriteRenderer;
            public float HullPercentLastTick = 1f;
            public bool IsFadingOut;
            public float FadeStartedAt;
        }

        // Keyed by ShipEntity.Id - same key-by-id-and-diff shape as
        // FleetMapRenderer's _markersByMissionId, for the same reason: ships
        // persist across ticks and should be updated in place, not
        // respawned every Render() call (that would reset the fade-out
        // animation and any per-ship visual state).
        private readonly Dictionary<Guid, ShipVisual> _shipVisuals = new();

        /// <summary>
        /// Rebuilds ship positions/health for the given battle state. Call
        /// this once per tick, right alongside BattlePresenter.RefreshHUD -
        /// same data, same cadence, no separate polling loop of its own.
        /// </summary>
        public void Render(BattleEntity battle)
        {
            var seenShipIds = new HashSet<Guid>();

            RenderFleet(battle.AttackerFleet, _attackerRankX, _attackerColor, seenShipIds);
            RenderFleet(battle.DefenderFleet, _defenderRankX, _defenderColor, seenShipIds);

            // FleetEntity.ApplyBattleDamage REMOVES a dead ship from Ships
            // entirely (filters by IsAlive) rather than keeping it with
            // IsAlive=false - so a ship missing from this tick's
            // seenShipIds IS the "this ship just died" signal, not a
            // separate IsAlive check inside RenderFleet. Start its fade-out
            // here instead of destroying it immediately.
            StartFadeOutForMissingShips(seenShipIds);
            UpdateFadeOuts();
        }

        private void RenderFleet(FleetEntity fleet, float rankX, Color baseColor, HashSet<Guid> seenShipIds)
        {
            // Ships keep a stable rank slot by their position in Ships, not
            // by IsAlive - a destroyed ship's slot stays empty (fading out)
            // rather than the rest of the rank sliding up to fill the gap,
            // so a ship's position doesn't jump around as its neighbours die.
            var ships = fleet.Ships;
            float startY = -(ships.Count - 1) * _shipSpacingY * 0.5f;

            for (int i = 0; i < ships.Count; i++)
            {
                var ship = ships[i];
                seenShipIds.Add(ship.Id);

                if (!_shipVisuals.TryGetValue(ship.Id, out var visual))
                {
                    visual = SpawnShipVisual(baseColor);
                    _shipVisuals[ship.Id] = visual;
                }

                float y = startY + i * _shipSpacingY;
                visual.GameObject.transform.localPosition = new Vector3(rankX, y, 0f);

                UpdateShipVisual(visual, ship, baseColor);
            }
        }

        private void UpdateShipVisual(ShipVisual visual, ShipEntity ship, Color baseColor)
        {
            // A ship that just took damage this tick flashes toward _damagedTint,
            // proportional to how much it lost since the last tick - a bigger
            // hit flashes brighter. Settles back toward baseColor as hull drops
            // further below full, so a heavily damaged (but alive) ship reads
            // visually distinct from a fresh one even between hits.
            float hullPercent = ship.HullPercent;
            float tookDamageThisTick = Mathf.Max(0f, visual.HullPercentLastTick - hullPercent);
            visual.HullPercentLastTick = hullPercent;

            float damageFlash = Mathf.Clamp01(tookDamageThisTick * 4f);
            var color = Color.Lerp(baseColor, _damagedTint, damageFlash);
            color.a = Mathf.Lerp(0.4f, 1f, hullPercent); // more transparent as hull drops, even before destruction

            visual.SpriteRenderer.color = color;
        }

        private void UpdateFadeOuts()
        {
            List<Guid> toRemove = null;

            foreach (var kvp in _shipVisuals)
            {
                var visual = kvp.Value;
                if (!visual.IsFadingOut)
                    continue;

                float elapsed = Time.time - visual.FadeStartedAt;
                float t = _fadeOutSeconds <= 0f ? 1f : Mathf.Clamp01(elapsed / _fadeOutSeconds);

                var color = visual.SpriteRenderer.color;
                color.a = Mathf.Lerp(color.a, 0f, t);
                visual.SpriteRenderer.color = color;

                if (t >= 1f)
                {
                    toRemove ??= new List<Guid>();
                    toRemove.Add(kvp.Key);
                }
            }

            if (toRemove == null)
                return;

            foreach (var id in toRemove)
            {
                if (_shipVisuals.TryGetValue(id, out var visual) && visual.GameObject != null)
                    Destroy(visual.GameObject);
                _shipVisuals.Remove(id);
            }
        }

        private void StartFadeOutForMissingShips(HashSet<Guid> seenShipIds)
        {
            foreach (var kvp in _shipVisuals)
            {
                if (seenShipIds.Contains(kvp.Key))
                    continue;

                var visual = kvp.Value;
                if (visual.IsFadingOut)
                    continue; // already fading from a previous tick - don't restart the timer

                visual.IsFadingOut = true;
                visual.FadeStartedAt = Time.time;
            }
        }

        private ShipVisual SpawnShipVisual(Color baseColor)
        {
            var go = new GameObject("BattleShip");
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * _shipScale;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = GetOrCreateShipSprite();
            sr.color = baseColor;

            return new ShipVisual { GameObject = go, SpriteRenderer = sr };
        }

        private static Sprite _cachedShipSprite;

        /// <summary>
        /// One shared programmatic sprite for every ship (a simple diamond,
        /// distinct from GalaxyMapRenderer's sector circle and
        /// FleetMapRenderer's triangle) - cached once rather than one
        /// texture per ship, since all ships look the same shape and differ
        /// only by color/alpha, which SpriteRenderer.color already handles
        /// without needing a separate texture per ship.
        /// </summary>
        private static Sprite GetOrCreateShipSprite()
        {
            if (_cachedShipSprite != null)
                return _cachedShipSprite;

            int size = 32;
            var texture = new Texture2D(size, size);
            var center = new Vector2(size / 2f, size / 2f);
            float radius = size / 2f - 2;

            for (int x = 0; x < size; x++)
            {
                for (int y = 0; y < size; y++)
                {
                    float dx = Mathf.Abs(x - center.x);
                    float dy = Mathf.Abs(y - center.y);
                    bool inDiamond = (dx / radius + dy / radius) <= 1f;
                    texture.SetPixel(x, y, inDiamond ? Color.white : Color.clear);
                }
            }

            texture.Apply();
            _cachedShipSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            return _cachedShipSprite;
        }

        /// <summary>Removes every ship visual - call when the battle ends, same lifecycle as FleetMapRenderer.Clear().</summary>
        public void Clear()
        {
            foreach (var visual in _shipVisuals.Values)
                if (visual.GameObject != null) Destroy(visual.GameObject);

            _shipVisuals.Clear();
        }
    }
}
