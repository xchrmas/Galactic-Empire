// Main game loop - no MonoBehaviour, VContainer manages the lifecycle.

using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using GalacticEmpire.Core;
using GalacticEmpire.Feature.Battle.Application;
using GalacticEmpire.Feature.Battle.Presentation;
using GalacticEmpire.Feature.Exploration.Application;
using GalacticEmpire.Feature.Exploration.Domain;
using GalacticEmpire.Feature.Fleet.Application;
using GalacticEmpire.Feature.Fleet.Domain;
using GalacticEmpire.Feature.Galaxy.Application;
using GalacticEmpire.Feature.Progression.Application;
using GalacticEmpire.Feature.Progression.Domain;
using GalacticEmpire.Feature.Station.Application;
using GalacticEmpire.Feature.UI.Core;
using GalacticEmpire.Feature.UI.Screens;
using UnityEngine;
using VContainer.Unity;

namespace GalacticEmpire.Presentation
{
    /// <summary>Starts all game systems on scene load.</summary>
    public sealed class GameEntryPoint : IInitializable, IDisposable
    {
        private readonly IStationService _stationService;
        private readonly IResourceService _resourceService;
        private readonly IGalaxyService _galaxyService;
        private readonly IFleetService _fleetService;
        private readonly IEncounterService _encounterService;
        private readonly IExplorationService _explorationService;
        private readonly IProgressionService _progressionService;
        private readonly BattlePresenter _battlePresenter;
        private readonly UIManager _uiManager;
        private readonly MainMenuScreen _mainMenuScreen;
        private readonly HUDScreen _hudScreen;
        private readonly GalaxyMapScreen _galaxyMapScreen;
        private readonly StationBuilderScreen _stationBuilderScreen;
        private readonly FleetManagementScreen _fleetManagementScreen;
        private readonly ShipBuilderScreen _shipBuilderScreen;
        private readonly BattleHUDScreen _battleHUDScreen;
        private readonly ProgressionScreen _progressionScreen;
        private readonly IResourceRepository _resourceRepository;
        private readonly GameConfigSO _config;

        private CancellationTokenSource _cts;
        private CancellationTokenSource _explorationCts;

        public GameEntryPoint(
            IStationService stationService,
            IResourceService resourceService,
            IGalaxyService galaxyService,
            IFleetService fleetService,
            IEncounterService encounterService,
            IExplorationService explorationService,
            IProgressionService progressionService,
            BattlePresenter battlePresenter,
            UIManager uiManager,
            MainMenuScreen mainMenuScreen,
            HUDScreen hudScreen,
            GalaxyMapScreen galaxyMapScreen,
            StationBuilderScreen stationBuilderScreen,
            FleetManagementScreen fleetManagementScreen,
            ShipBuilderScreen shipBuilderScreen,
            BattleHUDScreen battleHUDScreen,
            ProgressionScreen progressionScreen,
            IResourceRepository resourceRepository,
            GameConfigSO config)
        {
            _stationService = stationService;
            _resourceService = resourceService;
            _galaxyService = galaxyService;
            _fleetService = fleetService;
            _encounterService = encounterService;
            _explorationService = explorationService;
            _progressionService = progressionService;
            _battlePresenter = battlePresenter;
            _uiManager = uiManager;
            _mainMenuScreen = mainMenuScreen;
            _hudScreen = hudScreen;
            _galaxyMapScreen = galaxyMapScreen;
            _stationBuilderScreen = stationBuilderScreen;
            _fleetManagementScreen = fleetManagementScreen;
            _shipBuilderScreen = shipBuilderScreen;
            _battleHUDScreen = battleHUDScreen;
            _progressionScreen = progressionScreen;
            _resourceRepository = resourceRepository;
            _config = config;
        }

        public void Initialize()
        {
            GELogger.Info(LogCategory.System, "Galactic Empire initializing...");

            // Repositories are ScriptableObject assets - Unity keeps their data
            // between Play sessions in the Editor. Clearing here guarantees every
            // run starts from the same clean state instead of accumulating leftovers.
            // Routed through each feature's service, not the repository directly -
            // see MASTER.md Section 5 "Startup state reset".
            _stationService.ClearStation();
            _fleetService.ClearFleet();
            _galaxyService.ClearGalaxy();
            _explorationService.ClearMissions();
            _progressionService.ClearProgress();

            InitializeStation();
            InitializeFleet();
            InitializeGalaxy();
            StartEconomy();
            StartExploration();
            InitializeUI().Forget();

            GELogger.Info(LogCategory.System, "All systems online.");
        }

        public void Dispose()
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _explorationCts?.Cancel();
            _explorationCts?.Dispose();
            GELogger.Info(LogCategory.System, "Shutting down.");
        }

        private void InitializeStation()
        {
            _stationService.EnsureStation("Galactic Empire HQ", _config.StationGridSize);
        }

