// Drives a real-time battle tick by tick and shows/hides BattleHUDScreen
// around it.
//
// Stage 1f (2026-12-14) reversed this file's earlier "deliberately NOT a
// Renderer/Presenter pair" decision: BattleRenderer.cs is now the Renderer
// half, giving the battle an actual spatial layout (two ranks of ship
// sprites) that didn't exist before. This Presenter drives it the same way
// GalaxyMapPresenter drives GalaxyMapRenderer - one Render(battle) call
// alongside RefreshHUD, using the same BattleEntity already on hand each
// tick, no separate data path into BattleRenderer. FleetManagementScreen's
// own "no Renderer/Presenter pair, fleet data isn't spatial" note (see
// features/fleet.md) is unaffected by this change - that's a different
// feature's own, still-valid reasoning.
//
// Owns the UniTask tick loop the same way GameEntryPoint.RunEconomyLoopAsync
// owns the production loop - Application (BattleService/CombatTickService)
// stays synchronous and Unity-free, Presentation owns the timing.

using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using GalacticEmpire.Core;
using GalacticEmpire.Feature.Battle.Application;
using GalacticEmpire.Feature.Battle.Domain;
using GalacticEmpire.Feature.Fleet.Application;
using GalacticEmpire.Feature.Fleet.Domain;
using GalacticEmpire.Feature.UI.Screens;
using UnityEngine;
using VContainer;

namespace GalacticEmpire.Feature.Battle.Presentation
{
    /// <summary>Runs a battle tick by tick in real time and drives BattleHUDScreen.</summary>
    public sealed class BattlePresenter : MonoBehaviour
    {
        [SerializeField] private BattleHUDScreen _battleHUDScreen;

        // Stage 1f - the Renderer half of this now-genuine Renderer/Presenter
        // pair (see BattleRenderer.cs's own header for why this reverses the
        // earlier "deliberately NOT a Renderer/Presenter pair" decision).
        // Driven from here, alongside RefreshHUD, since this Presenter
        // already has the BattleEntity on every tick - BattleRenderer takes
        // no injected dependencies of its own.
        [SerializeField] private BattleRenderer _battleRenderer;

        // Small pause after the fight ends so the player can read the outcome
        // line before the HUD fades away - not a GameConfigSO constant since
        // it's a pure UI pacing choice, not a gameplay rule.
        [SerializeField] private float _outcomeDisplaySeconds = 2f;

        // Dedicated orthographic camera for the battle's ship ranks, same
        // reasoning GalaxyMapPresenter documents for its own _mapCamera: the
        // shared Main Camera sits at (x, 1000, -1500) for SGT's decorative
        // backdrop and isn't a usable render target for anything else.
        // Created in RunEncounterAsync right after the HUD shows, destroyed
        // in its finally block - same lifetime as the battle itself, there's
        // no separate OnShown/OnHidden event pair here to hook into (unlike
        // GalaxyMapScreen), so the camera's lifecycle is inlined at the two
        // points in RunEncounterAsync where the HUD itself opens and closes.
        [SerializeField] private float _cameraOrthographicSize = 6f;

        private Camera _battleCamera;

        private IBattleService _battleService;
        private CombatTickService _combatTickService;
        private IEncounterService _encounterService;
        private IFleetService _fleetService;
        private GameConfigSO _config;

        private CancellationTokenSource _cts;
        private bool _battleInProgress;

        // Raised once a battle finishes and the outcome has been applied -
        // ExplorationService subscribes to know when a mission's encounter is
        // resolved, so it can start the return trip only after a win (a loss
        // or draw means the player's fleet was destroyed - BattleEntity's own
        // termination rule (DetermineStatus) only ends a battle once one side
        // or both sides are fully IsDestroyed, so "survived but lost" is not a
        // reachable combat outcome; no stranded-but-alive fleet case exists).
        // SyncFleetAfterBattle below heals+recalls any SURVIVING fleet
        // unconditionally (win or draw-survivor, though draw-survivor can't
        // actually happen per the above) - Stage 1b repair, closed. A fully
        // destroyed fleet (loss or draw) stays Destroyed and is handled via
        // FleetService.RemoveFleet (Disband) + rebuilding, not repair - see
        // features/fleet.md.
        public event Action<Guid, bool> OnEncounterResolved;

        // VContainer injects this via method injection - same pattern GalaxyMapPresenter uses
        [Inject]
        public void Construct(
            IBattleService battleService,
            CombatTickService combatTickService,
            IEncounterService encounterService,
            IFleetService fleetService,
            GameConfigSO config)
        {
            _battleService = battleService;
            _combatTickService = combatTickService;
            _encounterService = encounterService;
            _fleetService = fleetService;
            _config = config;

            if (_battleHUDScreen == null)
                Debug.LogError("[BattlePresenter] BattleHUDScreen not assigned.");
        }

        /// <summary>
        /// True while a battle is being driven - callers (GalaxyMapScreen) should
        /// avoid starting a second encounter while one is already running.
        /// </summary>
        public bool IsBattleInProgress => _battleInProgress;

        /// <summary>Starts a real-time battle between the player's fleet and a sector's NPC garrison.</summary>
        public void StartEncounter(FleetEntity playerFleet, EnemyFleetEntity enemyFleet, Guid sectorId)
        {
            if (_battleInProgress)
            {
                GELogger.Warning(LogCategory.Battle, "Tried to start a battle while one is already in progress.");
                return;
            }

            RunEncounterAsync(playerFleet, enemyFleet, sectorId).Forget();
        }

