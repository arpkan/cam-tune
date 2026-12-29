using System;
using System.Threading;
using System.Windows;

namespace CamTune
{
    public static class Program
    {
        private const string MutexName = @"Local\CamTune_Net8_SingleInstance_Mutex";
        private const string ShowEventName = @"Local\CamTune_Net8_ShowWindow_Event";
        private const string ExitEventName = @"Local\CamTune_Net8_Exit_Event";

        [STAThread]
        public static void Main(string[] args)
        {
            if (args.Length > 0 && string.Equals(args[0], "--diagnose", StringComparison.OrdinalIgnoreCase))
            {
                RunHardwareSelfTest();
                return;
            }

            using var mutex = new Mutex(true, MutexName, out bool createdNew);
            if (!createdNew)
            {
                try
                {
                    using var ev = EventWaitHandle.OpenExisting(ShowEventName);
                    ev.Set();
                }
                catch { }
                return;
            }

            using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            using var exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);

            var app = new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown
            };

            var window = new MainWindow();

            var watcher = new Thread(() =>
            {
                var handles = new WaitHandle[] { showEvent, exitEvent };
                while (true)
                {
                    int idx = WaitHandle.WaitAny(handles);
                    if (app.Dispatcher.HasShutdownStarted) break;
                    if (idx == 0)
                        app.Dispatcher.BeginInvoke(() => window.BringToFront());
                    else if (idx == 1)
                    {
                        app.Dispatcher.BeginInvoke(() => window.RequestGracefulExit());
                        break;
                    }
                }
            })
            {
                IsBackground = true
            };
            watcher.Start();

            if (window.ShouldStartMinimized)
            {
                window.StartHiddenInTray();
                app.Run();
            }
            else
            {
                window.Show();
                app.Run(window);
            }
        }

        private static void RunHardwareSelfTest()
        {
            var sb = new System.Text.StringBuilder();
            using var engine = new CameraEngine();
            var cams = engine.EnumerateCameras();
            sb.AppendLine($"Found {cams.Count} DirectShow cameras:");
            foreach (var c in cams)
            {
                sb.AppendLine($"  - {c.FriendlyName} [IR={c.IsLikelyIrCamera}, Controls={c.SupportedControlCount}]");
                sb.AppendLine($"    Path: {c.DevicePath}");
                var snap = engine.GetCameraSnapshot(c.DevicePath);
                if (snap != null)
                {
                    foreach (var p in snap.Properties)
                    {
                        sb.AppendLine($"      * {p.Section}/{p.Label}: val={p.Value} [{p.Min}..{p.Max} step={p.Step} def={p.Default}] auto={p.IsAuto} (supAuto={p.SupportsAuto})");
                    }
                }
            }

            // Test MediaFoundationPreview on the first non-IR camera
            var testCam = cams.Find(c => !c.IsLikelyIrCamera) ?? (cams.Count > 0 ? cams[0] : null);
            if (testCam != null)
            {
                sb.AppendLine($"Testing MediaFoundationPreview on: {testCam.FriendlyName}");
                int frames = 0;
                int lastW = 0, lastH = 0;
                string? err = null;
                using var done = new ManualResetEventSlim(false);
                using var preview = new MediaFoundationPreview();
                preview.FrameArrived += f =>
                {
                    lastW = f.Width;
                    lastH = f.Height;
                    if (Interlocked.Increment(ref frames) >= 3) done.Set();
                };
                preview.PreviewError += msg =>
                {
                    err = msg;
                    done.Set();
                };
                preview.Start(testCam.DevicePath, testCam.FriendlyName);
                done.Wait(6000);
                preview.Stop();
                sb.AppendLine($"Preview result: frames={frames}, size={lastW}x{lastH}, err={err ?? "(none)"}");
            }

            string outPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "camtune-diagnose.txt");
            System.IO.File.WriteAllText(outPath, sb.ToString());
        }
    }
}
