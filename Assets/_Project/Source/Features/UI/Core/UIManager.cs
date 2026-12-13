// Central screen manager - controls which screen is visible.
// Only one screen can be active at a time (except HUD which overlays everything).
//
// BACKLOG-33 fix: the base ShowAsync/ToggleAsync/_currentScreen pair below
// hides whatever was shown last via that same pair - this is correct for the
// MainMenu -> HUD transition (there's genuinely only one at a time), but was
// being reused for Galaxy/Station/Fleet/ShipBuilder/Progression too, which
// meant opening any of those hid the HUD underneath it, contradicting this
// file's own header comment. Fix: those overlay screens now go through
// ShowOverlayAsync/ToggleOverlayAsync, which track a SEPARATE _currentOverlay
// field - HUD is never assigned to it and is never hidden by it. HUD still
// goes through the original ShowAsync (MainMenu -> HUD only needs one
// "current" screen swapped once, not overlay-style toggling).

using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using GalacticEmpire.Core;
using UnityEngine;

namespace GalacticEmpire.Feature.UI.Core
{
    /// <summary>Manages screen transitions across the entire game UI.</summary>
    public sealed class UIManager : MonoBehaviour
    {
        // All screens registered at startup
        private readonly Dictionary<Type, IScreen> _screens = new();

        private IScreen _currentScreen;
        private IScreen _currentOverlay;

        /// <summary>Register a screen so UIManager can show/hide it.</summary>
        public void Register<T>(T screen) where T : IScreen
        {
            _screens[typeof(T)] = screen;
            GELogger.Info(LogCategory.UI, $"Screen registered: {typeof(T).Name}");
        }

        /// <summary>Show a screen - hides the current one first.</summary>
        public async UniTask ShowAsync<T>() where T : IScreen
        {
            if (!_screens.TryGetValue(typeof(T), out var screen))
            {
                GELogger.Error(LogCategory.UI, $"Screen not registered: {typeof(T).Name}");
                return;
            }

            // Hide current screen before showing the new one
            if (_currentScreen != null && _currentScreen.IsVisible)
                await _currentScreen.HideAsync();

            _currentScreen = screen;
            await screen.ShowAsync();

            GELogger.Info(LogCategory.UI, $"Showing screen: {typeof(T).Name}");
        }

        /// <summary>Hide a specific screen without showing another.</summary>
        public async UniTask HideAsync<T>() where T : IScreen
        {
            if (!_screens.TryGetValue(typeof(T), out var screen))
                return;

            if (screen.IsVisible)
                await screen.HideAsync();
        }

        /// <summary>
        /// Toggles a screen open/closed - hides it if already visible, otherwise
        /// shows it via ShowAsync (which hides whatever else was open first).
        /// Use this for mutually-exclusive overlay buttons (Galaxy/Station/Fleet)
        /// instead of calling the screen's ShowAsync/HideAsync directly, or two
        /// overlays end up visible at once (the ScreenBase CanvasGroup fade only
        /// controls that one screen's own alpha - it has no idea another screen
        /// is also on).
        /// </summary>
        public async UniTask ToggleAsync<T>() where T : IScreen
        {
            if (!_screens.TryGetValue(typeof(T), out var screen))
            {
                GELogger.Error(LogCategory.UI, $"Screen not registered: {typeof(T).Name}");
                return;
            }

            if (screen.IsVisible)
            {
                await screen.HideAsync();

                if (ReferenceEquals(_currentScreen, screen))
                    _currentScreen = null;
            }
            else
            {
                await ShowAsync<T>();
            }
        }

        /// <summary>Returns true if the given screen is currently visible.</summary>
        public bool IsVisible<T>() where T : IScreen
        {
            return _screens.TryGetValue(typeof(T), out var screen) && screen.IsVisible;
        }

        /// <summary>
        /// Shows an overlay screen (Galaxy/Station/Fleet/ShipBuilder/Progression) -
        /// hides whatever other overlay was open first, but never touches HUD or
        /// _currentScreen. This is the BACKLOG-33 fix: the base ShowAsync hides
        /// _currentScreen unconditionally, which is right for MainMenu -> HUD but
        /// wrong for overlays stacked above HUD - HUD must stay visible underneath.
        /// </summary>
        public async UniTask ShowOverlayAsync<T>() where T : IScreen
        {
            if (!_screens.TryGetValue(typeof(T), out var screen))
            {
                GELogger.Error(LogCategory.UI, $"Screen not registered: {typeof(T).Name}");
                return;
            }

            if (_currentOverlay != null && _currentOverlay.IsVisible && !ReferenceEquals(_currentOverlay, screen))
                await _currentOverlay.HideAsync();

            _currentOverlay = screen;
            await screen.ShowAsync();

            GELogger.Info(LogCategory.UI, $"Showing overlay: {typeof(T).Name}");
        }

        /// <summary>
        /// Toggles an overlay screen open/closed, same shape as ToggleAsync but
        /// tracking _currentOverlay instead of _currentScreen - see ShowOverlayAsync.
        /// </summary>
        public async UniTask ToggleOverlayAsync<T>() where T : IScreen
        {
            if (!_screens.TryGetValue(typeof(T), out var screen))
            {
                GELogger.Error(LogCategory.UI, $"Screen not registered: {typeof(T).Name}");
                return;
            }

            if (screen.IsVisible)
            {
                await screen.HideAsync();

                if (ReferenceEquals(_currentOverlay, screen))
                    _currentOverlay = null;
            }
            else
            {
                await ShowOverlayAsync<T>();
            }
        }
    }
}