        private async UniTaskVoid RunEncounterAsync(FleetEntity playerFleet, EnemyFleetEntity enemyFleet, Guid sectorId)
        {
            _battleInProgress = true;
            _cts = new CancellationTokenSource();

            var defenderFleet = enemyFleet.ToFleetEntity();
            var battle = _battleService.CreateBattle(playerFleet, defenderFleet, sectorId);

            await _battleHUDScreen.ShowAsync();
            _battleHUDScreen.SetFleetNames(playerFleet.Name, enemyFleet.Name);
            CreateBattleCamera();
            RefreshHUD(battle);
            _battleHUDScreen.AppendLogLine($"{playerFleet.Name} engages {enemyFleet.Name}!");

            try
            {
                while (!battle.IsFinished)
                {
                    await UniTask.Delay(
                        TimeSpan.FromSeconds(_config.BattleTickRate),
                        cancellationToken: _cts.Token);

                    var previous = battle;
                    battle = _combatTickService.Tick(battle);

                    LogTickDelta(previous, battle);
                    RefreshHUD(battle);
                }

                var result = _battleService.ApplyBattleResult(battle);

                // Sync from the battle's final AttackerFleet/DefenderFleet, not
                // result.WinnerFleet/LoserFleet - those are null on a Draw, but
                // the final battle state always has both fleets (destroyed or not).
                var finalPlayerFleet = battle.AttackerFleet.Id == playerFleet.Id
                    ? battle.AttackerFleet
                    : battle.DefenderFleet.Id == playerFleet.Id
                        ? battle.DefenderFleet
                        : null;

                if (finalPlayerFleet != null)
                    _fleetService.SyncFleetAfterBattle(finalPlayerFleet);

                ShowOutcome(result, playerFleet);

                bool playerWon = !result.IsDraw && result.WinnerFleetId == playerFleet.Id;

                if (playerWon)
                    _encounterService.ResolveEncounter(sectorId);

                OnEncounterResolved?.Invoke(playerFleet.Id, playerWon);

                await UniTask.Delay(
                    TimeSpan.FromSeconds(_outcomeDisplaySeconds),
                    cancellationToken: _cts.Token);
            }
            catch (OperationCanceledException)
            {
                // Presenter was destroyed mid-battle - nothing to persist, just exit quietly.
            }
            finally
            {
                await _battleHUDScreen.HideAsync();
                _battleRenderer?.Clear();
                DestroyBattleCamera();
                _battleInProgress = false;
            }
        }

        private void CreateBattleCamera()
        {
            if (_battleCamera != null || _battleRenderer == null)
                return;

            var go = new GameObject("BattleCamera");
            go.transform.SetParent(_battleRenderer.transform, false);
            go.transform.localPosition = new Vector3(0f, 0f, -10f);

            _battleCamera = go.AddComponent<Camera>();
            _battleCamera.orthographic = true;
            _battleCamera.orthographicSize = _cameraOrthographicSize;
            _battleCamera.clearFlags = CameraClearFlags.SolidColor;
            _battleCamera.backgroundColor = new Color(0.02f, 0.02f, 0.05f);
            _battleCamera.depth = 100f; // renders on top of the main camera, same as GalaxyMapCamera
            _battleCamera.cullingMask = ~0;
        }

        private void DestroyBattleCamera()
        {
            if (_battleCamera == null)
                return;

            Destroy(_battleCamera.gameObject);
            _battleCamera = null;
        }

        private void RefreshHUD(BattleEntity battle)
        {
            float attackerPercent = SafeHullPercent(battle.AttackerFleet);
            float defenderPercent = SafeHullPercent(battle.DefenderFleet);

            _battleHUDScreen.RefreshFleetStatus(
                attackerPercent, battle.AttackerFleet.ShipCount,
                defenderPercent, battle.DefenderFleet.ShipCount);

            if (_battleRenderer != null)
                _battleRenderer.Render(battle);
        }

        private void LogTickDelta(BattleEntity previous, BattleEntity current)
        {
            LogFleetDelta(previous.AttackerFleet, current.AttackerFleet);
            LogFleetDelta(previous.DefenderFleet, current.DefenderFleet);
        }

        private void LogFleetDelta(FleetEntity before, FleetEntity after)
        {
            if (after.ShipCount < before.ShipCount)
            {
                _battleHUDScreen.AppendLogLine($"{after.Name} lost a ship!");
                return;
            }

            float damage = before.TotalHull - after.TotalHull;
            if (damage > 0.01f)
                _battleHUDScreen.AppendLogLine($"{after.Name} took {damage:F0} damage.");
        }

        private void ShowOutcome(BattleResult result, FleetEntity playerFleet)
        {
            if (result.IsDraw)
            {
                _battleHUDScreen.AppendLogLine("Both fleets destroyed.");
                _battleHUDScreen.ShowOutcome("DRAW - both fleets destroyed");
                return;
            }

            bool playerWon = result.WinnerFleetId == playerFleet.Id;
            _battleHUDScreen.AppendLogLine(playerWon ? "Victory!" : "Defeat...");
            _battleHUDScreen.ShowOutcome(playerWon ? "VICTORY" : "DEFEAT");
        }

        private static float SafeHullPercent(FleetEntity fleet)
        {
            if (fleet.ShipCount == 0) return 0f;

            float maxHull = 0f;
            float currentHull = 0f;

            foreach (var ship in fleet.Ships)
            {
                maxHull += ship.MaxHull;
                currentHull += ship.Hull;
            }

            return maxHull > 0f ? currentHull / maxHull : 0f;
        }

        private void OnDestroy()
        {
            _cts?.Cancel();
            _cts?.Dispose();
            DestroyBattleCamera();
        }
    }
}
