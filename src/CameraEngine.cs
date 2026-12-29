using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;

namespace CamTune
{
    /// <summary>
    /// Isolates all DirectShow COM camera enumeration and IAMCameraControl / IAMVideoProcAmp
    /// property calls on a dedicated worker thread so UI slider scrubbing stays smooth and
    /// works live while other apps (Teams, Zoom, Meet, OBS) are streaming the camera.
    /// </summary>
    public sealed class CameraEngine : IDisposable
    {
        private readonly BlockingCollection<Action> _queue = new BlockingCollection<Action>();
        private readonly Thread _worker;
        private bool _disposed;

        // Cached active DirectShow filter on the worker thread for fast slider scrubbing
        private string? _cachedDevicePath;
        private object? _cachedFilter;
        private IAMCameraControl? _cachedCamCtrl;
        private IAMVideoProcAmp? _cachedProcAmp;

        // Pending coalesced slider updates so rapid drags never pile up latency
        private readonly object _pendingLock = new object();
        private readonly Dictionary<CameraPropertyId, (string DevicePath, int Value, bool IsAuto)> _pendingSets =
            new Dictionary<CameraPropertyId, (string, int, bool)>();
        private int _flushScheduled;

        private sealed record PropertyDescriptor(
            CameraPropertyId Id,
            string Label,
            PropertySection Section,
            CameraControlProperty? CamProp,
            VideoProcAmpProperty? ProcProp);

        private static readonly PropertyDescriptor[] PropertyOrder =
        {
            // Focus & Lens (top priority, uncluttered)
            new(CameraPropertyId.Focus, "Focus", PropertySection.FocusAndLens, CameraControlProperty.Focus, null),
            new(CameraPropertyId.Exposure, "Exposure", PropertySection.FocusAndLens, CameraControlProperty.Exposure, null),
            new(CameraPropertyId.Zoom, "Zoom", PropertySection.FocusAndLens, CameraControlProperty.Zoom, null),

            // Image Basics
            new(CameraPropertyId.Brightness, "Brightness", PropertySection.ImageBasics, null, VideoProcAmpProperty.Brightness),
            new(CameraPropertyId.Contrast, "Contrast", PropertySection.ImageBasics, null, VideoProcAmpProperty.Contrast),
            new(CameraPropertyId.WhiteBalance, "White Balance", PropertySection.ImageBasics, null, VideoProcAmpProperty.WhiteBalance),
            new(CameraPropertyId.Saturation, "Saturation", PropertySection.ImageBasics, null, VideoProcAmpProperty.Saturation),
            new(CameraPropertyId.Sharpness, "Sharpness", PropertySection.ImageBasics, null, VideoProcAmpProperty.Sharpness),

            // More (collapsible advanced & ePTZ controls)
            new(CameraPropertyId.Pan, "Pan", PropertySection.More, CameraControlProperty.Pan, null),
            new(CameraPropertyId.Tilt, "Tilt", PropertySection.More, CameraControlProperty.Tilt, null),
            new(CameraPropertyId.BacklightCompensation, "Backlight Comp", PropertySection.More, null, VideoProcAmpProperty.BacklightCompensation),
            new(CameraPropertyId.Gain, "Gain", PropertySection.More, null, VideoProcAmpProperty.Gain),
            new(CameraPropertyId.Gamma, "Gamma", PropertySection.More, null, VideoProcAmpProperty.Gamma),
            new(CameraPropertyId.Hue, "Hue", PropertySection.More, null, VideoProcAmpProperty.Hue),
            new(CameraPropertyId.Iris, "Iris", PropertySection.More, CameraControlProperty.Iris, null),
            new(CameraPropertyId.Roll, "Roll", PropertySection.More, CameraControlProperty.Roll, null),
        };