        private void InitializeFleet()
        {
            _fleetService.EnsureStartingFleet("Home Fleet", "Destroyer I", _config.MaxFleetSize, 25f, _config.DefaultShipSpeed);
        }

        private void InitializeGalaxy()
        {
            var galaxy = _galaxyService.GetGalaxy();

            if (galaxy == null)
            {
                galaxy = _galaxyService.GenerateGalaxy(sectorCount: 30);
                GELogger.Info(LogCategory.System, $"Galaxy generated: {galaxy.TotalSectors} sectors.");
            }
            else
            {
                GELogger.Info(LogCategory.System,
                    $"Galaxy loaded: {galaxy.TotalSectors} sectors, {galaxy.DiscoveredCount} discovered.");
            }
        }

        private void StartEconomy()
        {
            _cts = new CancellationTokenSource();
            RunEconomyLoopAsync(_cts.Token).Forget();

            var wallet = _resourceService.GetCurrentWallet();
            GELogger.Info(LogCategory.Economy,
                $"Economy started. Metal: {wallet.Get(ResourceType.Metal)} | Energy: {wallet.Get(ResourceType.Energy)}");
        }

        private void StartExploration()
        {
            _explorationCts = new CancellationTokenSource();
            _explorationService.StartMissionTickLoopAsync(_explorationCts.Token).Forget();

            // Exploration never calls into Battle.Application directly
            // (MASTER.md Section 3) - this callback lets ExplorationService
            // ask "does this sector have an encounter" without referencing
            // IEncounterService/BattlePresenter itself. Same shape as
            // _galaxyMapScreen.SetBattleInProgressCheck below.
            _explorationService.SetEncounterCheck(ResolveEncounterForMission);
        }

        // Called by ExplorationService when a mission's fleet arrives at its
        // target sector. Returns true (and starts the real-time battle) if
        // the sector has an unresolved NPC garrison, false if it's clear.
        private bool ResolveEncounterForMission(MissionEntity mission)
        {
            _progressionService.ReportMilestone(MilestoneType.FirstDiscovery);

            var enemyFleet = _encounterService.CheckForEncounter(mission.TargetSectorId);
            if (enemyFleet == null)
                return false;

            var fleet = _fleetService.GetById(mission.FleetId);
            if (fleet == null)
                return false;

            _battlePresenter.StartEncounter(fleet, enemyFleet, mission.TargetSectorId);
            return true;
        }

        // Runs production tick and refreshes HUD every interval
        private async UniTaskVoid RunEconomyLoopAsync(CancellationToken ct)
        {
            GELogger.Info(LogCategory.Economy, "Production loop is running.");

            while (!ct.IsCancellationRequested)
            {
                await UniTask.Delay(
                    System.TimeSpan.FromSeconds(_config.BaseProductionRate),
                    cancellationToken: ct);

                _resourceService.Tick();

                // Refresh HUD if it's visible
                if (_hudScreen.IsVisible)
                {
                    _hudScreen.RefreshResources();
                }
            }
        }

