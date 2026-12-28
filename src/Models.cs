using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace CamTune
{
    public enum CameraPropertyId
    {
        // Lens & Focus (IAMCameraControl)
        Focus,
        Exposure,
        Zoom,
        Pan,
        Tilt,
        Roll,
        Iris,

        // Image Basics (IAMVideoProcAmp)
        Brightness,
        Contrast,
        WhiteBalance,
        Saturation,
        Sharpness,
        BacklightCompensation,
        Gain,
        Gamma,
        Hue
    }

    public enum PropertySection
    {
        FocusAndLens,
        ImageBasics,
        More
    }

    public sealed class CameraPropertyState
    {
        public CameraPropertyId Id { get; init; }
        public string Label { get; init; } = string.Empty;
        public PropertySection Section { get; init; }
        public bool IsSupported { get; init; }
        public int Min { get; init; }
        public int Max { get; init; }
        public int Step { get; init; } = 1;
        public int Default { get; init; }
        public bool SupportsAuto { get; init; }
        public bool SupportsManual { get; init; }
        public bool DefaultAuto { get; init; }
        public int Value { get; set; }
        public bool IsAuto { get; set; }
    }

    public sealed class CameraDeviceInfo
    {
        public string DevicePath { get; init; } = string.Empty;
        public string FriendlyName { get; init; } = string.Empty;
        public bool IsLikelyIrCamera { get; init; }
        public int SupportedControlCount { get; set; }
    }

    public sealed class CameraSnapshot
    {
        public CameraDeviceInfo Device { get; init; } = null!;
        public List<CameraPropertyState> Properties { get; init; } = new List<CameraPropertyState>();
    }

    public sealed class PresetPropertyValue
    {
        public int Value { get; set; }
        public bool IsAuto { get; set; }
    }

    public sealed class CameraPreset
    {
        public string Name { get; set; } = string.Empty;
        public string CameraKey { get; set; } = string.Empty;
        public Dictionary<string, PresetPropertyValue> Values { get; set; } = new Dictionary<string, PresetPropertyValue>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class WidgetSettings
    {
        public double? Left { get; set; }
        public double? Top { get; set; }
        public int LeftPx { get; set; }
        public int TopPx { get; set; }
        public bool HasPixelPosition { get; set; }
        public bool HasPosition { get; set; }
        public double WidthDip { get; set; } = 380.0;
        public double? CustomHeightDip { get; set; }
        public double PreviewWidthDip { get; set; } = 280.0;
        public bool AlwaysOnTop { get; set; } = true;
        public bool StartMinimized { get; set; } = false;
        public bool LastWindowVisible { get; set; } = true;
        public bool HotkeysEnabled { get; set; } = true;
        public string ThemePreference { get; set; } = "Auto";
        public bool MirrorPreview { get; set; } = true;
        public bool PreviewFillCrop { get; set; } = false;
        public bool RestoreLastCameraValues { get; set; } = true;
        public string ActiveTab { get; set; } = "Lens";
        public string? SelectedCameraPath { get; set; }
        public List<string> CameraOrder { get; set; } = new List<string>();
        public List<string> HiddenCameraPaths { get; set; } = new List<string>();
        public Dictionary<string, string> CameraAliases { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> MonitorScalePercent { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, Dictionary<string, PresetPropertyValue>> LastCameraValues { get; set; } =
            new Dictionary<string, Dictionary<string, PresetPropertyValue>>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> LastActivePresets { get; set; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<CameraPreset> Presets { get; set; } = new List<CameraPreset>();

        // Legacy v1 field retained only for seamless migration into MonitorScalePercent
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? UiScalePercent { get; set; }

        [JsonIgnore]
        public int MigratedDefaultScalePercent { get; set; } = 100;
    }
}
