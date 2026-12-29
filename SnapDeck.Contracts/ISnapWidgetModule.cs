using System;
using System.Windows;
using System.Windows.Media;

namespace SnapDeck.Contracts
{
    public static class SnapContractVersion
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

    public interface ISnapHostContext
    {
        string ActiveDataDir { get; }
        bool IsLightTheme { get; }
        void ShowToast(string message, string? actionLabel = null, Action? actionCallback = null, int durationMs = 2300);
        void RequestSideDrawerToggle();
        void RequestSettingsToggle();
    }

    public interface ISnapWidgetModule : IDisposable
    {
        int ContractApiVersion { get; }
        string Id { get; }
        string DisplayName { get; }
        string Version { get; }
        string DefaultHotkey { get; }
        string AccentColorHex { get; }
        bool SupportsSideDrawer { get; }

        ImageSource? GetIcon();
        void Initialize(ISnapHostContext host);
        FrameworkElement CreateMainView();
        FrameworkElement? CreateSideDrawer();
        FrameworkElement? CreateSettingsView();
        void ApplyTheme(bool isLight);
        void OnHeaderPillClicked() { }
        event Action<WidgetBadgeState>? BadgeChanged;
    }
}