        private async UniTaskVoid InitializeUI()
        {
            // Register all screens
            _uiManager.Register(_mainMenuScreen);
            _uiManager.Register(_hudScreen);
            _uiManager.Register(_galaxyMapScreen);
            _uiManager.Register(_stationBuilderScreen);
            _uiManager.Register(_fleetManagementScreen);
            _uiManager.Register(_shipBuilderScreen);
            _uiManager.Register(_battleHUDScreen);
            _uiManager.Register(_progressionScreen);

            // Initialize HUD with resource repository
            _hudScreen.Initialize(_resourceRepository);
            _galaxyMapScreen.Initialize(_fleetService, _galaxyService);
            _fleetManagementScreen.Initialize(_fleetService, _explorationService);
            _shipBuilderScreen.Initialize(_fleetService);
            _progressionScreen.Initialize(_progressionService);

            // Show Main Menu first
            await _uiManager.ShowAsync<MainMenuScreen>();

            // When Play is pressed - switch to HUD
            _mainMenuScreen.OnPlayPressed += HandlePlayPressed;

            // Galaxy map, station builder and fleet management are overlays above HUD,
            // not full screen swaps
            _hudScreen.OnGalaxyPressed += HandleGalaxyPressed;
            _hudScreen.OnStationPressed += HandleStationPressed;
            _hudScreen.OnFleetPressed += HandleFleetPressed;
            _hudScreen.OnProgressionPressed += HandleProgressionPressed;

            // ShipBuilderScreen has no HUD button of its own - opened from
            // FleetManagementScreen's CONFIGURE button instead (Stage 1c).
            _fleetManagementScreen.OnConfigureShipRequested += HandleConfigureShipRequested;

            // BattleHUDScreen has no HUD button and no toggle handler - BattlePresenter
            // shows/hides it directly when a real-time encounter starts/ends (see
            // features/battle.md). Registering it here only makes it known to
            // UIManager, matching every other screen's registration.

            // GalaxyMapScreen (in UI.Screens) can't reference IEncounterService or
            // BattlePresenter directly - Battle.Presentation already references
            // UI.Screens for BattleHUDScreen, so a reference back would be circular
            // (see the note in Galaxymapscreen.cs). GameEntryPoint sits above both
            // assemblies, so the wiring happens here instead.
            _galaxyMapScreen.SetBattleInProgressCheck(() => _battlePresenter.IsBattleInProgress);

            // Stage 1d (Claiming, Variant C) - same circular-dependency
            // constraint as SetBattleInProgressCheck above: GalaxyMapScreen
            // can't reference IEncounterService directly, so the check is
            // wired in here instead.
            _galaxyMapScreen.SetSectorClearCheck(sectorId => _encounterService.IsSectorClear(sectorId));
            _galaxyService.SetSectorClearCheck(sectorId => _encounterService.IsSectorClear(sectorId));

            _galaxyMapScreen.OnFleetDispatchedToSector += HandleFleetDispatchedToSector;

            // Stage 1e (Progression) - direct milestone reports, no
            // intermediate handler needed since these don't carry any
            // Exploration/Battle-specific follow-up work (unlike
            // HandleFleetDispatchedToSector, which also starts a mission).
            _galaxyMapScreen.OnSectorClaimed += () => _progressionService.ReportMilestone(MilestoneType.FirstClaim);
            _fleetManagementScreen.OnShipBuilt += () => _progressionService.ReportMilestone(MilestoneType.FirstShipBuilt);
            _shipBuilderScreen.OnModuleInstalled += () => _progressionService.ReportMilestone(MilestoneType.FirstModuleInstalled);

            // Auto-return (VISION.md decision 2) needs to know the encounter's
            // outcome - BattlePresenter raises this once a real-time battle
            // finishes and the result has been applied.
            _battlePresenter.OnEncounterResolved += _explorationService.NotifyEncounterResolved;

            // Stage 1e (Progression) - separate subscription to the same event,
            // not folded into NotifyEncounterResolved above: that method belongs
            // to Exploration and must stay free of Progression-specific logic,
            // same reasoning as why milestone reporting lives in GameEntryPoint
            // rather than inside any one feature's Application service.
            _battlePresenter.OnEncounterResolved += HandleEncounterResolvedForProgression;

            GELogger.Info(LogCategory.UI, "UI initialized. Main Menu shown.");
        }

        // Dispatch is no longer instant (Exploration Stage 1a) - the fleet
        // starts a MissionEntity instead of resolving arrival on the spot.
        // Encounter/discovery/reward happen when ExplorationService's tick
        // loop detects the fleet has reached its target - see
        // ResolveEncounterForMission above and ExplorationService.ResolveArrival.
        private void HandleFleetDispatchedToSector(FleetEntity dispatchedFleet, Guid sectorId)
        {
            _progressionService.ReportMilestone(MilestoneType.FirstDispatch);
            _explorationService.StartMission(new StartMissionCommand(dispatchedFleet, sectorId));
        }

        private void HandlePlayPressed()
        {
            _mainMenuScreen.OnPlayPressed -= HandlePlayPressed;
            SwitchToGameAsync().Forget();
        }

        private async UniTaskVoid SwitchToGameAsync()
        {
            await _uiManager.HideAsync<MainMenuScreen>();
            await _uiManager.ShowAsync<HUDScreen>();

            GELogger.Info(LogCategory.UI, "Switched to game HUD.");
        }

        private void HandleGalaxyPressed()
        {
            // Routed through UIManager's overlay pair (BACKLOG-33 fix) so
            // Galaxy/Station/Fleet stay mutually exclusive without hiding the
            // HUD underneath - ToggleOverlayAsync hides whichever other overlay
            // was open before showing this one, tracking _currentOverlay, never
            // _currentScreen (which HUD occupies).
            _uiManager.ToggleOverlayAsync<GalaxyMapScreen>().Forget();
        }

        private void HandleStationPressed()
        {
            _uiManager.ToggleOverlayAsync<StationBuilderScreen>().Forget();
        }

        private void HandleFleetPressed()
        {
            _uiManager.ToggleOverlayAsync<FleetManagementScreen>().Forget();
        }

        private void HandleProgressionPressed()
        {
            _uiManager.ToggleOverlayAsync<ProgressionScreen>().Forget();
        }

        // Stage 1e (Progression) - reports FirstBattleWon only on an actual
        // win, mirroring ShowOutcome's own playerWon check in BattlePresenter.
        // A loss or draw never reports a milestone (nothing was "won").
        private void HandleEncounterResolvedForProgression(Guid playerFleetId, bool playerWon)
        {
            if (playerWon)
                _progressionService.ReportMilestone(MilestoneType.FirstBattleWon);
        }

        private void HandleConfigureShipRequested(Guid shipId)
        {
            _shipBuilderScreen.SetShip(shipId);
            _uiManager.ShowOverlayAsync<ShipBuilderScreen>().Forget();
        }
    }
}
