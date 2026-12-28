using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CamTune
{
    public sealed class TrayIconManager : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly Icon _iconNormal;
        private readonly Icon _iconPreviewActive;
        private readonly ContextMenuStrip _menu;
        private readonly Font _boldFont;
        private bool _previewActive;
        private bool _disposed;

        public event Action? ToggleShowRequested;
        public event Action? TogglePreviewRequested;
        public event Action? ResetCameraRequested;
        public event Action? ToggleTopmostRequested;
        public event Action? ToggleStartupRequested;
        public event Action? ToggleStartMinimizedRequested;
        public event Action? ResetPositionRequested;
        public event Action? ExitRequested;
        public event Action<string>? SelectCameraRequested;
        public event Action<string>? ApplyPresetRequested;

        public Func<List<(string Path, string Label, bool Selected)>>? GetCameras;
        public Func<List<(string Name, bool Active)>>? GetPresetsForActiveCamera;
        public Func<bool>? GetPreviewState;
        public Func<bool>? GetTopmostState;
        public Func<bool>? GetStartupState;
        public Func<bool>? GetStartMinimizedState;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        private const string IconNormalResource = "CamTune.assets.camtune.ico";
        private const string IconPreviewActiveResource = "CamTune.assets.camtune-live.ico";

        public TrayIconManager()
        {
            _iconNormal = LoadEmbeddedTrayIcon(IconNormalResource, fallbackPreviewActive: false);
            _iconPreviewActive = LoadEmbeddedTrayIcon(IconPreviewActiveResource, fallbackPreviewActive: true);
            _menu = new ContextMenuStrip();
            _boldFont = new Font(_menu.Font, FontStyle.Bold);
            _menu.Opening += (_, _) => RebuildMenu();

            _notifyIcon = new NotifyIcon
            {
                Icon = _iconNormal,
                Text = "CamTune",
                ContextMenuStrip = _menu,
                Visible = true
            };

            _notifyIcon.MouseClick += (_, e) =>
            {
                if (e.Button == MouseButtons.Left)
                    ToggleShowRequested?.Invoke();
            };
        }

        public void SetPreviewActive(bool active)
        {
            if (_disposed || _previewActive == active) return;
            _previewActive = active;
            _notifyIcon.Icon = active ? _iconPreviewActive : _iconNormal;
            _notifyIcon.Text = active ? "CamTune — Live Preview Active" : "CamTune";
        }

        private void RebuildMenu()
        {
            var oldItems = new List<ToolStripItem>(_menu.Items.Count);
            foreach (ToolStripItem item in _menu.Items) oldItems.Add(item);
            _menu.Items.Clear();
            foreach (var old in oldItems) old.Dispose();

            var showItem = new ToolStripMenuItem("Show / Hide CamTune") { Font = _boldFont };
            showItem.Click += (_, _) => ToggleShowRequested?.Invoke();
            _menu.Items.Add(showItem);

            var previewItem = new ToolStripMenuItem("Live Preview") { Checked = GetPreviewState?.Invoke() == true };
            previewItem.Click += (_, _) => TogglePreviewRequested?.Invoke();
            _menu.Items.Add(previewItem);

            _menu.Items.Add(new ToolStripSeparator());

            var camMenu = new ToolStripMenuItem("Camera");
            if (GetCameras != null)
            {
                foreach (var cam in GetCameras())
                {
                    string path = cam.Path;
                    var item = new ToolStripMenuItem(cam.Label) { Checked = cam.Selected };
                    item.Click += (_, _) => SelectCameraRequested?.Invoke(path);
                    camMenu.DropDownItems.Add(item);
                }
            }
            if (camMenu.DropDownItems.Count == 0)
                camMenu.DropDownItems.Add(new ToolStripMenuItem("(No cameras)") { Enabled = false });
            _menu.Items.Add(camMenu);

            var presetMenu = new ToolStripMenuItem("Presets");
            if (GetPresetsForActiveCamera != null)
            {
                foreach (var preset in GetPresetsForActiveCamera())
                {
                    string presetName = preset.Name;
                    var item = new ToolStripMenuItem(presetName) { Checked = preset.Active };
                    item.Click += (_, _) => ApplyPresetRequested?.Invoke(presetName);
                    presetMenu.DropDownItems.Add(item);
                }
            }
            if (presetMenu.DropDownItems.Count == 0)
                presetMenu.DropDownItems.Add(new ToolStripMenuItem("(No presets yet)") { Enabled = false });
            _menu.Items.Add(presetMenu);

            var resetCamItem = new ToolStripMenuItem("Reset Camera Defaults");
            resetCamItem.Click += (_, _) => ResetCameraRequested?.Invoke();
            _menu.Items.Add(resetCamItem);

            _menu.Items.Add(new ToolStripSeparator());

            var topItem = new ToolStripMenuItem("Always on Top") { Checked = GetTopmostState?.Invoke() == true };
            topItem.Click += (_, _) => ToggleTopmostRequested?.Invoke();
            _menu.Items.Add(topItem);

            var startItem = new ToolStripMenuItem("Start with Windows") { Checked = GetStartupState?.Invoke() == true };
            startItem.Click += (_, _) => ToggleStartupRequested?.Invoke();
            _menu.Items.Add(startItem);

            var startMinItem = new ToolStripMenuItem("Start Minimized") { Checked = GetStartMinimizedState?.Invoke() == true };
            startMinItem.Click += (_, _) => ToggleStartMinimizedRequested?.Invoke();
            _menu.Items.Add(startMinItem);

            var resetPosItem = new ToolStripMenuItem("Reset Position & Size");
            resetPosItem.Click += (_, _) => ResetPositionRequested?.Invoke();
            _menu.Items.Add(resetPosItem);

            _menu.Items.Add(new ToolStripSeparator());

            var exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += (_, _) => ExitRequested?.Invoke();
            _menu.Items.Add(exitItem);
        }

        private static Icon LoadEmbeddedTrayIcon(string resourceName, bool fallbackPreviewActive)
        {
            try
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
                if (stream != null)
                {
                    return new Icon(stream, SystemInformation.SmallIconSize);
                }
            }
            catch { }

            return CreateTrayIcon(fallbackPreviewActive);
        }

        private static Icon CreateTrayIcon(bool previewActive)
        {
            using var bmp = new Bitmap(32, 32);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using (var bg = new SolidBrush(Color.FromArgb(255, 29, 33, 44)))
            using (var ring = new Pen(Color.FromArgb(255, 96, 205, 255), 2f))
            {
                g.FillEllipse(bg, 1, 1, 30, 30);
                g.DrawEllipse(ring, 1, 1, 30, 30);
            }

            // Camera lens outer & inner rings
            using (var lensPen = new Pen(Color.White, 2f))
            {
                g.DrawEllipse(lensPen, 8, 8, 16, 16);
            }
            using (var irisBrush = new SolidBrush(Color.FromArgb(255, 96, 205, 255)))
            {
                g.FillEllipse(irisBrush, 12.5f, 12.5f, 7f, 7f);
            }
            using (var glintBrush = new SolidBrush(Color.White))
            {
                g.FillEllipse(glintBrush, 13.5f, 13.5f, 2.5f, 2.5f);
            }

            if (previewActive)
            {
                using var badgeFill = new SolidBrush(Color.FromArgb(255, 110, 231, 183));
                using var badgeBorder = new Pen(Color.FromArgb(255, 29, 33, 44), 1.5f);
                g.FillEllipse(badgeFill, 21f, 1f, 10f, 10f);
                g.DrawEllipse(badgeBorder, 21f, 1f, 10f, 10f);
            }

            IntPtr hIcon = bmp.GetHicon();
            try
            {
                using var temp = Icon.FromHandle(hIcon);
                return (Icon)temp.Clone();
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
            _boldFont.Dispose();
            _iconNormal.Dispose();
            _iconPreviewActive.Dispose();
        }
    }
}