        public CameraEngine()
        {
            _worker = new Thread(WorkerLoop)
            {
                Name = "CamTune.CameraEngine",
                IsBackground = true
            };
            _worker.SetApartmentState(ApartmentState.MTA);
            _worker.Start();
        }

        private void WorkerLoop()
        {
            try
            {
                foreach (var work in _queue.GetConsumingEnumerable())
                {
                    try { work(); } catch { }
                }
            }
            catch { }
            finally
            {
                ReleaseCachedFilter();
            }
        }

        private T RunSync<T>(Func<T> func, T fallback)
        {
            if (_disposed) return fallback;
            using var done = new ManualResetEventSlim(false);
            T result = fallback;
            try
            {
                _queue.Add(() =>
                {
                    try { result = func(); }
                    catch { }
                    finally { done.Set(); }
                });
                done.Wait(4000);
            }
            catch { }
            return result;
        }

        public List<CameraDeviceInfo> EnumerateCameras()
        {
            return RunSync(EnumerateCamerasInternal, new List<CameraDeviceInfo>());
        }

        public CameraSnapshot? GetCameraSnapshot(string devicePath)
        {
            return RunSync(() => GetCameraSnapshotInternal(devicePath), null);
        }

        public void SetPropertyAsync(string devicePath, CameraPropertyId propId, int value, bool isAuto)
        {
            if (_disposed || string.IsNullOrWhiteSpace(devicePath)) return;
            lock (_pendingLock)
            {
                _pendingSets[propId] = (devicePath, value, isAuto);
            }
            if (Interlocked.Exchange(ref _flushScheduled, 1) == 0)
            {
                try { _queue.Add(FlushPendingSets); } catch { Interlocked.Exchange(ref _flushScheduled, 0); }
            }
        }

        public CameraSnapshot? ResetAllToDefault(string devicePath)
        {
            return RunSync(() => ResetAllToDefaultInternal(devicePath), null);
        }

        public CameraPropertyState? ResetPropertyToDefault(string devicePath, CameraPropertyId propId)
        {
            return RunSync(() => ResetPropertyToDefaultInternal(devicePath, propId), null);
        }

        public CameraSnapshot? ApplyPreset(string devicePath, CameraPreset preset)
        {
            return RunSync(() => ApplyPropertyValuesInternal(devicePath, preset.Values), null);
        }

        public CameraSnapshot? ApplyPropertyValues(string devicePath, Dictionary<string, PresetPropertyValue> values)
        {
            return RunSync(() => ApplyPropertyValuesInternal(devicePath, values), null);
        }

        public void InvalidateCache()
        {
            if (_disposed) return;
            try { _queue.Add(ReleaseCachedFilter); } catch { }
        }

        private void FlushPendingSets()
        {
            while (true)
            {
                List<(CameraPropertyId PropId, string DevicePath, int Value, bool IsAuto)> batch;
                lock (_pendingLock)
                {
                    if (_pendingSets.Count == 0)
                    {
                        Interlocked.Exchange(ref _flushScheduled, 0);
                        if (_pendingSets.Count == 0) return;
                        if (Interlocked.Exchange(ref _flushScheduled, 1) != 0) return;
                    }
                    batch = new List<(CameraPropertyId, string, int, bool)>(_pendingSets.Count);
                    foreach (var kv in _pendingSets)
                    {
                        batch.Add((kv.Key, kv.Value.DevicePath, kv.Value.Value, kv.Value.IsAuto));
                    }
                    _pendingSets.Clear();
                }

                foreach (var item in batch)
                {
                    SetPropertyInternal(item.DevicePath, item.PropId, item.Value, item.IsAuto);
                }
            }
        }

