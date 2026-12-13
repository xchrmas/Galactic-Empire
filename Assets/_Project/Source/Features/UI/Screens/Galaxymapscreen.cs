// Galaxy map screen - shows sector info when the player clicks a sector.
// Lets the player pick an idle fleet and dispatch it to the selected sector.
//
// Does NOT reference IEncounterService or BattlePresenter directly - both
// live in Battle.Application/Battle.Presentation, and Battle.Presentation
// references UI.Screens (for BattleHUDScreen), so a direct reference back
// from here would create a circular assembly dependency (UI.Screens ->
// Battle.Presentation -> UI.Screens), which Unity refuses to compile.
// Instead this raises OnFleetDispatchedToSector, and GameEntryPoint (which
// already references every layer) wires the encounter check from there.
// See features/battle.md for the full encounter flow.
//
// 2026-10-21 (Stage 1d, Claiming, Variant C): added a CLAIM button next to
// Dispatch. Same circular-dependency constraint applies to the "is this
// sector's garrison cleared" check as already applies to
// _isBattleInProgress - GameEntryPoint wires SetSectorClearCheck the same
// way it wires SetBattleInProgressCheck.

using System;
using System.Linq;
using GalacticEmpire.Feature.Fleet.Application;
using GalacticEmpire.Feature.Fleet.Domain;
using GalacticEmpire.Feature.Galaxy.Application;
using GalacticEmpire.Feature.Galaxy.Domain;
using GalacticEmpire.Feature.UI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace GalacticEmpire.Feature.UI.Screens
{
    /// <summary>Galaxy map overlay - sector info panel, fleet dispatch, sector claiming.</summary>
    public sealed class GalaxyMapScreen : ScreenBase
    {
        [SerializeField] private UIDocument _document;

        private VisualElement _sectorPanel;
        private Label _sectorName;
        private Label _sectorType;
        private Label _sectorRichness;
        private Label _sectorThreat;
        private Label _sectorStatus;
        private DropdownField _fleetDropdown;
        private Button _dispatchButton;
        private Label _dispatchFeedback;
        private Button _claimButton;

        private IFleetService _fleetService;
        private IGalaxyService _galaxyService;
        private bool _uiInitialized;

        // Set by GameEntryPoint via SetBattleInProgressCheck - lets this screen
        // block Dispatch while a battle is running without referencing
        // BattlePresenter directly (see the circular-dependency note above).
        private Func<bool> _isBattleInProgress;

        // Set by GameEntryPoint via SetSectorClearCheck (Stage 1d) - lets this
        // screen know whether a sector's garrison is cleared, without
        // referencing IEncounterService directly (same constraint as above).
        private Func<Guid, bool> _isSectorClear;

        private SectorEntity _selectedSector;
        private FleetEntity[] _idleFleets = Array.Empty<FleetEntity>();

        // Raised after the screen finishes its show/hide fade - GalaxyMapPresenter
        // uses these to move the camera to/from the galaxy map view
        public event Action OnShown;
        public event Action OnHidden;

        // Raised right after a successful Dispatch - GameEntryPoint subscribes
        // to this to check IEncounterService and hand off to BattlePresenter,
        // keeping this screen free of any Battle-layer reference.
        public event Action<FleetEntity, Guid> OnFleetDispatchedToSector;

        // Raised right after a successful Claim (Stage 1e, Progression) -
        // GameEntryPoint subscribes to report the FirstClaim milestone,
        // keeping this screen free of any Progression-layer reference, same
        // shape as OnFleetDispatchedToSector above.
        public event Action OnSectorClaimed;

        public void Initialize(IFleetService fleetService, IGalaxyService galaxyService)
        {
            _fleetService = fleetService;
            _galaxyService = galaxyService;
        }

        /// <summary>
        /// Lets GameEntryPoint plug in a "is a battle currently running" check
        /// without this screen needing to reference BattlePresenter's type.
        /// </summary>
        public void SetBattleInProgressCheck(Func<bool> isBattleInProgress)
        {
            _isBattleInProgress = isBattleInProgress;
        }

        /// <summary>
        /// Lets GameEntryPoint plug in a "is this sector's garrison cleared"
        /// check (Stage 1d) without this screen needing to reference
        /// IEncounterService directly.
        /// </summary>
        public void SetSectorClearCheck(Func<Guid, bool> isSectorClear)
        {
            _isSectorClear = isSectorClear;
        }

        protected override void OnShow()
        {
            InitializeUIIfNeeded();
            OnShown?.Invoke();
        }

        protected override void OnHide()
        {
            OnHidden?.Invoke();
        }

        private void InitializeUIIfNeeded()
        {
            if (_uiInitialized)
                return;

            if (_document == null)
            {
                Debug.LogError("[GalaxyMapScreen] UIDocument not assigned.");
                return;
            }

            var root = _document.rootVisualElement;

            if (root == null)
            {
                Debug.LogError("[GalaxyMapScreen] rootVisualElement is null. UIDocument may not be enabled yet.");
                return;
            }

            _sectorPanel = root.Q<VisualElement>("sector-panel");
            _sectorName = root.Q<Label>("sector-name");
            _sectorType = root.Q<Label>("sector-type");
            _sectorRichness = root.Q<Label>("sector-richness");
            _sectorThreat = root.Q<Label>("sector-threat");
            _sectorStatus = root.Q<Label>("sector-status");
            _fleetDropdown = root.Q<DropdownField>("fleet-dropdown");
            _dispatchButton = root.Q<Button>("dispatch-button");
            _dispatchFeedback = root.Q<Label>("dispatch-feedback");
            _claimButton = root.Q<Button>("claim-button");

            if (_dispatchButton != null)
                _dispatchButton.clicked += HandleDispatchPressed;

            if (_claimButton != null)
                _claimButton.clicked += HandleClaimPressed;

            _uiInitialized = true;
        }

        /// <summary>Call this from GalaxyMapPresenter when the player clicks a sector.</summary>
        public void ShowSectorInfo(SectorEntity sector)
        {
            _selectedSector = sector;

            if (_sectorPanel == null)
                return;

            _sectorPanel.style.display = DisplayStyle.Flex;

            _sectorName.text = sector.Name;

            // Frontier sectors (reachable but not yet discovered) hide their
            // real type/richness/threat - that's what "undiscovered" means.
            // The player can still see the sector exists and Dispatch to it;
            // only the Domain data stays hidden until a mission discovers it
            // on arrival (see features/exploration.md).
            if (sector.IsDiscovered)
            {
                _sectorType.text = $"Type: {sector.Type}";
                _sectorRichness.text = $"Resource Richness: {sector.ResourceRichness * 100f:F0}%";
                _sectorThreat.text = $"Threat Level: {sector.ThreatLevel * 100f:F0}%";
                _sectorStatus.text = sector.IsOwned ? "Owned" : "Unowned";
            }
            else
            {
                _sectorType.text = "Type: Unknown";
                _sectorRichness.text = "Resource Richness: ?";
                _sectorThreat.text = "Threat Level: ?";
                _sectorStatus.text = "Undiscovered - dispatch a fleet to explore";
            }

            _dispatchFeedback.text = "";

            RefreshFleetDropdown();
            RefreshClaimButton();
        }

        private void RefreshFleetDropdown()
        {
            if (_fleetService == null || _fleetDropdown == null)
                return;

            _idleFleets = _fleetService.GetAll()
                .Where(f => f.Status == FleetStatus.Idle)
                .ToArray();

            var names = _idleFleets.Select(f => f.Name).ToList();

            _fleetDropdown.choices = names;
            _fleetDropdown.value = names.Count > 0 ? names[0] : "";
            _fleetDropdown.SetEnabled(names.Count > 0);

            if (_dispatchButton != null)
                _dispatchButton.SetEnabled(names.Count > 0);
        }

        /// <summary>
        /// Stage 1d - the CLAIM button is visible only for a discovered,
        /// unowned sector, and enabled only once its garrison (if any) is
        /// cleared. A sector that was never dangerous (safe/low-threat) is
        /// claimable immediately on discovery - see IEncounterService.
        /// IsSectorClear for why that's correct, not a loophole.
        /// </summary>
        private void RefreshClaimButton()
        {
            if (_claimButton == null || _selectedSector == null)
                return;

            bool canShow = _selectedSector.IsDiscovered && !_selectedSector.IsOwned;
            _claimButton.style.display = canShow ? DisplayStyle.Flex : DisplayStyle.None;

            if (!canShow)
                return;

            bool isClear = _isSectorClear == null || _isSectorClear(_selectedSector.Id);
            _claimButton.SetEnabled(isClear);
            _claimButton.text = isClear ? "CLAIM" : "CLAIM (garrison present)";
        }

        private void HandleDispatchPressed()
        {
            if (_selectedSector == null || _fleetDropdown == null)
                return;

            var fleet = _idleFleets.FirstOrDefault(f => f.Name == _fleetDropdown.value);

            if (fleet == null)
            {
                _dispatchFeedback.text = "Select a fleet first.";
                return;
            }

            if (_isBattleInProgress != null && _isBattleInProgress())
            {
                _dispatchFeedback.text = "A battle is already in progress.";
                return;
            }

            try
            {
                var dispatchedFleet = _fleetService.Dispatch(new DispatchFleetCommand(fleet.Id, _selectedSector.Id));
                _dispatchFeedback.text = $"{fleet.Name} dispatched to {_selectedSector.Name}.";
                RefreshFleetDropdown();

                OnFleetDispatchedToSector?.Invoke(dispatchedFleet, _selectedSector.Id);
            }
            catch (InvalidOperationException ex)
            {
                _dispatchFeedback.text = ex.Message;
            }
        }

        private void HandleClaimPressed()
        {
            if (_selectedSector == null || _galaxyService == null)
                return;

            if (_isSectorClear != null && !_isSectorClear(_selectedSector.Id))
            {
                _dispatchFeedback.text = "Clear the sector's garrison before claiming it.";
                return;
            }

            try
            {
                var claimed = _galaxyService.ClaimSector(_selectedSector.Id);
                _dispatchFeedback.text = $"{claimed.Name} claimed!";
                ShowSectorInfo(claimed);
                OnSectorClaimed?.Invoke();
            }
            catch (InvalidOperationException ex)
            {
                _dispatchFeedback.text = ex.Message;
            }
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();

            if (_dispatchButton != null)
                _dispatchButton.clicked -= HandleDispatchPressed;

            if (_claimButton != null)
                _claimButton.clicked -= HandleClaimPressed;
        }
    }
}
