using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace CamTune
{
    /// <summary>
    /// Zero-dependency native Media Foundation live preview grabber.
    /// Uses IMFSourceReader with MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING so Windows
    /// Frame Server shares the webcam cleanly across apps (e.g. Teams / Zoom) and
    /// converts NV12/YUY2/MJPG frames to BGRA32/RGB32 natively on ARM64 & x64.
    /// </summary>
    public sealed class MediaFoundationPreview : IDisposable
    {
        public sealed class FrameData
        {
            public byte[] BgraPixels { get; init; } = Array.Empty<byte>();
            public int Width { get; init; }
            public int Height { get; init; }
            public int Stride { get; init; }
        }

        public event Action<FrameData>? FrameArrived;
        public event Action<string>? PreviewError;

        private Thread? _captureThread;
        private CancellationTokenSource? _cts;
        private readonly object _sync = new object();
        private bool _disposed;

        public bool IsRunning
        {
            get
            {
                lock (_sync) { return _captureThread != null && _captureThread.IsAlive; }
            }
        }

        public void Start(string devicePath, string friendlyName)
        {
            Stop();
            lock (_sync)
            {
                if (_disposed) return;
                _cts = new CancellationTokenSource();
                var token = _cts.Token;
                _captureThread = new Thread(() => CaptureLoop(devicePath, friendlyName, token))
                {
                    Name = "CamTune.MFPreview",
                    IsBackground = true
                };
                _captureThread.SetApartmentState(ApartmentState.MTA);
                _captureThread.Start();
            }
        }

        public void Stop()
        {
            Thread? threadToJoin;
            CancellationTokenSource? ctsToDispose;
            lock (_sync)
            {
                ctsToDispose = _cts;
                threadToJoin = _captureThread;
                _cts = null;
                _captureThread = null;
            }

            try { ctsToDispose?.Cancel(); } catch { }
            if (threadToJoin != null && threadToJoin.IsAlive && threadToJoin != Thread.CurrentThread)
            {
                try { threadToJoin.Join(1800); } catch { }
            }
            try { ctsToDispose?.Dispose(); } catch { }
        }

        private void CaptureLoop(string devicePath, string friendlyName, CancellationToken token)
        {
            bool mfStarted = false;
            IMFMediaSource? mediaSource = null;
            IMFSourceReader? reader = null;

            try
            {
                int hr = MFStartup(MF_VERSION, MFSTARTUP_NOSOCKET);
                if (hr < 0)
                {
                    PreviewError?.Invoke("Media Foundation failed to initialize.");
                    return;
                }
                mfStarted = true;

                mediaSource = ActivateVideoCaptureSource(devicePath, friendlyName);
                if (mediaSource == null)
                {
                    PreviewError?.Invoke("Camera preview source not found.");
                    return;
                }

                if (token.IsCancellationRequested) return;

                MFCreateAttributes(out var readerAttrs, 2);
                try
                {
                    Guid gVideoProc = MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING;
                    readerAttrs.SetUINT32(ref gVideoProc, 1);
                    Guid gLowLat = MF_LOW_LATENCY;
                    readerAttrs.SetUINT32(ref gLowLat, 1);

                    hr = MFCreateSourceReaderFromMediaSource(mediaSource, readerAttrs, out reader);
                }
                finally
                {
                    Marshal.ReleaseComObject(readerAttrs);
                }

                if (hr < 0 || reader == null)
                {
                    PreviewError?.Invoke("Preview unavailable while camera is exclusively in use. Sliders still work live.");
                    return;
                }

                // Pick a lightweight native format (~640px wide) so 4K webcams don't burn CPU on preview
                SelectBestNativePreviewType(reader);

                // Ask MF Video Processing to deliver RGB32 (BGRA)
                MFCreateMediaType(out var rgbType);
                try
                {
                    Guid gMajor = MF_MT_MAJOR_TYPE;
                    Guid gVideo = MFMediaType_Video;
                    Guid gSub = MF_MT_SUBTYPE;
                    Guid gRgb32 = MFVideoFormat_RGB32;

                    rgbType.SetGUID(ref gMajor, ref gVideo);
                    rgbType.SetGUID(ref gSub, ref gRgb32);

                    hr = reader.SetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM, IntPtr.Zero, rgbType);
                }
                finally
                {
                    Marshal.ReleaseComObject(rgbType);
                }

                if (hr < 0)
                {
                    PreviewError?.Invoke("Camera format could not be converted for preview. Sliders still work live.");
                    return;
                }

                // Read resolved output dimensions and stride
                int width = 640;
                int height = 360;
                int defaultStride = width * 4;
                if (reader.GetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM, out var curType) == 0 && curType != null)
                {
                    try
                    {
                        Guid gSize = MF_MT_FRAME_SIZE;
                        if (curType.GetUINT64(ref gSize, out ulong packed) == 0)
                        {
                            width = (int)(packed >> 32);
                            height = (int)(packed & 0xFFFFFFFF);
                        }
                        Guid gStride = MF_MT_DEFAULT_STRIDE;
                        if (curType.GetUINT32(ref gStride, out uint rawStride) == 0)
                        {
                            defaultStride = unchecked((int)rawStride);
                        }
                        else
                        {
                            defaultStride = width * 4;
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(curType);
                    }
                }

                if (width <= 0 || height <= 0)
                {
                    PreviewError?.Invoke("Invalid preview dimensions reported by camera.");
                    return;
                }

                int absStride = Math.Abs(defaultStride);
                if (absStride < width * 4) absStride = width * 4;
                bool bottomUp = defaultStride < 0;
                int destStride = width * 4;

                // Double-buffer pixel arrays so UI thread can safely read one while worker fills the next
                byte[][] ring = { new byte[destStride * height], new byte[destStride * height] };
                int ringIdx = 0;

                int consecutiveFailures = 0;
                while (!token.IsCancellationRequested)
                {
                    hr = reader.ReadSample(
                        MF_SOURCE_READER_FIRST_VIDEO_STREAM,
                        0,
                        out _,
                        out uint streamFlags,
                        out _,
                        out IMFSample? sample);

                    if (hr < 0)
                    {
                        consecutiveFailures++;
                        if (consecutiveFailures > 8)
                        {
                            PreviewError?.Invoke("Live preview interrupted (camera busy or disconnected).");
                            break;
                        }
                        Thread.Sleep(40);
                        continue;
                    }

                    if ((streamFlags & MF_SOURCE_READERF_ENDOFSTREAM) != 0)
                    {
                        if (sample != null) Marshal.ReleaseComObject(sample);
                        break;
                    }

                    if ((streamFlags & MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED) != 0)
                    {
                        if (reader.GetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM, out var updated) == 0 && updated != null)
                        {
                            try
                            {
                                Guid gSize = MF_MT_FRAME_SIZE;
                                if (updated.GetUINT64(ref gSize, out ulong packed) == 0)
                                {
                                    int nw = (int)(packed >> 32);
                                    int nh = (int)(packed & 0xFFFFFFFF);
                                    if (nw > 0 && nh > 0 && (nw != width || nh != height))
                                    {
                                        width = nw;
                                        height = nh;
                                        destStride = width * 4;
                                        ring = new[] { new byte[destStride * height], new byte[destStride * height] };
                                    }
                                }
                                Guid gStride = MF_MT_DEFAULT_STRIDE;
                                if (updated.GetUINT32(ref gStride, out uint rawStride) == 0)
                                {
                                    defaultStride = unchecked((int)rawStride);
                                    absStride = Math.Max(width * 4, Math.Abs(defaultStride));
                                    bottomUp = defaultStride < 0;
                                }
                            }
                            finally
                            {
                                Marshal.ReleaseComObject(updated);
                            }
                        }
                    }

                    if (sample == null) continue;
                    consecutiveFailures = 0;

                    try
                    {
                        if (sample.ConvertToContiguousBuffer(out IMFMediaBuffer? buffer) == 0 && buffer != null)
                        {
                            try
                            {
                                if (buffer.Lock(out IntPtr srcPtr, out _, out uint curLen) == 0 && srcPtr != IntPtr.Zero)
                                {
                                    try
                                    {
                                        int needed = absStride * height;
                                        if (curLen >= (uint)Math.Min(needed, destStride * height))
                                        {
                                            byte[] dst = ring[ringIdx];
                                            ringIdx ^= 1;

                                            if (!bottomUp && absStride == destStride)
                                            {
                                                Marshal.Copy(srcPtr, dst, 0, dst.Length);
                                            }
                                            else
                                            {
                                                for (int y = 0; y < height; y++)
                                                {
                                                    int srcRow = bottomUp ? (height - 1 - y) : y;
                                                    IntPtr rowPtr = IntPtr.Add(srcPtr, srcRow * absStride);
                                                    Marshal.Copy(rowPtr, dst, y * destStride, destStride);
                                                }
                                            }

                                            FrameArrived?.Invoke(new FrameData
                                            {
                                                BgraPixels = dst,
                                                Width = width,
                                                Height = height,
                                                Stride = destStride
                                            });
                                        }
                                    }
                                    finally
                                    {
                                        buffer.Unlock();
                                    }
                                }
                            }
                            finally
                            {
                                Marshal.ReleaseComObject(buffer);
                            }
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(sample);
                    }
                }
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                {
                    PreviewError?.Invoke("Preview error: " + ex.Message);
                }
            }
            finally
            {
                if (reader != null)
                {
                    try { Marshal.ReleaseComObject(reader); } catch { }
                }
                if (mediaSource != null)
                {
                    try { mediaSource.Shutdown(); } catch { }
                    try { Marshal.ReleaseComObject(mediaSource); } catch { }
                }
                if (mfStarted)
                {
                    try { MFShutdown(); } catch { }
                }
            }
        }

        private static void SelectBestNativePreviewType(IMFSourceReader reader)
        {
            IMFMediaType? bestType = null;
            int bestScore = int.MaxValue;

            for (uint i = 0; i < 64; i++)
            {
                int hr = reader.GetNativeMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM, i, out var mt);
                if (hr != 0 || mt == null) break;

                Guid gSize = MF_MT_FRAME_SIZE;
                if (mt.GetUINT64(ref gSize, out ulong packed) == 0)
                {
                    int w = (int)(packed >> 32);
                    int h = (int)(packed & 0xFFFFFFFF);
                    if (w >= 320 && w <= 1280 && h >= 180)
                    {
                        // Prefer 16:9 widescreen preview up to 1280x720, targeting ~640x360 to keep CPU minimal
                        int widthDiff = Math.Abs(w - 640);
                        double aspect = (double)w / h;
                        int aspectPenalty = Math.Abs(aspect - (16.0 / 9.0)) < 0.12 ? 0 : 800;
                        int score = widthDiff + aspectPenalty;
                        if (score < bestScore)
                        {
                            if (bestType != null) Marshal.ReleaseComObject(bestType);
                            bestType = mt;
                            bestScore = score;
                            continue;
                        }
                    }
                }

                Marshal.ReleaseComObject(mt);
            }

            if (bestType != null)
            {
                try
                {
                    reader.SetCurrentMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM, IntPtr.Zero, bestType);
                }
                catch { }
                finally
                {
                    Marshal.ReleaseComObject(bestType);
                }
            }
        }

        private static IMFMediaSource? ActivateVideoCaptureSource(string devicePath, string friendlyName)
        {
            MFCreateAttributes(out var attr, 1);
            IntPtr arrayPtr = IntPtr.Zero;
            uint count = 0;
            try
            {
                Guid gType = MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE;
                Guid gVidCap = MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID;
                attr.SetGUID(ref gType, ref gVidCap);

                int hr = MFEnumDeviceSources(attr, out arrayPtr, out count);
                if (hr < 0 || arrayPtr == IntPtr.Zero || count == 0) return null;

                IMFActivate? exactMatch = null;
                IMFActivate? nameMatch = null;
                var activates = new IMFActivate[count];

                for (int i = 0; i < count; i++)
                {
                    IntPtr elemPtr = Marshal.ReadIntPtr(arrayPtr, i * IntPtr.Size);
                    if (elemPtr == IntPtr.Zero) continue;
                    var act = (IMFActivate)Marshal.GetObjectForIUnknown(elemPtr);
                    Marshal.Release(elemPtr);
                    activates[i] = act;

                    string symLink = GetAttrString(act, MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK);
                    string name = GetAttrString(act, MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME);

                    if (exactMatch == null && !string.IsNullOrEmpty(symLink) &&
                        string.Equals(symLink, devicePath, StringComparison.OrdinalIgnoreCase))
                    {
                        exactMatch = act;
                    }
                    else if (nameMatch == null && !string.IsNullOrEmpty(name) &&
                             string.Equals(name, friendlyName, StringComparison.OrdinalIgnoreCase))
                    {
                        nameMatch = act;
                    }
                }

                IMFActivate? chosen = exactMatch ?? nameMatch;
                IMFMediaSource? result = null;
                if (chosen != null)
                {
                    Guid iidSource = typeof(IMFMediaSource).GUID;
                    if (chosen.ActivateObject(ref iidSource, out object obj) == 0 && obj is IMFMediaSource src)
                    {
                        result = src;
                    }
                }

                for (int i = 0; i < count; i++)
                {
                    if (activates[i] != null) Marshal.ReleaseComObject(activates[i]);
                }

                return result;
            }
            finally
            {
                if (arrayPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(arrayPtr);
                Marshal.ReleaseComObject(attr);
            }
        }

        private static string GetAttrString(IMFAttributes attrs, Guid key)
        {
            if (attrs.GetAllocatedString(ref key, out IntPtr pStr, out _) == 0 && pStr != IntPtr.Zero)
            {
                try { return Marshal.PtrToStringUni(pStr) ?? string.Empty; }
                finally { Marshal.FreeCoTaskMem(pStr); }
            }
            return string.Empty;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }

        #region Media Foundation P/Invoke & COM Interop

        private const uint MF_VERSION = 0x00020070;
        private const uint MFSTARTUP_NOSOCKET = 0x1;
        private const uint MF_SOURCE_READER_FIRST_VIDEO_STREAM = 0xFFFFFFFC;
        private const uint MF_SOURCE_READERF_ENDOFSTREAM = 0x00000002;
        private const uint MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED = 0x00000020;

        private static readonly Guid MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE = new Guid("C60AC5FE-252A-478F-A0EF-BC8FA5F7CAD3");
        private static readonly Guid MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID = new Guid("8AC3587A-4AE7-42D8-99E0-0A6013EEF90F");
        private static readonly Guid MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME = new Guid("60D0E559-52F8-4FA2-BBCE-ACDB34A8EC01");
        private static readonly Guid MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK = new Guid("58F0AAD8-22BF-4F8A-BB3D-D2C4978C6E2F");
        private static readonly Guid MF_SOURCE_READER_ENABLE_VIDEO_PROCESSING = new Guid("FB394F3D-CCF1-42EE-BBB3-F9B845D5681D");
        private static readonly Guid MF_LOW_LATENCY = new Guid("9C27891A-ED7A-40E1-88E8-B22727A024EE");
        private static readonly Guid MF_MT_MAJOR_TYPE = new Guid("48EBA18E-F8C9-4687-BF11-0A74C9F96A8F");
        private static readonly Guid MF_MT_SUBTYPE = new Guid("F7E34C9A-42E8-4714-B74B-CB29D72C35E5");
        private static readonly Guid MF_MT_FRAME_SIZE = new Guid("1652C33D-D6B2-4012-B834-72030849A37D");
        private static readonly Guid MF_MT_DEFAULT_STRIDE = new Guid("644B4E48-1E02-4516-B0EB-C01CA9D49AC6");
        private static readonly Guid MFMediaType_Video = new Guid("73646976-0000-0010-8000-00AA00389B71");
        private static readonly Guid MFVideoFormat_RGB32 = new Guid("00000016-0000-0010-8000-00AA00389B71");

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFStartup(uint version, uint dwFlags);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFShutdown();

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateAttributes(out IMFAttributes ppMFAttributes, uint cInitialSize);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateMediaType(out IMFMediaType ppMFType);

        [DllImport("mf.dll", ExactSpelling = true)]
        private static extern int MFEnumDeviceSources(IMFAttributes pAttributes, out IntPtr pppSourceActivate, out uint pcSourceActivate);

        [DllImport("mfreadwrite.dll", ExactSpelling = true)]
        private static extern int MFCreateSourceReaderFromMediaSource(
            IMFMediaSource pMediaSource,
            IMFAttributes? pAttributes,
            out IMFSourceReader ppSourceReader);

        [ComImport]
        [Guid("2CD2D921-C447-44A7-A13C-4ADABFC247E3")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFAttributes
        {
            [PreserveSig] int GetItem(ref Guid guidKey, IntPtr pValue);
            [PreserveSig] int GetItemType(ref Guid guidKey, out int pType);
            [PreserveSig] int CompareItem(ref Guid guidKey, IntPtr Value, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
            [PreserveSig] int Compare(IMFAttributes pTheirs, int MatchType, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
            [PreserveSig] int GetUINT32(ref Guid guidKey, out uint punValue);
            [PreserveSig] int GetUINT64(ref Guid guidKey, out ulong punValue);
            [PreserveSig] int GetDouble(ref Guid guidKey, out double pfValue);
            [PreserveSig] int GetGUID(ref Guid guidKey, out Guid pguidValue);
            [PreserveSig] int GetStringLength(ref Guid guidKey, out uint pcchLength);
            [PreserveSig] int GetString(ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
            [PreserveSig] int GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
            [PreserveSig] int GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
            [PreserveSig] int GetBlob(ref Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
            [PreserveSig] int GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
            [PreserveSig] int GetUnknown(ref Guid guidKey, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int SetItem(ref Guid guidKey, IntPtr Value);
            [PreserveSig] int DeleteItem(ref Guid guidKey);
            [PreserveSig] int DeleteAllItems();
            [PreserveSig] int SetUINT32(ref Guid guidKey, uint unValue);
            [PreserveSig] int SetUINT64(ref Guid guidKey, ulong unValue);
            [PreserveSig] int SetDouble(ref Guid guidKey, double fValue);
            [PreserveSig] int SetGUID(ref Guid guidKey, ref Guid guidValue);
            [PreserveSig] int SetString(ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
            [PreserveSig] int SetBlob(ref Guid guidKey, IntPtr pBuf, uint cbBufSize);
            [PreserveSig] int SetUnknown(ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
            [PreserveSig] int LockStore();
            [PreserveSig] int UnlockStore();
            [PreserveSig] int GetCount(out uint pcItems);
            [PreserveSig] int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
            [PreserveSig] int CopyAllItems(IMFAttributes pDest);
        }

        [ComImport]
        [Guid("7FEE9E9A-4A89-47A6-899C-B6A53A70FB67")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFActivate : IMFAttributes
        {
            [PreserveSig] new int GetItem(ref Guid guidKey, IntPtr pValue);
            [PreserveSig] new int GetItemType(ref Guid guidKey, out int pType);
            [PreserveSig] new int CompareItem(ref Guid guidKey, IntPtr Value, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
            [PreserveSig] new int Compare(IMFAttributes pTheirs, int MatchType, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
            [PreserveSig] new int GetUINT32(ref Guid guidKey, out uint punValue);
            [PreserveSig] new int GetUINT64(ref Guid guidKey, out ulong punValue);
            [PreserveSig] new int GetDouble(ref Guid guidKey, out double pfValue);
            [PreserveSig] new int GetGUID(ref Guid guidKey, out Guid pguidValue);
            [PreserveSig] new int GetStringLength(ref Guid guidKey, out uint pcchLength);
            [PreserveSig] new int GetString(ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
            [PreserveSig] new int GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
            [PreserveSig] new int GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
            [PreserveSig] new int GetBlob(ref Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
            [PreserveSig] new int GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
            [PreserveSig] new int GetUnknown(ref Guid guidKey, ref Guid riid, out IntPtr ppv);
            [PreserveSig] new int SetItem(ref Guid guidKey, IntPtr Value);
            [PreserveSig] new int DeleteItem(ref Guid guidKey);
            [PreserveSig] new int DeleteAllItems();
            [PreserveSig] new int SetUINT32(ref Guid guidKey, uint unValue);
            [PreserveSig] new int SetUINT64(ref Guid guidKey, ulong unValue);
            [PreserveSig] new int SetDouble(ref Guid guidKey, double fValue);
            [PreserveSig] new int SetGUID(ref Guid guidKey, ref Guid guidValue);
            [PreserveSig] new int SetString(ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
            [PreserveSig] new int SetBlob(ref Guid guidKey, IntPtr pBuf, uint cbBufSize);
            [PreserveSig] new int SetUnknown(ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
            [PreserveSig] new int LockStore();
            [PreserveSig] new int UnlockStore();
            [PreserveSig] new int GetCount(out uint pcItems);
            [PreserveSig] new int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
            [PreserveSig] new int CopyAllItems(IMFAttributes pDest);

            [PreserveSig] int ActivateObject(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
            [PreserveSig] int ShutdownObject();
            [PreserveSig] int DetachObject();
        }

        [ComImport]
        [Guid("44AE0FA8-EA31-4109-8D2E-4CAE4997C555")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaType : IMFAttributes
        {
            [PreserveSig] new int GetItem(ref Guid guidKey, IntPtr pValue);
            [PreserveSig] new int GetItemType(ref Guid guidKey, out int pType);
            [PreserveSig] new int CompareItem(ref Guid guidKey, IntPtr Value, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
            [PreserveSig] new int Compare(IMFAttributes pTheirs, int MatchType, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
            [PreserveSig] new int GetUINT32(ref Guid guidKey, out uint punValue);
            [PreserveSig] new int GetUINT64(ref Guid guidKey, out ulong punValue);
            [PreserveSig] new int GetDouble(ref Guid guidKey, out double pfValue);
            [PreserveSig] new int GetGUID(ref Guid guidKey, out Guid pguidValue);
            [PreserveSig] new int GetStringLength(ref Guid guidKey, out uint pcchLength);
            [PreserveSig] new int GetString(ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
            [PreserveSig] new int GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
            [PreserveSig] new int GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
            [PreserveSig] new int GetBlob(ref Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
            [PreserveSig] new int GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
            [PreserveSig] new int GetUnknown(ref Guid guidKey, ref Guid riid, out IntPtr ppv);
            [PreserveSig] new int SetItem(ref Guid guidKey, IntPtr Value);
            [PreserveSig] new int DeleteItem(ref Guid guidKey);
            [PreserveSig] new int DeleteAllItems();
            [PreserveSig] new int SetUINT32(ref Guid guidKey, uint unValue);
            [PreserveSig] new int SetUINT64(ref Guid guidKey, ulong unValue);
            [PreserveSig] new int SetDouble(ref Guid guidKey, double fValue);
            [PreserveSig] new int SetGUID(ref Guid guidKey, ref Guid guidValue);
            [PreserveSig] new int SetString(ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
            [PreserveSig] new int SetBlob(ref Guid guidKey, IntPtr pBuf, uint cbBufSize);
            [PreserveSig] new int SetUnknown(ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
            [PreserveSig] new int LockStore();
            [PreserveSig] new int UnlockStore();
            [PreserveSig] new int GetCount(out uint pcItems);
            [PreserveSig] new int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
            [PreserveSig] new int CopyAllItems(IMFAttributes pDest);

            [PreserveSig] int GetMajorType(out Guid pguidMajorType);
            [PreserveSig] int IsCompressedFormat([MarshalAs(UnmanagedType.Bool)] out bool pfCompressed);
            [PreserveSig] int IsEqual(IMFMediaType pIMediaType, out uint pdwFlags);
            [PreserveSig] int GetRepresentation(Guid guidRepresentation, out IntPtr ppvRepresentation);
            [PreserveSig] int FreeRepresentation(Guid guidRepresentation, IntPtr pvRepresentation);
        }

        [ComImport]
        [Guid("279A808D-AEC7-40C8-9C6B-A6B492C78A66")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaSource
        {
            // IMFMediaEventGenerator (4 slots)
            [PreserveSig] int GetEvent(uint dwFlags, out IntPtr ppEvent);
            [PreserveSig] int BeginGetEvent(IntPtr pCallback, IntPtr punkState);
            [PreserveSig] int EndGetEvent(IntPtr pResult, out IntPtr ppEvent);
            [PreserveSig] int QueueEvent(uint met, ref Guid guidExtendedType, int hrStatus, IntPtr pvValue);
            // IMFMediaSource (6 slots)
            [PreserveSig] int GetCharacteristics(out uint pdwCharacteristics);
            [PreserveSig] int CreatePresentationDescriptor(out IntPtr ppPresentationDescriptor);
            [PreserveSig] int Start(IntPtr pPresentationDescriptor, IntPtr pguidTimeFormat, IntPtr pvarStartPosition);
            [PreserveSig] int Stop();
            [PreserveSig] int Pause();
            [PreserveSig] int Shutdown();
        }

        [ComImport]
        [Guid("70AE66F2-C809-4E4F-8915-BDCB406B7993")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSourceReader
        {
            [PreserveSig] int GetStreamSelection(uint dwStreamIndex, [MarshalAs(UnmanagedType.Bool)] out bool pfSelected);
            [PreserveSig] int SetStreamSelection(uint dwStreamIndex, [MarshalAs(UnmanagedType.Bool)] bool fSelected);
            [PreserveSig] int GetNativeMediaType(uint dwStreamIndex, uint dwMediaTypeIndex, out IMFMediaType? ppMediaType);
            [PreserveSig] int GetCurrentMediaType(uint dwStreamIndex, out IMFMediaType? ppMediaType);
            [PreserveSig] int SetCurrentMediaType(uint dwStreamIndex, IntPtr pdwReserved, IMFMediaType pMediaType);
            [PreserveSig] int SetCurrentPosition(ref Guid guidTimeFormat, IntPtr varPosition);
            [PreserveSig] int ReadSample(
                uint dwStreamIndex,
                uint dwControlFlags,
                out uint pdwActualStreamIndex,
                out uint pdwStreamFlags,
                out long pllTimestamp,
                out IMFSample? ppSample);
            [PreserveSig] int Flush(uint dwStreamIndex);
            [PreserveSig] int GetServiceForStream(uint dwStreamIndex, ref Guid guidService, ref Guid riid, out IntPtr ppvObject);
            [PreserveSig] int GetPresentationAttribute(uint dwStreamIndex, ref Guid guidAttribute, IntPtr pvarAttribute);
        }

        [ComImport]
        [Guid("C40A00F2-B93A-4D80-AE8C-5A1C634F58E4")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSample : IMFAttributes
        {
            [PreserveSig] new int GetItem(ref Guid guidKey, IntPtr pValue);
            [PreserveSig] new int GetItemType(ref Guid guidKey, out int pType);
            [PreserveSig] new int CompareItem(ref Guid guidKey, IntPtr Value, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
            [PreserveSig] new int Compare(IMFAttributes pTheirs, int MatchType, [MarshalAs(UnmanagedType.Bool)] out bool pbResult);
            [PreserveSig] new int GetUINT32(ref Guid guidKey, out uint punValue);
            [PreserveSig] new int GetUINT64(ref Guid guidKey, out ulong punValue);
            [PreserveSig] new int GetDouble(ref Guid guidKey, out double pfValue);
            [PreserveSig] new int GetGUID(ref Guid guidKey, out Guid pguidValue);
            [PreserveSig] new int GetStringLength(ref Guid guidKey, out uint pcchLength);
            [PreserveSig] new int GetString(ref Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
            [PreserveSig] new int GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
            [PreserveSig] new int GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
            [PreserveSig] new int GetBlob(ref Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
            [PreserveSig] new int GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
            [PreserveSig] new int GetUnknown(ref Guid guidKey, ref Guid riid, out IntPtr ppv);
            [PreserveSig] new int SetItem(ref Guid guidKey, IntPtr Value);
            [PreserveSig] new int DeleteItem(ref Guid guidKey);
            [PreserveSig] new int DeleteAllItems();
            [PreserveSig] new int SetUINT32(ref Guid guidKey, uint unValue);
            [PreserveSig] new int SetUINT64(ref Guid guidKey, ulong unValue);
            [PreserveSig] new int SetDouble(ref Guid guidKey, double fValue);
            [PreserveSig] new int SetGUID(ref Guid guidKey, ref Guid guidValue);
            [PreserveSig] new int SetString(ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
            [PreserveSig] new int SetBlob(ref Guid guidKey, IntPtr pBuf, uint cbBufSize);
            [PreserveSig] new int SetUnknown(ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
            [PreserveSig] new int LockStore();
            [PreserveSig] new int UnlockStore();
            [PreserveSig] new int GetCount(out uint pcItems);
            [PreserveSig] new int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
            [PreserveSig] new int CopyAllItems(IMFAttributes pDest);

            [PreserveSig] int GetSampleFlags(out uint pdwSampleFlags);
            [PreserveSig] int SetSampleFlags(uint dwSampleFlags);
            [PreserveSig] int GetSampleTime(out long phnsSampleTime);
            [PreserveSig] int SetSampleTime(long hnsSampleTime);
            [PreserveSig] int GetSampleDuration(out long phnsSampleDuration);
            [PreserveSig] int SetSampleDuration(long hnsSampleDuration);
            [PreserveSig] int GetBufferCount(out uint pdwBufferCount);
            [PreserveSig] int GetBufferByIndex(uint dwIndex, out IMFMediaBuffer ppBuffer);
            [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer ppBuffer);
            [PreserveSig] int AddBuffer(IMFMediaBuffer pBuffer);
            [PreserveSig] int RemoveBufferByIndex(uint dwIndex);
            [PreserveSig] int RemoveAllBuffers();
            [PreserveSig] int GetTotalLength(out uint pcbTotalLength);
            [PreserveSig] int CopyToBuffer(IMFMediaBuffer pBuffer);
        }

        [ComImport]
        [Guid("045FA593-8799-42B8-BC8D-8968C6453507")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaBuffer
        {
            [PreserveSig] int Lock(out IntPtr ppbBuffer, out uint pcbMaxLength, out uint pcbCurrentLength);
            [PreserveSig] int Unlock();
            [PreserveSig] int GetCurrentLength(out uint pcbCurrentLength);
            [PreserveSig] int SetCurrentLength(uint cbCurrentLength);
            [PreserveSig] int GetMaxLength(out uint pcbMaxLength);
        }

        #endregion
    }
}