        private List<CameraDeviceInfo> EnumerateCamerasInternal()
        {
            var result = new List<CameraDeviceInfo>();
            object? devEnumObj = null;
            IEnumMoniker? enumMoniker = null;
            try
            {
                Type? comType = Type.GetTypeFromCLSID(DirectShowGuids.SystemDeviceEnum);
                if (comType == null) return result;
                devEnumObj = Activator.CreateInstance(comType);
                if (devEnumObj is not ICreateDevEnum devEnum) return result;

                Guid cat = DirectShowGuids.VideoInputDeviceCategory;
                int hr = devEnum.CreateClassEnumerator(ref cat, out enumMoniker, 0);
                if (hr != 0 || enumMoniker == null) return result;

                var monikers = new IMoniker[1];
                int index = 0;
                while (enumMoniker.Next(1, monikers, IntPtr.Zero) == 0 && monikers[0] != null)
                {
                    IMoniker moniker = monikers[0];
                    monikers[0] = null!;
                    try
                    {
                        string friendly = ReadPropertyBagString(moniker, "FriendlyName");
                        string devPath = ReadPropertyBagString(moniker, "DevicePath");
                        if (string.IsNullOrWhiteSpace(friendly))
                            friendly = $"Camera {index + 1}";
                        if (string.IsNullOrWhiteSpace(devPath))
                            devPath = $"{friendly}#{index}";

                        bool isIr = friendly.IndexOf("IR ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    friendly.EndsWith(" IR", StringComparison.OrdinalIgnoreCase) ||
                                    friendly.IndexOf("Infrared", StringComparison.OrdinalIgnoreCase) >= 0;

                        int supported = CountSupportedProperties(moniker);

                        result.Add(new CameraDeviceInfo
                        {
                            DevicePath = devPath,
                            FriendlyName = friendly,
                            IsLikelyIrCamera = isIr,
                            SupportedControlCount = supported
                        });
                        index++;
                    }
                    catch { }
                    finally
                    {
                        Marshal.ReleaseComObject(moniker);
                    }
                }
            }
            catch { }
            finally
            {
                if (enumMoniker != null) Marshal.ReleaseComObject(enumMoniker);
                if (devEnumObj != null) Marshal.ReleaseComObject(devEnumObj);
            }

            // Sort regular cameras with controls first, IR cameras last
            result.Sort((a, b) =>
            {
                int irCmp = a.IsLikelyIrCamera.CompareTo(b.IsLikelyIrCamera);
                if (irCmp != 0) return irCmp;
                int ctrlCmp = b.SupportedControlCount.CompareTo(a.SupportedControlCount);
                if (ctrlCmp != 0) return ctrlCmp;
                return string.Compare(a.FriendlyName, b.FriendlyName, StringComparison.OrdinalIgnoreCase);
            });

            return result;
        }

        private static int CountSupportedProperties(IMoniker moniker)
        {
            object? filterObj = null;
            try
            {
                Guid iid = DirectShowGuids.IBaseFilter;
                moniker.BindToObject(null!, null!, ref iid, out filterObj);
                if (filterObj == null) return 0;

                int count = 0;
                if (filterObj is IAMCameraControl cam)
                {
                    foreach (var d in PropertyOrder)
                    {
                        if (!d.CamProp.HasValue) continue;
                        if (cam.GetRange(d.CamProp.Value, out int min, out int max, out _, out _, out _) == 0 && max > min)
                            count++;
                    }
                }
                if (filterObj is IAMVideoProcAmp proc)
                {
                    foreach (var d in PropertyOrder)
                    {
                        if (!d.ProcProp.HasValue) continue;
                        if (proc.GetRange(d.ProcProp.Value, out int min, out int max, out _, out _, out _) == 0 && max > min)
                            count++;
                    }
                }
                return count;
            }
            catch
            {
                return 0;
            }
            finally
            {
                if (filterObj != null) Marshal.ReleaseComObject(filterObj);
            }
        }

        private bool EnsureFilterBound(string devicePath)
        {
            if (_cachedFilter != null &&
                string.Equals(_cachedDevicePath, devicePath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            ReleaseCachedFilter();

            object? devEnumObj = null;
            IEnumMoniker? enumMoniker = null;
            try
            {
                Type? comType = Type.GetTypeFromCLSID(DirectShowGuids.SystemDeviceEnum);
                if (comType == null) return false;
                devEnumObj = Activator.CreateInstance(comType);
                if (devEnumObj is not ICreateDevEnum devEnum) return false;

                Guid cat = DirectShowGuids.VideoInputDeviceCategory;
                if (devEnum.CreateClassEnumerator(ref cat, out enumMoniker, 0) != 0 || enumMoniker == null)
                    return false;

                var monikers = new IMoniker[1];
                int index = 0;
                while (enumMoniker.Next(1, monikers, IntPtr.Zero) == 0 && monikers[0] != null)
                {
                    IMoniker moniker = monikers[0];
                    monikers[0] = null!;
                    try
                    {
                        string friendly = ReadPropertyBagString(moniker, "FriendlyName");
                        string devPath = ReadPropertyBagString(moniker, "DevicePath");
                        if (string.IsNullOrWhiteSpace(friendly)) friendly = $"Camera {index + 1}";
                        if (string.IsNullOrWhiteSpace(devPath)) devPath = $"{friendly}#{index}";
                        index++;

                        if (!string.Equals(devPath, devicePath, StringComparison.OrdinalIgnoreCase))
                            continue;

                        Guid iid = DirectShowGuids.IBaseFilter;
                        moniker.BindToObject(null!, null!, ref iid, out object? filterObj);
                        if (filterObj == null) return false;

                        _cachedFilter = filterObj;
                        _cachedDevicePath = devicePath;
                        _cachedCamCtrl = filterObj as IAMCameraControl;
                        _cachedProcAmp = filterObj as IAMVideoProcAmp;
                        return true;
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(moniker);
                    }
                }
            }
            catch
            {
                ReleaseCachedFilter();
            }
            finally
            {
                if (enumMoniker != null) Marshal.ReleaseComObject(enumMoniker);
                if (devEnumObj != null) Marshal.ReleaseComObject(devEnumObj);
            }
            return false;
        }

        private void ReleaseCachedFilter()
        {
            _cachedCamCtrl = null;
            _cachedProcAmp = null;
            _cachedDevicePath = null;
            if (_cachedFilter != null)
            {
                try { Marshal.ReleaseComObject(_cachedFilter); } catch { }
                _cachedFilter = null;
            }
        }

        private CameraSnapshot? GetCameraSnapshotInternal(string devicePath)
        {
            if (!EnsureFilterBound(devicePath)) return null;

            var props = new List<CameraPropertyState>();
            foreach (var desc in PropertyOrder)
            {
                var state = ReadPropertyState(desc);
                if (state != null) props.Add(state);
            }

            return new CameraSnapshot
            {
                Device = new CameraDeviceInfo
                {
                    DevicePath = devicePath,
                    SupportedControlCount = props.Count
                },
                Properties = props
            };
        }

        private CameraPropertyState? ReadPropertyState(PropertyDescriptor desc)
        {
            if (desc.CamProp.HasValue && _cachedCamCtrl != null)
            {
                int hrRange = _cachedCamCtrl.GetRange(
                    desc.CamProp.Value,
                    out int min, out int max, out int step, out int def, out CameraControlFlags caps);
                if (hrRange != 0 || max <= min) return null;

                int val = def;
                CameraControlFlags flags = (caps & CameraControlFlags.Auto) != 0
                    ? CameraControlFlags.Auto
                    : CameraControlFlags.Manual;

                if (_cachedCamCtrl.Get(desc.CamProp.Value, out int curVal, out CameraControlFlags curFlags) == 0)
                {
                    val = Math.Clamp(curVal, min, max);
                    flags = curFlags;
                }

                bool supportsAuto = (caps & CameraControlFlags.Auto) != 0;
                bool supportsManual = (caps & CameraControlFlags.Manual) != 0 || !supportsAuto;

                return new CameraPropertyState
                {
                    Id = desc.Id,
                    Label = desc.Label,
                    Section = desc.Section,
                    IsSupported = true,
                    Min = min,
                    Max = max,
                    Step = Math.Max(1, step),
                    Default = Math.Clamp(def, min, max),
                    SupportsAuto = supportsAuto,
                    SupportsManual = supportsManual,
                    DefaultAuto = supportsAuto,
                    Value = val,
                    IsAuto = supportsAuto && (flags & CameraControlFlags.Auto) != 0
                };
            }

            if (desc.ProcProp.HasValue && _cachedProcAmp != null)
            {
                int hrRange = _cachedProcAmp.GetRange(
                    desc.ProcProp.Value,
                    out int min, out int max, out int step, out int def, out VideoProcAmpFlags caps);
                if (hrRange != 0 || max <= min) return null;

                int val = def;
                VideoProcAmpFlags flags = (caps & VideoProcAmpFlags.Auto) != 0
                    ? VideoProcAmpFlags.Auto
                    : VideoProcAmpFlags.Manual;

                if (_cachedProcAmp.Get(desc.ProcProp.Value, out int curVal, out VideoProcAmpFlags curFlags) == 0)
                {
                    val = Math.Clamp(curVal, min, max);
                    flags = curFlags;
                }

                bool supportsAuto = (caps & VideoProcAmpFlags.Auto) != 0;
                bool supportsManual = (caps & VideoProcAmpFlags.Manual) != 0 || !supportsAuto;

                return new CameraPropertyState
                {
                    Id = desc.Id,
                    Label = desc.Label,
                    Section = desc.Section,
                    IsSupported = true,
                    Min = min,
                    Max = max,
                    Step = Math.Max(1, step),
                    Default = Math.Clamp(def, min, max),
                    SupportsAuto = supportsAuto,
                    SupportsManual = supportsManual,
                    DefaultAuto = supportsAuto,
                    Value = val,
                    IsAuto = supportsAuto && (flags & VideoProcAmpFlags.Auto) != 0
                };
            }

            return null;
        }

        private void SetPropertyInternal(string devicePath, CameraPropertyId propId, int value, bool isAuto)
        {
            if (!EnsureFilterBound(devicePath)) return;
            var desc = FindDescriptor(propId);
            if (desc == null) return;

            if (desc.CamProp.HasValue && _cachedCamCtrl != null)
            {
                var flag = isAuto ? CameraControlFlags.Auto : CameraControlFlags.Manual;
                _cachedCamCtrl.Set(desc.CamProp.Value, value, flag);
            }
            else if (desc.ProcProp.HasValue && _cachedProcAmp != null)
            {
                var flag = isAuto ? VideoProcAmpFlags.Auto : VideoProcAmpFlags.Manual;
                _cachedProcAmp.Set(desc.ProcProp.Value, value, flag);
            }
        }

        private void ClearPendingSets(string devicePath, CameraPropertyId? onlyProp = null)
        {
            lock (_pendingLock)
            {
                if (onlyProp.HasValue)
                {
                    if (_pendingSets.TryGetValue(onlyProp.Value, out var entry) &&
                        string.Equals(entry.DevicePath, devicePath, StringComparison.OrdinalIgnoreCase))
                    {
                        _pendingSets.Remove(onlyProp.Value);
                    }
                    return;
                }

                var toRemove = new List<CameraPropertyId>();
                foreach (var kv in _pendingSets)
                {
                    if (string.Equals(kv.Value.DevicePath, devicePath, StringComparison.OrdinalIgnoreCase))
                        toRemove.Add(kv.Key);
                }
                foreach (var id in toRemove) _pendingSets.Remove(id);
            }
        }

        private CameraPropertyState? ResetPropertyToDefaultInternal(string devicePath, CameraPropertyId propId)
        {
            ClearPendingSets(devicePath, propId);
            if (!EnsureFilterBound(devicePath)) return null;
            var desc = FindDescriptor(propId);
            if (desc == null) return null;

            var state = ReadPropertyState(desc);
            if (state == null) return null;

            SetPropertyInternal(devicePath, propId, state.Default, state.DefaultAuto);
            return ReadPropertyState(desc);
        }

        private CameraSnapshot? ResetAllToDefaultInternal(string devicePath)
        {
            ClearPendingSets(devicePath);
            if (!EnsureFilterBound(devicePath)) return null;

            foreach (var desc in PropertyOrder)
            {
                var state = ReadPropertyState(desc);
                if (state == null) continue;
                SetPropertyInternal(devicePath, desc.Id, state.Default, state.DefaultAuto);
            }

            return GetCameraSnapshotInternal(devicePath);
        }

        private CameraSnapshot? ApplyPropertyValuesInternal(string devicePath, Dictionary<string, PresetPropertyValue> values)
        {
            ClearPendingSets(devicePath);
            if (!EnsureFilterBound(devicePath)) return null;

            var targets = new List<(PropertyDescriptor Desc, int Value, bool IsAuto)>();
            foreach (var desc in PropertyOrder)
            {
                if (!values.TryGetValue(desc.Id.ToString(), out var saved))
                    continue;
                var state = ReadPropertyState(desc);
                if (state == null) continue;

                int clamped = Math.Clamp(saved.Value, state.Min, state.Max);
                bool auto = saved.IsAuto && state.SupportsAuto;

                // Skip redundant Set calls (e.g. re-setting Auto Exposure/WB when already Auto,
                // which can make UVC firmware overwrite coupled More-tab registers like Gain/Backlight Comp)
                bool alreadyMatches = state.IsAuto == auto && (auto || state.Value == clamped);
                if (alreadyMatches) continue;

                SetPropertyInternal(devicePath, desc.Id, clamped, auto);
                targets.Add((desc, clamped, auto));
            }

            // Verification & single retry pass for UVC firmware-coupled controls
            // (e.g. Pan/Tilt after Zoom, or Gain/BacklightComp/Gamma/Hue after Exposure/WB settles)
            if (targets.Count > 0)
            {
                var mismatched = new List<(PropertyDescriptor Desc, int Value, bool IsAuto)>();
                foreach (var t in targets)
                {
                    var after = ReadPropertyState(t.Desc);
                    if (after == null) continue;
                    bool ok = after.IsAuto == t.IsAuto && (t.IsAuto || after.Value == t.Value);
                    if (!ok) mismatched.Add(t);
                }

                if (mismatched.Count > 0)
                {
                    Thread.Sleep(30);
                    foreach (var t in mismatched)
                    {
                        SetPropertyInternal(devicePath, t.Desc.Id, t.Value, t.IsAuto);
                    }
                }
            }

            return GetCameraSnapshotInternal(devicePath);
        }

        private static PropertyDescriptor? FindDescriptor(CameraPropertyId id)
        {
            foreach (var d in PropertyOrder)
            {
                if (d.Id == id) return d;
            }
            return null;
        }

        private static string ReadPropertyBagString(IMoniker moniker, string propName)
        {
            object? bagObj = null;
            try
            {
                Guid bagId = DirectShowGuids.IPropertyBag;
                moniker.BindToStorage(null!, null!, ref bagId, out bagObj);
                if (bagObj is not IPropertyBag bag) return string.Empty;

                object? val = null;
                if (bag.Read(propName, ref val, IntPtr.Zero) == 0 && val is string s)
                    return s;
            }
            catch { }
            finally
            {
                if (bagObj != null) Marshal.ReleaseComObject(bagObj);
            }
            return string.Empty;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _queue.CompleteAdding();
            try { _worker.Join(1500); } catch { }
            _queue.Dispose();
        }
    }
}
