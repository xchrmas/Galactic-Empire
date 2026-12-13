// Progression overlay - shows all milestones with a checkmark/dash for
// complete/incomplete. Plain read-only list, no interactive buttons (the
// milestones themselves are completed elsewhere - dispatching a fleet,
// winning a battle, claiming a sector, building a ship, installing a
// module - this screen only displays progress toward them). Same
// ScreenBase/UIDocument shape as every other *Screen.cs in this folder;
// opened via a HUD button like Galaxy/Station/Fleet, not a persistent
// always-visible panel (user's choice - see HUDScreen wiring).

using GalacticEmpire.Feature.Progression.Application;
using GalacticEmpire.Feature.Progression.Domain;
using GalacticEmpire.Feature.UI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace GalacticEmpire.Feature.UI.Screens
{
    /// <summary>Progression overlay - milestone checklist (Stage 1e).</summary>
    public sealed class ProgressionScreen : ScreenBase
    {
        [SerializeField] private UIDocument _document;

        private Label _summaryLabel;
        private ScrollView _milestoneList;

        private IProgressionService _progressionService;
        private bool _uiInitialized;

        // Display text for each milestone - kept here rather than on the
        // Domain enum itself, since Domain stays free of presentation
        // concerns (same reasoning as SectorType/FleetStatus having no
        // display-text method on the Domain side).
        private static readonly (MilestoneType Milestone, string Label)[] MilestoneDisplayOrder =
        {
            (MilestoneType.FirstDispatch, "Dispatch a fleet to a sector"),
            (MilestoneType.FirstDiscovery, "Discover a sector"),
            (MilestoneType.FirstBattleWon, "Win a battle"),
            (MilestoneType.FirstClaim, "Claim a sector"),
            (MilestoneType.FirstShipBuilt, "Build a new fleet"),
            (MilestoneType.FirstModuleInstalled, "Install a ship module")
        };

        public void Initialize(IProgressionService progressionService)
        {
            _progressionService = progressionService;
        }

        protected override void OnShow()
        {
            InitializeUIIfNeeded();
            Refresh();
        }

        private void InitializeUIIfNeeded()
        {
            if (_uiInitialized)
                return;

            if (_document == null)
            {
                Debug.LogError("[ProgressionScreen] UIDocument not assigned.");
                return;
            }

            var root = _document.rootVisualElement;

            if (root == null)
            {
                Debug.LogError("[ProgressionScreen] rootVisualElement is null. UIDocument may not be enabled yet.");
                return;
            }

            _summaryLabel = root.Q<Label>("progression-summary");
            _milestoneList = root.Q<ScrollView>("milestone-list");

            // Only latch _uiInitialized once both elements are actually found.
            // UIDocument can report a non-null rootVisualElement before its
            // UXML tree has finished building (observed live: OnShow() ran
            // with root != null but progression-summary/milestone-list not
            // yet queryable) - latching early left this screen permanently
            // blank, since InitializeUIIfNeeded() short-circuits on
            // _uiInitialized before ever re-querying. Retrying on every
            // OnShow() until both are found costs nothing once they are.
            if (_summaryLabel == null || _milestoneList == null)
            {
                Debug.LogWarning("[ProgressionScreen] progression-summary/milestone-list not found yet - will retry on next OnShow().");
                return;
            }

            _uiInitialized = true;
        }

        /// <summary>Rebuilds the milestone list from current service state.</summary>
        public void Refresh()
        {
            if (_milestoneList == null || _progressionService == null)
                return;

            var progress = _progressionService.GetProgress();

            _summaryLabel.text = $"{progress.CompletedCount} / {ProgressionEntity.TotalMilestoneCount} complete";

            _milestoneList.Clear();

            foreach (var (milestone, label) in MilestoneDisplayOrder)
                _milestoneList.Add(BuildMilestoneRow(label, progress.IsCompleted(milestone)));
        }

        private static VisualElement BuildMilestoneRow(string label, bool isComplete)
        {
            var row = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center,
                    marginBottom = 6,
                    paddingTop = 6,
                    paddingBottom = 6,
                    paddingLeft = 10,
                    paddingRight = 10,
                    backgroundColor = isComplete
                        ? new Color(30f / 255f, 80f / 255f, 60f / 255f, 0.6f)
                        : new Color(20f / 255f, 30f / 255f, 50f / 255f, 0.8f),
                    borderTopLeftRadius = 3,
                    borderTopRightRadius = 3,
                    borderBottomLeftRadius = 3,
                    borderBottomRightRadius = 3
                }
            };

            row.Add(new Label(isComplete ? "✓" : "—")
            {
                style =
                {
                    fontSize = 14,
                    marginRight = 10,
                    color = isComplete
                        ? new Color(150f / 255f, 255f / 255f, 180f / 255f)
                        : new Color(120f / 255f, 120f / 255f, 140f / 255f),
                    unityFontStyleAndWeight = FontStyle.Bold
                }
            });

            row.Add(new Label(label)
            {
                style =
                {
                    fontSize = 12,
                    color = isComplete
                        ? new Color(200f / 255f, 255f / 255f, 220f / 255f)
                        : new Color(180f / 255f, 180f / 255f, 200f / 255f)
                }
            });

            return row;
        }
    }
}
