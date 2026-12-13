// Entry point - configures VContainer DI container.

using GalacticEmpire.Core;
using GalacticEmpire.Feature.Battle.Application;
using GalacticEmpire.Feature.Battle.Presentation;
using GalacticEmpire.Feature.Exploration.Application;
using GalacticEmpire.Feature.Fleet.Application;
using GalacticEmpire.Feature.Fleet.Infrastructure;
using GalacticEmpire.Feature.Galaxy.Application;
using GalacticEmpire.Feature.Galaxy.Infrastructure;
using GalacticEmpire.Feature.Galaxy.Presentation;
using GalacticEmpire.Feature.Progression.Application;
using GalacticEmpire.Feature.Progression.Infrastructure;
using GalacticEmpire.Feature.Station.Application;
using GalacticEmpire.Feature.Station.Infrastructure;
using GalacticEmpire.Feature.Station.Presentation;
using GalacticEmpire.Feature.UI.Core;
using GalacticEmpire.Feature.UI.Screens;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace GalacticEmpire.Presentation
{
    /// <summary>Wires up all dependencies for the game.</summary>
    // Runs after all default-order MonoBehaviours (including every ScreenBase)
    // so their Awake() - which sets up CanvasGroup - has already completed
    // by the time this builds the container and calls ShowAsync().
    [DefaultExecutionOrder(1000)]
    public sealed class GameBootstrapper : LifetimeScope
    {
        [SerializeField] private FleetRepositorySO _fleetRepository;
        [SerializeField] private StationRepositorySO _stationRepository;
        [SerializeField] private ResourceRepositorySO _resourceRepository;
        [SerializeField] private GalaxyRepositorySO _galaxyRepository;
        [SerializeField] private ProgressionRepositorySO _progressionRepository;
        [SerializeField] private GalaxyMapPresenter _galaxyMapPresenter;
        [SerializeField] private StationBuilderPresenter _stationBuilderPresenter;
        [SerializeField] private BattlePresenter _battlePresenter;

        [SerializeField] private UIManager _uiManager;
        [SerializeField] private MainMenuScreen _mainMenuScreen;
        [SerializeField] private HUDScreen _hudScreen;
        [SerializeField] private GalaxyMapScreen _galaxyMapScreen;
        [SerializeField] private StationBuilderScreen _stationBuilderScreen;
        [SerializeField] private FleetManagementScreen _fleetManagementScreen;
        [SerializeField] private ShipBuilderScreen _shipBuilderScreen;
        [SerializeField] private BattleHUDScreen _battleHUDScreen;
        [SerializeField] private ProgressionScreen _progressionScreen;
        [SerializeField] private GameConfigSO _config;

        protected override void Configure(IContainerBuilder builder)
        {
            // Config is needed everywhere
            builder.RegisterInstance(_config);

            // First real consumer of IClock/SystemClock (added to Core
            // 2026-10-03 alongside MissionEntity, not registered until now -
            // see features/exploration.md Known gaps).
            builder.Register<IClock, SystemClock>(Lifetime.Singleton);

            // Repositories
            builder.RegisterInstance(_fleetRepository).As<IFleetRepository>();
            builder.RegisterInstance(_stationRepository).As<IStationRepository>();
            builder.RegisterInstance(_resourceRepository).As<IResourceRepository>();
            builder.RegisterInstance(_galaxyRepository).As<IGalaxyRepository>();
            builder.RegisterInstance(_progressionRepository).As<IProgressionRepository>();

            // Services
            builder.Register<IResourceService, ResourceProductionService>(Lifetime.Singleton);
            builder.Register<IStationService, StationService>(Lifetime.Singleton);
            builder.Register<IFleetService, FleetService>(Lifetime.Singleton);
            builder.Register<GalaxyGeneratorService>(Lifetime.Singleton);
            builder.Register<IGalaxyService, GalaxyService>(Lifetime.Singleton);
            builder.Register<CombatTickService>(Lifetime.Singleton);
            builder.Register<IBattleService, BattleService>(Lifetime.Singleton);

            // Enemy fleets / encounters - in-memory garrison state, same pattern
            // as FleetService's in-memory _fleets list (no persistence, BACKLOG-26)
            builder.Register<ISectorGarrisonRepository, SectorGarrisonRepository>(Lifetime.Singleton);
            builder.Register<EnemyFleetGeneratorService>(Lifetime.Singleton);
            builder.Register<IEncounterService, EncounterService>(Lifetime.Singleton);

            // Exploration - missions in-memory only, same pattern as Battle's
            // garrison state (no Infrastructure layer yet, see features/exploration.md)
            builder.Register<IMissionRepository, MissionRepository>(Lifetime.Singleton);
            builder.Register<IExplorationService, ExplorationService>(Lifetime.Singleton);

            // Progression (Stage 1e) - persisted via ProgressionRepositorySO,
            // unlike Exploration's in-memory-only MissionRepository above.
            builder.Register<IProgressionService, ProgressionService>(Lifetime.Singleton);

            // UI
            builder.RegisterComponent(_uiManager);
            builder.RegisterComponent(_mainMenuScreen);
            builder.RegisterComponent(_hudScreen);
            builder.RegisterComponent(_galaxyMapScreen);
            builder.RegisterComponent(_galaxyMapPresenter);
            builder.RegisterComponent(_stationBuilderScreen);
            builder.RegisterComponent(_stationBuilderPresenter);
            builder.RegisterComponent(_fleetManagementScreen);
            builder.RegisterComponent(_shipBuilderScreen);
            builder.RegisterComponent(_battleHUDScreen);
            builder.RegisterComponent(_battlePresenter);
            builder.RegisterComponent(_progressionScreen);

            builder.RegisterEntryPoint<GameEntryPoint>();
        }
    }
}
