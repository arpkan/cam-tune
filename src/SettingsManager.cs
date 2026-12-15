using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace CamTune
{
    public static class SettingsManager
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppRunName = "CamTune";

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private static string PortableDir =>
            Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

        private static string PortableSettingsPath => Path.Combine(PortableDir, "settings.json");

        private static string FallbackSettingsPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CamTune", "settings.json");

        private static string? _resolvedPath;
        public static string ActiveSettingsPath => _resolvedPath ??= IsDirectoryWritable(PortableDir)
            ? PortableSettingsPath
            : FallbackSettingsPath;

        private static bool IsDirectoryWritable(string dir)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir)) return false;
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".ct_write_probe_" + Environment.ProcessId + ".tmp");
                using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static WidgetSettings Load()
        {
            try
            {
                string path = ActiveSettingsPath;
                if (!File.Exists(path)) return new WidgetSettings();
                string json = File.ReadAllText(path);
                var settings = JsonSerializer.Deserialize<WidgetSettings>(json, JsonOptions);
                if (settings == null) return new WidgetSettings();

                settings.ThemePreference = NormalizeThemePreference(settings.ThemePreference);
                settings.ActiveTab = NormalizeActiveTab(settings.ActiveTab);

                // Backward-compatible position migration from v1 (Left/Top without HasPosition)
                if (!settings.HasPosition && settings.Left.HasValue && settings.Top.HasValue &&
                    !double.IsNaN(settings.Left.Value) && !double.IsNaN(settings.Top.Value))
                {
                    settings.HasPosition = true;
                }

                settings.WidthDip = (double.IsNaN(settings.WidthDip) || double.IsInfinity(settings.WidthDip) || settings.WidthDip <= 0)
                    ? 380.0
                    : Math.Clamp(settings.WidthDip, 340.0, 760.0);

                if (settings.CustomHeightDip.HasValue)
                {
                    double ch = settings.CustomHeightDip.Value;
                    settings.CustomHeightDip = (double.IsNaN(ch) || double.IsInfinity(ch) || ch <= 0)
                        ? null
                        : Math.Max(250.0, ch);
                }

                settings.PreviewWidthDip = (double.IsNaN(settings.PreviewWidthDip) || double.IsInfinity(settings.PreviewWidthDip) || settings.PreviewWidthDip <= 0)
                    ? 280.0
                    : Math.Clamp(settings.PreviewWidthDip, 200.0, 480.0);

                settings.CameraOrder ??= new List<string>();
                settings.HiddenCameraPaths ??= new List<string>();
                settings.CameraAliases = settings.CameraAliases == null
                    ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(settings.CameraAliases, StringComparer.OrdinalIgnoreCase);

                settings.MonitorScalePercent = settings.MonitorScalePercent == null
                    ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, int>(settings.MonitorScalePercent, StringComparer.OrdinalIgnoreCase);

                // Clamp any stored per-monitor scale percentages to 85%–160%
                var monKeys = new List<string>(settings.MonitorScalePercent.Keys);
                foreach (string k in monKeys)
                {
                    settings.MonitorScalePercent[k] = Math.Clamp(settings.MonitorScalePercent[k], 85, 160);
                }

                // Backward-compatible migration of legacy UiScalePercent into per-monitor default
                if (settings.UiScalePercent.HasValue && settings.UiScalePercent.Value > 0)
                {
                    int migrated = Math.Clamp(settings.UiScalePercent.Value, 85, 160);
                    if (settings.MonitorScalePercent.Count == 0)
                    {
                        settings.MigratedDefaultScalePercent = migrated;
                    }
                    settings.UiScalePercent = null;
                }

                settings.LastCameraValues = NormalizeLastCameraValues(settings.LastCameraValues);
                settings.LastActivePresets = settings.LastActivePresets == null
                    ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(settings.LastActivePresets, StringComparer.OrdinalIgnoreCase);

                settings.Presets ??= new List<CameraPreset>();
                foreach (var p in settings.Presets)
                {
                    p.Values = p.Values == null
                        ? new Dictionary<string, PresetPropertyValue>(StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, PresetPropertyValue>(p.Values, StringComparer.OrdinalIgnoreCase);
                }
                return settings;
            }
            catch
            {
                return new WidgetSettings();
            }
        }

        private static Dictionary<string, Dictionary<string, PresetPropertyValue>> NormalizeLastCameraValues(
            Dictionary<string, Dictionary<string, PresetPropertyValue>>? raw)
        {
            var result = new Dictionary<string, Dictionary<string, PresetPropertyValue>>(StringComparer.OrdinalIgnoreCase);
            if (raw == null) return result;
            foreach (var kv in raw)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null) continue;
                result[kv.Key] = new Dictionary<string, PresetPropertyValue>(kv.Value, StringComparer.OrdinalIgnoreCase);
            }
            return result;
        }

        public static string NormalizeThemePreference(string? preference)
        {
            if (string.Equals(preference, "Dark", StringComparison.OrdinalIgnoreCase)) return "Dark";
            if (string.Equals(preference, "Light", StringComparison.OrdinalIgnoreCase)) return "Light";
            return "Auto";
        }

        public static string NormalizeActiveTab(string? tab)
        {
            if (string.Equals(tab, "Image", StringComparison.OrdinalIgnoreCase)) return "Image";
            if (string.Equals(tab, "More", StringComparison.OrdinalIgnoreCase)) return "More";
            if (string.Equals(tab, "All", StringComparison.OrdinalIgnoreCase)) return "All";
            return "Lens";
        }

        public static void Save(WidgetSettings settings)
        {
            try
            {
                string path = ActiveSettingsPath;
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, JsonSerializer.Serialize(settings, JsonOptions));
            }
            catch { }
        }

        public static bool IsStartWithWindowsEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
                object? val = key?.GetValue(AppRunName);
                return val != null && !string.IsNullOrWhiteSpace(val.ToString());
            }
            catch
            {
                return false;
            }
        }

        public static bool SetStartWithWindows(bool enable)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
                if (key == null) return false;
                if (enable)
                {
                    string? exePath = Environment.ProcessPath;
                    if (string.IsNullOrWhiteSpace(exePath)) return false;
                    key.SetValue(AppRunName, $"\"{exePath}\"");
                }
                else
                {
                    key.DeleteValue(AppRunName, false);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
