using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace CamTune
{
    public sealed class ThemeBrushSet
    {
        public SolidColorBrush CardBg { get; init; } = null!;
        public SolidColorBrush CardBorder { get; init; } = null!;
        public SolidColorBrush SectionBg { get; init; } = null!;
        public SolidColorBrush SystemSectionBg { get; init; } = null!;
        public SolidColorBrush SectionBorder { get; init; } = null!;
        public SolidColorBrush ControlBg { get; init; } = null!;
        public SolidColorBrush ControlBorder { get; init; } = null!;
        public SolidColorBrush PopoverBg { get; init; } = null!;
        public SolidColorBrush ScrimBg { get; init; } = null!;
        public SolidColorBrush TextPrimary { get; init; } = null!;
        public SolidColorBrush TextSecondary { get; init; } = null!;
        public SolidColorBrush Accent { get; init; } = null!;
        public SolidColorBrush AccentFg { get; init; } = null!;
        public SolidColorBrush AccentBg { get; init; } = null!;
        public SolidColorBrush Success { get; init; } = null!;
        public SolidColorBrush SuccessFg { get; init; } = null!;
        public SolidColorBrush SuccessBg { get; init; } = null!;
        public SolidColorBrush Error { get; init; } = null!;
        public SolidColorBrush ErrorBg { get; init; } = null!;
        public SolidColorBrush HoverOverlay { get; init; } = null!;
        public SolidColorBrush PressOverlay { get; init; } = null!;
        public SolidColorBrush ToastBg { get; init; } = null!;
        public SolidColorBrush ToastText { get; init; } = null!;
        public SolidColorBrush SliderTrack { get; init; } = null!;
        public SolidColorBrush SliderThumbBg { get; init; } = null!;
        public SolidColorBrush SliderThumbBorder { get; init; } = null!;
        public SolidColorBrush ScrollThumb { get; init; } = null!;
        public SolidColorBrush ScrollThumbHover { get; init; } = null!;
        public SolidColorBrush ScrollThumbDrag { get; init; } = null!;
        public SolidColorBrush SwitchTrackOff { get; init; } = null!;
        public SolidColorBrush SwitchBorderOff { get; init; } = null!;
        public SolidColorBrush SwitchKnobOff { get; init; } = null!;
        public SolidColorBrush CheckBoxBorder { get; init; } = null!;
        public SolidColorBrush FocusRing { get; init; } = null!;
        public double ShadowOpacity { get; init; }
    }

    public static class ThemePalette
    {
        private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        public static readonly ThemeBrushSet Dark = new ThemeBrushSet
        {
            CardBg = Freeze(0xF5, 0x19, 0x1C, 0x24),
            CardBorder = Freeze(0x38, 0xFF, 0xFF, 0xFF),
            SectionBg = Freeze(0x14, 0xFF, 0xFF, 0xFF),
            SystemSectionBg = Freeze(0x0C, 0x60, 0xCD, 0xFF),
            SectionBorder = Freeze(0x1E, 0xFF, 0xFF, 0xFF),
            ControlBg = Freeze(0xFF, 0x20, 0x24, 0x2E),
            ControlBorder = Freeze(0xFF, 0x2C, 0x32, 0x42),
            PopoverBg = Freeze(0xFA, 0x1C, 0x20, 0x2B),
            ScrimBg = Freeze(0x8F, 0x09, 0x0C, 0x12),
            TextPrimary = Freeze(0xFF, 0xEE, 0xF1, 0xF7),
            TextSecondary = Freeze(0xFF, 0x9A, 0xA3, 0xB5),
            Accent = Freeze(0xFF, 0x60, 0xCD, 0xFF),
            AccentFg = Freeze(0xFF, 0x09, 0x13, 0x1C),
            AccentBg = Freeze(0x2A, 0x60, 0xCD, 0xFF),
            Success = Freeze(0xFF, 0x6E, 0xE7, 0xB7),
            SuccessFg = Freeze(0xFF, 0x08, 0x20, 0x18),
            SuccessBg = Freeze(0x24, 0x6E, 0xE7, 0xB7),
            Error = Freeze(0xFF, 0xF8, 0x71, 0x71),
            ErrorBg = Freeze(0x2D, 0xEF, 0x44, 0x44),
            HoverOverlay = Freeze(0x1C, 0xFF, 0xFF, 0xFF),
            PressOverlay = Freeze(0x2B, 0xFF, 0xFF, 0xFF),
            ToastBg = Freeze(0xF5, 0x16, 0x2A, 0x38),
            ToastText = Freeze(0xFF, 0xEE, 0xF1, 0xF7),
            SliderTrack = Freeze(0x2C, 0xFF, 0xFF, 0xFF),
            SliderThumbBg = Freeze(0xFF, 0x2A, 0x2E, 0x38),
            SliderThumbBorder = Freeze(0x48, 0xFF, 0xFF, 0xFF),
            ScrollThumb = Freeze(0x44, 0xFF, 0xFF, 0xFF),
            ScrollThumbHover = Freeze(0x78, 0x60, 0xCD, 0xFF),
            ScrollThumbDrag = Freeze(0xAA, 0x60, 0xCD, 0xFF),
            SwitchTrackOff = Freeze(0xFF, 0x20, 0x24, 0x2E),
            SwitchBorderOff = Freeze(0x48, 0xFF, 0xFF, 0xFF),
            SwitchKnobOff = Freeze(0xFF, 0xB5, 0xBE, 0xCE),
            CheckBoxBorder = Freeze(0x48, 0xFF, 0xFF, 0xFF),
            FocusRing = Freeze(0x99, 0x60, 0xCD, 0xFF),
            ShadowOpacity = 0.58
        };

        public static readonly ThemeBrushSet Light = new ThemeBrushSet
        {
            CardBg = Freeze(0xF7, 0xF9, 0xFA, 0xFD),
            CardBorder = Freeze(0x24, 0x16, 0x1B, 0x26),
            SectionBg = Freeze(0x0A, 0x16, 0x1B, 0x26),
            SystemSectionBg = Freeze(0x0D, 0x00, 0x67, 0xC0),
            SectionBorder = Freeze(0x1A, 0x16, 0x1B, 0x26),
            ControlBg = Freeze(0xFF, 0xFF, 0xFF, 0xFF),
            ControlBorder = Freeze(0xFF, 0xD0, 0xD7, 0xE4),
            PopoverBg = Freeze(0xFA, 0xFF, 0xFF, 0xFF),
            ScrimBg = Freeze(0x47, 0x0F, 0x17, 0x2A),
            TextPrimary = Freeze(0xFF, 0x16, 0x1B, 0x26),
            TextSecondary = Freeze(0xFF, 0x5A, 0x65, 0x7B),
            Accent = Freeze(0xFF, 0x00, 0x67, 0xC0),
            AccentFg = Freeze(0xFF, 0xFF, 0xFF, 0xFF),
            AccentBg = Freeze(0x1C, 0x00, 0x67, 0xC0),
            Success = Freeze(0xFF, 0x0F, 0x7B, 0x4C),
            SuccessFg = Freeze(0xFF, 0xFF, 0xFF, 0xFF),
            SuccessBg = Freeze(0x1C, 0x0F, 0x7B, 0x4C),
            Error = Freeze(0xFF, 0xC4, 0x2B, 0x1C),
            ErrorBg = Freeze(0x1C, 0xC4, 0x2B, 0x1C),
            HoverOverlay = Freeze(0x0D, 0x00, 0x00, 0x00),
            PressOverlay = Freeze(0x1A, 0x00, 0x00, 0x00),
            ToastBg = Freeze(0xF5, 0x18, 0x22, 0x30),
            ToastText = Freeze(0xFF, 0xEE, 0xF1, 0xF7),
            SliderTrack = Freeze(0x26, 0x16, 0x1B, 0x26),
            SliderThumbBg = Freeze(0xFF, 0xFF, 0xFF, 0xFF),
            SliderThumbBorder = Freeze(0x40, 0x16, 0x1B, 0x26),
            ScrollThumb = Freeze(0x44, 0x16, 0x1B, 0x26),
            ScrollThumbHover = Freeze(0x88, 0x00, 0x67, 0xC0),
            ScrollThumbDrag = Freeze(0xBB, 0x00, 0x67, 0xC0),
            SwitchTrackOff = Freeze(0xFF, 0xE2, 0xE7, 0xF0),
            SwitchBorderOff = Freeze(0x66, 0x5A, 0x65, 0x7B),
            SwitchKnobOff = Freeze(0xFF, 0x5A, 0x65, 0x7B),
            CheckBoxBorder = Freeze(0x70, 0x5A, 0x65, 0x7B),
            FocusRing = Freeze(0x99, 0x00, 0x67, 0xC0),
            ShadowOpacity = 0.22
        };

        public static bool IsSystemLightTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath, false);
                object? val = key?.GetValue("AppsUseLightTheme");
                if (val is int i) return i == 1;
                if (val != null && int.TryParse(val.ToString(), out int parsed)) return parsed == 1;
            }
            catch { }
            return false;
        }

        public static bool ResolveIsLight(string? preference)
        {
            if (string.Equals(preference, "Light", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(preference, "Dark", StringComparison.OrdinalIgnoreCase)) return false;
            return IsSystemLightTheme();
        }

        public static ThemeBrushSet ApplyToResources(ResourceDictionary resources, bool isLight)
        {
            var p = isLight ? Light : Dark;
            resources["BrushCardBg"] = p.CardBg;
            resources["BrushCardBorder"] = p.CardBorder;
            resources["BrushSectionBg"] = p.SectionBg;
            resources["BrushSystemSectionBg"] = p.SystemSectionBg;
            resources["BrushSectionBorder"] = p.SectionBorder;
            resources["BrushControlBg"] = p.ControlBg;
            resources["BrushControlBorder"] = p.ControlBorder;
            resources["BrushPopoverBg"] = p.PopoverBg;
            resources["BrushScrimBg"] = p.ScrimBg;
            resources["BrushTextPrimary"] = p.TextPrimary;
            resources["BrushTextSecondary"] = p.TextSecondary;
            resources["BrushAccent"] = p.Accent;
            resources["BrushAccentFg"] = p.AccentFg;
            resources["BrushAccentBg"] = p.AccentBg;
            resources["BrushSuccess"] = p.Success;
            resources["BrushSuccessFg"] = p.SuccessFg;
            resources["BrushSuccessBg"] = p.SuccessBg;
            resources["BrushError"] = p.Error;
            resources["BrushErrorBg"] = p.ErrorBg;
            resources["BrushHoverOverlay"] = p.HoverOverlay;
            resources["BrushPressOverlay"] = p.PressOverlay;
            resources["BrushToastBg"] = p.ToastBg;
            resources["BrushToastText"] = p.ToastText;
            resources["BrushSliderTrack"] = p.SliderTrack;
            resources["BrushSliderThumbBg"] = p.SliderThumbBg;
            resources["BrushSliderThumbBorder"] = p.SliderThumbBorder;
            resources["BrushScrollThumb"] = p.ScrollThumb;
            resources["BrushScrollThumbHover"] = p.ScrollThumbHover;
            resources["BrushScrollThumbDrag"] = p.ScrollThumbDrag;
            resources["BrushSwitchTrackOff"] = p.SwitchTrackOff;
            resources["BrushSwitchBorderOff"] = p.SwitchBorderOff;
            resources["BrushSwitchKnobOff"] = p.SwitchKnobOff;
            resources["BrushCheckBoxBorder"] = p.CheckBoxBorder;
            resources["BrushFocusRing"] = p.FocusRing;
            return p;
        }

        private static readonly string[] AliasNoiseTokens =
        {
            "HD Pro Webcam",
            "HD Webcam",
            "USB Video Device",
            "Integrated Webcam",
            "Integrated Camera",
            "Webcam",
            "Camera",
            "(R)",
            "(TM)"
        };

        /// <summary>
        /// Generates a crisp short chip label (e.g., "NexiGo HelloCam Pro Camera" -> "NexiGo HelloCam",
        /// "Surface Camera Front" -> "Surface Front").
        /// </summary>
        public static string GenerateDefaultAlias(string? friendlyName)
        {
            if (string.IsNullOrWhiteSpace(friendlyName)) return "Camera";
            string s = friendlyName.Trim();
            foreach (string token in AliasNoiseTokens)
            {
                s = s.Replace(token, string.Empty, StringComparison.OrdinalIgnoreCase);
            }
            s = string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            s = s.Trim('-', ' ', '(', ')', '.');

            if (string.IsNullOrWhiteSpace(s)) s = friendlyName.Trim();
            return s.Length <= 16 ? s : s.Substring(0, 16).TrimEnd();
        }

        private static SolidColorBrush Freeze(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
