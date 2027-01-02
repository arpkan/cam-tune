using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace PopDeck.Contracts
{
    public static class PopContractVersion
    {
        public const int Current = 1;
    }

    public enum WidgetBadgeSeverity
    {
        None,
        Active,
        Warning,
        Error
    }

    public sealed class WidgetBadgeState
    {
        public WidgetBadgeSeverity Severity { get; init; } = WidgetBadgeSeverity.None;
        public string? PillText { get; init; }
        public string? Tooltip { get; init; }
        public bool HasAlert { get; init; }
    }

    public interface IPopHostContext
    {
        /// <summary>
        /// Active portable directory where this module stores its collision-free &lt;app&gt;-settings.json
        /// and auxiliary cache/data files.
        /// </summary>
        string ActiveDataDir { get; }

        /// <summary>Current resolved Fluent theme (true = Light, false = Dark).</summary>
        bool IsLightTheme { get; }

        /// <summary>Shows a non-resizing floating toast inside the hosting PopDeck card or popout window.</summary>
        void ShowToast(string message, string? actionLabel = null, Action? actionCallback = null, int durationMs = 2300);

        /// <summary>Requests toggling the module's secondary sidecar drawer (e.g., CamTune Preview or CalQuick Agenda).</summary>
        void RequestSideDrawerToggle();

        /// <summary>Requests opening or closing the module's settings panel.</summary>
        void RequestSettingsToggle();
    }

    /// <summary>
    /// Minimal additive-only plugin interface implemented by native PopDeck widget modules
    /// (AudioRoute, CamTune, CalQuick, TimePulse, JotPad, and future suite utilities).
    /// </summary>
    public interface IPopWidgetModule : IDisposable
    {
        int ContractApiVersion { get; }
        string Id { get; }
        string DisplayName { get; }
        string Version { get; }
        string DefaultHotkey { get; }
        string AccentColorHex { get; }
        bool SupportsSideDrawer { get; }

        ImageSource? GetIcon();

        void Initialize(IPopHostContext host);

        /// <summary>
        /// Returns the live re-parentable main WPF body element (hosted in PopDeck's Unified Drawer,
        /// All-Docked view, or an independent PopoutHostWindow without losing state).
        /// </summary>
        FrameworkElement CreateMainView();

        /// <summary>Optional live secondary sidecar view (e.g. CamTune Live Preview or CalQuick Day Agenda).</summary>
        FrameworkElement? CreateSideDrawer();

        /// <summary>Optional module-specific Settings UI panel.</summary>
        FrameworkElement? CreateSettingsView();

        /// <summary>Applies live Dark/Light theme updates.</summary>
        void ApplyTheme(bool isLight);

        /// <summary>
        /// Optional: Toggles between Compact (for PopDeck All-Docked Bento/Board cards)
        /// and Full density in-place via Visibility.Collapsed without resetting live state.
        /// </summary>
        void SetCompactMode(bool isCompact) { }

        /// <summary>Optional action invoked when the user clicks the module's header alert pill.</summary>
        void OnHeaderPillClicked() { }

        /// <summary>
        /// Optional: called after PopDeck opened this widget with the widget's own shortcut, so it can put the cursor
        /// where one types. Not called when the widget is opened by a click.
        /// </summary>
        void OnOpenedByShortcut() { }

        /// <summary>
        /// Optional: asked when the widget's own shortcut is pressed while the widget is open. False: PopDeck hides it.
        /// True: it stays open and OnOpenedByShortcut is called, for a widget whose cursor is not yet where one types.
        /// </summary>
        bool StaysOpenOnShortcut => false;

        /// <summary>
        /// Optional: a key was pressed while the cursor is in this widget. Called before PopDeck uses the key itself;
        /// set Handled to keep it, for example for an Esc that takes back a change and must not close the drawer.
        /// </summary>
        void OnPreviewKeyDown(KeyEventArgs e) { }

        /// <summary>Raised whenever the module's live status dot or header countdown/alert pill changes.</summary>
        event Action<WidgetBadgeState>? BadgeChanged;
    }
}
