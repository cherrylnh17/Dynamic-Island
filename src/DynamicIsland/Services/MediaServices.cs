using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DynamicIsland.Core;
using DynamicIsland.Interop;

namespace DynamicIsland.Services;

public enum MediaCommand { PlayPause, Next, Previous }

/// <summary>Now-playing state shown in the panel.</summary>
public sealed class MediaState : ObservableObject
{
    private bool _hasSession;
    public bool HasSession { get => _hasSession; set => SetProperty(ref _hasSession, value); }

    private string _title = "";
    public string Title { get => _title; set => SetProperty(ref _title, value); }

    private string _artist = "";
    public string Artist { get => _artist; set => SetProperty(ref _artist, value); }

    private string _appName = "";
    public string AppName { get => _appName; set => SetProperty(ref _appName, value); }

    private bool _isPlaying;
    public bool IsPlaying { get => _isPlaying; set { if (SetProperty(ref _isPlaying, value)) OnPropertyChanged(nameof(PlayPauseGlyph)); } }

    public string PlayPauseGlyph => IsPlaying ? Glyphs.Pause : Glyphs.Play;

    private bool _canNext;
    public bool CanNext { get => _canNext; set => SetProperty(ref _canNext, value); }

    private bool _canPrevious;
    public bool CanPrevious { get => _canPrevious; set => SetProperty(ref _canPrevious, value); }

    private ImageSource? _art;
    public ImageSource? Art { get => _art; set { if (SetProperty(ref _art, value)) OnPropertyChanged(nameof(HasArt)); } }

    public bool HasArt => Art != null;

    private Color _accent = Color.FromRgb(0x0A, 0x84, 0xFF);
    public Color Accent { get => _accent; set { if (SetProperty(ref _accent, value)) OnPropertyChanged(nameof(AccentBrush)); } }

    public Brush AccentBrush
    {
        get
        {
            var b = new SolidColorBrush(Accent);
            b.Freeze();
            return b;
        }
    }

    private double _progress;
    public double Progress { get => _progress; set => SetProperty(ref _progress, value); }

    private string _positionText = "";
    public string PositionText { get => _positionText; set => SetProperty(ref _positionText, value); }

    private string _durationText = "";
    public string DurationText { get => _durationText; set => SetProperty(ref _durationText, value); }

    private bool _hasTimeline;
    public bool HasTimeline { get => _hasTimeline; set => SetProperty(ref _hasTimeline, value); }

    // Raw timeline (ticks) used to extrapolate the position between polls.
    internal long StartTicks, EndTicks, PositionTicks;
    internal DateTime PositionUpdatedUtc;

    public void UpdateTimeline(DateTime nowUtc)
    {
        long duration = EndTicks - StartTicks;
        if (!HasSession || duration <= TimeSpan.TicksPerSecond)
        {
            HasTimeline = false;
            return;
        }
        long pos = PositionTicks - StartTicks;
        if (IsPlaying && PositionUpdatedUtc > DateTime.MinValue)
        {
            var delta = (nowUtc - PositionUpdatedUtc).Ticks;
            if (delta > 0 && delta < TimeSpan.TicksPerHour) pos += delta;
        }
        pos = Math.Clamp(pos, 0, duration);
        HasTimeline = true;
        Progress = (double)pos / duration;
        PositionText = Fmt.Clock(TimeSpan.FromTicks(pos));
        DurationText = Fmt.Clock(TimeSpan.FromTicks(duration));
    }

    public void Clear()
    {
        HasSession = false;
        Title = Artist = AppName = "";
        IsPlaying = false;
        Art = null;
        HasTimeline = false;
        Progress = 0;
    }
}

/// <summary>
/// Now playing from any app that uses Windows media controls (Spotify, browsers, Media Player...).
/// Uses GlobalSystemMediaTransportControlsSessionManager through raw WinRT calls on a dedicated MTA thread.
/// </summary>
public sealed class MediaService : IslandService
{
    // IIDs (Windows.Media.Control) and vtable slots — see windows-rs bindings / Windows SDK metadata.
    private static readonly Guid IID_ManagerStatics = new("2050C4EE-11A0-57DE-AED7-C97C70338245");
    private static readonly Guid IID_IStream = new("0000000C-0000-0000-C000-000000000046");
    private const string ManagerClass = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";

    private sealed record Snapshot(
        string AppId, string Title, string Artist, string Album, int Status,
        bool CanNext, bool CanPrevious, long Start, long End, long Position, long UpdatedUtc,
        bool KeyChanged, bool ArtUpdated, byte[]? Thumbnail);

    /// <summary>Worker-thread bookkeeping: current track key and whether its cover art still has to be fetched.</summary>
    private sealed class TrackTracker
    {
        public string Key = "";
        public bool ArtPending;
        public int ArtAttempts;
    }

    private readonly ConcurrentQueue<MediaCommand> _commands = new();
    private readonly AutoResetEvent _wake = new(false);
    private Thread? _thread;
    private DateTime? _pausedSinceUtc;
    private bool _seenFirst;
    private readonly VisualizerService _visualizer;

    public MediaService(IslandContext ctx, VisualizerService visualizer) : base(ctx) => _visualizer = visualizer;

    public override string Name => "Media";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Media;

    public MediaState State { get; } = new();

    public RelayCommand PlayPauseCommand => _playPause ??= new RelayCommand(() => Send(MediaCommand.PlayPause));
    public RelayCommand NextCommand => _next ??= new RelayCommand(() => Send(MediaCommand.Next));
    public RelayCommand PreviousCommand => _prev ??= new RelayCommand(() => Send(MediaCommand.Previous));
    private RelayCommand? _playPause, _next, _prev;

    protected override void OnStart()
    {
        _seenFirst = false;
        var ct = StopToken;
        _thread = new Thread(() => Worker(ct)) { IsBackground = true, Name = "MediaWorker" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    protected override void OnStop()
    {
        _wake.Set();
        _thread = null;
        Activities.Remove("media");
        Activities.Remove("media.track");
        State.Clear();
        _visualizer.SetWanted(false);
    }

    public void Send(MediaCommand command)
    {
        if (!IsRunning) return;
        _commands.Enqueue(command);
        // Optimistic UI for play/pause.
        if (command == MediaCommand.PlayPause) State.IsPlaying = !State.IsPlaying;
        _wake.Set();
    }

    // ------------------------------------------------------------------ worker thread

    private void Worker(CancellationToken ct)
    {
        try { WinRT.InitializeThread(); }
        catch (Exception ex) { Log.Error("Media: inisialisasi WinRT gagal", ex); return; }

        IntPtr manager = IntPtr.Zero;
        var tracker = new TrackTracker();
        int errors = 0;
        var handles = new WaitHandle[] { _wake, ct.WaitHandle };
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    if (manager == IntPtr.Zero) manager = CreateManager(ct);
                    ProcessCommands(manager, ct);
                    var snap = Read(manager, tracker, ct);
                    Ui.Post(() => Apply(snap));
                    errors = 0;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    errors++;
                    if (errors == 1 || errors % 100 == 0) Log.Warn("Media: gagal membaca sesi", ex);
                    WinRT.Release(ref manager);
                    if (errors > 3) ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(Math.Min(30, errors * 2)));
                }
                WaitHandle.WaitAny(handles, State.HasSession ? 1000 : 2000);
            }
        }
        finally
        {
            WinRT.Release(ref manager);
        }
    }

    private static IntPtr CreateManager(CancellationToken ct)
    {
        var statics = WinRT.GetActivationFactory(ManagerClass, IID_ManagerStatics);
        try
        {
            WinRT.Check(WinRT.GetPtr(statics, 6, out var op)); // RequestAsync
            return WinRT.AwaitPtr(op, 8000, ct);
        }
        finally
        {
            WinRT.Release(ref statics);
        }
    }

    private void ProcessCommands(IntPtr manager, CancellationToken ct)
    {
        while (_commands.TryDequeue(out var cmd))
        {
            if (WinRT.GetPtr(manager, 6, out var session) < 0 || session == IntPtr.Zero) continue;
            try
            {
                int slot = cmd switch
                {
                    MediaCommand.Next => 16,      // TrySkipNextAsync
                    MediaCommand.Previous => 17,  // TrySkipPreviousAsync
                    _ => 20,                      // TryTogglePlayPauseAsync
                };
                if (WinRT.GetPtr(session, slot, out var op) >= 0 && op != IntPtr.Zero)
                {
                    try { WinRT.AwaitBool(op, 3000, ct); }
                    catch (Exception ex) { Log.Warn("Media: perintah gagal", ex); }
                }
            }
            finally
            {
                WinRT.Release(ref session);
            }
            Thread.Sleep(150); // let the player update its state
        }
    }

    private static Snapshot? Read(IntPtr manager, TrackTracker tracker, CancellationToken ct)
    {
        WinRT.Check(WinRT.GetPtr(manager, 6, out var session)); // GetCurrentSession
        if (session == IntPtr.Zero)
        {
            tracker.Key = "";
            tracker.ArtPending = false;
            return null;
        }
        try
        {
            string appId = WinRT.GetString(session, 6); // SourceAppUserModelId

            int status = 0;
            bool canNext = false, canPrev = false;
            if (WinRT.GetPtr(session, 9, out var info) >= 0 && info != IntPtr.Zero) // GetPlaybackInfo
            {
                try
                {
                    WinRT.GetInt32(info, 7, out status); // PlaybackStatus
                    if (WinRT.GetPtr(info, 6, out var controls) >= 0 && controls != IntPtr.Zero) // Controls
                    {
                        try
                        {
                            WinRT.GetBool(controls, 12, out canNext);  // IsNextEnabled
                            WinRT.GetBool(controls, 13, out canPrev);  // IsPreviousEnabled
                        }
                        finally { WinRT.Release(ref controls); }
                    }
                }
                finally { WinRT.Release(ref info); }
            }

            long start = 0, end = 0, pos = 0, updated = 0;
            if (WinRT.GetPtr(session, 8, out var tl) >= 0 && tl != IntPtr.Zero) // GetTimelineProperties
            {
                try
                {
                    WinRT.GetInt64(tl, 6, out start);    // StartTime
                    WinRT.GetInt64(tl, 7, out end);      // EndTime
                    WinRT.GetInt64(tl, 10, out pos);     // Position
                    WinRT.GetInt64(tl, 11, out updated); // LastUpdatedTime
                }
                finally { WinRT.Release(ref tl); }
            }

            string title = "", artist = "", album = "";
            bool keyChanged = false, artUpdated = false;
            byte[]? thumb = null;
            WinRT.Check(WinRT.GetPtr(session, 7, out var propsOp)); // TryGetMediaPropertiesAsync
            var props = WinRT.AwaitPtr(propsOp, 4000, ct);
            if (props != IntPtr.Zero)
            {
                try
                {
                    title = WinRT.GetString(props, 6);   // Title
                    artist = WinRT.GetString(props, 9);  // Artist
                    album = WinRT.GetString(props, 10);  // AlbumTitle
                    if (string.IsNullOrEmpty(artist)) artist = WinRT.GetString(props, 8); // AlbumArtist
                    var key = appId + "\u0001" + title + "\u0001" + artist + "\u0001" + album;
                    if (key != tracker.Key)
                    {
                        tracker.Key = key;
                        tracker.ArtPending = true;
                        tracker.ArtAttempts = 0;
                        keyChanged = true;
                    }
                    // Some players publish the title first and the art a moment later, so retry a few polls.
                    if (tracker.ArtPending && tracker.ArtAttempts++ < 6)
                    {
                        if (WinRT.GetPtr(props, 15, out var thumbRef) >= 0 && thumbRef != IntPtr.Zero) // Thumbnail
                        {
                            try { thumb = ReadThumbnail(thumbRef, ct); }
                            catch (Exception ex) { Log.Warn("Media: sampul gagal dibaca", ex); }
                            finally { WinRT.Release(ref thumbRef); }
                        }
                        if (thumb != null)
                        {
                            tracker.ArtPending = false;
                            artUpdated = true;
                        }
                    }
                }
                finally { WinRT.Release(ref props); }
            }

            return new Snapshot(appId, title, artist, album, status, canNext, canPrev, start, end, pos, updated, keyChanged, artUpdated, thumb);
        }
        finally
        {
            WinRT.Release(ref session);
        }
    }

    [DllImport("shcore.dll")]
    private static extern int CreateStreamOverRandomAccessStream(IntPtr randomAccessStream, ref Guid riid, out IntPtr ppv);

    private static unsafe byte[]? ReadThumbnail(IntPtr streamRef, CancellationToken ct)
    {
        WinRT.Check(WinRT.GetPtr(streamRef, 6, out var openOp)); // IRandomAccessStreamReference.OpenReadAsync
        var stream = WinRT.AwaitPtr(openOp, 4000, ct);
        if (stream == IntPtr.Zero) return null;
        IntPtr istream = IntPtr.Zero;
        try
        {
            var iid = IID_IStream;
            WinRT.Check(CreateStreamOverRandomAccessStream(stream, ref iid, out istream));
            using var ms = new MemoryStream();
            var chunk = new byte[64 * 1024];
            var read = (delegate* unmanaged[Stdcall]<IntPtr, byte*, uint, uint*, int>)(*(void***)istream)[3]; // ISequentialStream.Read
            fixed (byte* p = chunk)
            {
                for (int guard = 0; guard < 256; guard++)
                {
                    uint got = 0;
                    int hr = read(istream, p, (uint)chunk.Length, &got);
                    if (hr < 0 || got == 0) break;
                    ms.Write(chunk, 0, (int)got);
                    if (ms.Length > 8 * 1024 * 1024 || hr == 1) break;
                }
            }
            return ms.Length > 0 ? ms.ToArray() : null;
        }
        finally
        {
            WinRT.Release(ref istream);
            WinRT.Release(ref stream);
        }
    }

    // ------------------------------------------------------------------ UI thread

    private void Apply(Snapshot? s)
    {
        if (!IsRunning) return;
        var st = State;
        if (s == null || (string.IsNullOrEmpty(s.Title) && s.Status != 4))
        {
            if (st.HasSession) st.Clear();
            Activities.Remove("media");
            _visualizer.SetWanted(false);
            _pausedSinceUtc = null;
            return;
        }

        bool playing = s.Status == 4;
        bool firstOfTrack = s.KeyChanged;
        st.HasSession = true;
        st.Title = string.IsNullOrEmpty(s.Title) ? L.T("Tanpa judul") : s.Title;
        st.Artist = s.Artist;
        st.AppName = ToastParser.PrettyAppName(s.AppId);
        st.IsPlaying = playing;
        st.CanNext = s.CanNext;
        st.CanPrevious = s.CanPrevious;
        st.StartTicks = s.Start;
        st.EndTicks = s.End;
        st.PositionTicks = s.Position;
        st.PositionUpdatedUtc = WinRT.FromWinRTDateTime(s.UpdatedUtc);
        st.UpdateTimeline(DateTime.UtcNow);

        if (s.KeyChanged && !s.ArtUpdated)
        {
            st.Art = null;
            st.Accent = Color.FromRgb(0x0A, 0x84, 0xFF);
        }
        if (s.ArtUpdated)
        {
            var img = ImageHelper.Decode(s.Thumbnail, 160);
            st.Art = img;
            st.Accent = img != null ? ImageHelper.AccentColor(img) : Color.FromRgb(0x0A, 0x84, 0xFF);
            var track = Activities.Find("media.track");
            if (track != null) { track.Image = img; track.Accent = ImageHelper.ToHex(st.Accent); }
        }

        _visualizer.SetWanted(playing && Settings.Features.Visualizer);

        if (playing)
        {
            _pausedSinceUtc = null;
        }
        else
        {
            _pausedSinceUtc ??= DateTime.UtcNow;
            if (DateTime.UtcNow - _pausedSinceUtc.Value > TimeSpan.FromSeconds(60))
            {
                Activities.Remove("media");
                return;
            }
        }

        string accentHex = ImageHelper.ToHex(st.Accent);
        Activities.Show("media", ActivityLevel.Ongoing, a =>
        {
            a.Source = Name;
            a.Kind = ActivityKind.Media;
            a.Glyph = Glyphs.Music;
            a.Image = st.Art;
            a.Title = st.Title;
            a.Subtitle = string.IsNullOrEmpty(st.Artist) ? st.AppName : st.Artist;
            a.RightText = playing ? null : L.T("Jeda");
            a.Accent = accentHex;
            a.ShowVisualizer = playing && Settings.Features.Visualizer;
            a.Clicked = () => Ctx.OpenPanel?.Invoke("home");
        });

        if (firstOfTrack && playing && _seenFirst && !string.IsNullOrEmpty(s.Title))
        {
            Flash("media.track", a =>
            {
                a.Kind = ActivityKind.Media;
                a.Glyph = Glyphs.Music;
                a.Image = st.Art;
                a.Title = st.Title;
                a.Subtitle = string.IsNullOrEmpty(st.Artist) ? st.AppName : $"{st.Artist} • {st.AppName}";
                a.RightText = null;
                a.Accent = accentHex;
                a.ShowVisualizer = false;
                a.Clicked = () => Ctx.OpenPanel?.Invoke("home");
            }, 3.5);
        }
        _seenFirst = true;
    }
}

/// <summary>
/// Audio visualizer: WASAPI loopback capture of the default output + FFT into bands.
/// Runs only while something is playing.
/// </summary>
public sealed class VisualizerService : IslandService
{
    public const int BandCount = 16;
    private readonly float[] _levels = new float[BandCount];
    private volatile bool _wanted;
    private Thread? _thread;
    private CancellationTokenSource? _captureCts;

    public VisualizerService(IslandContext ctx) : base(ctx) { }

    public override string Name => "Visualizer";
    public override bool IsEnabledInSettings(FeatureToggles f) => f.Visualizer && f.Media;

    /// <summary>Smoothed band levels 0..1 (read by the UI at ~30 fps).</summary>
    public float[] Levels => _levels;

    public bool IsCapturing => _thread != null;

    public void SetWanted(bool wanted)
    {
        _wanted = wanted;
        Update();
    }

    protected override void OnStart() => Update();

    protected override void OnStop()
    {
        StopCapture();
        Array.Clear(_levels);
    }

    private void Update()
    {
        bool shouldRun = IsRunningOrStarting && _wanted;
        if (shouldRun && _thread == null) StartCapture();
        else if (!shouldRun && _thread != null) StopCapture();
    }

    // Start() sets IsRunning after OnStart, so OnStart → Update must see "starting".
    private bool IsRunningOrStarting => IsRunning || StopToken.CanBeCanceled && !StopToken.IsCancellationRequested;

    private void StartCapture()
    {
        _captureCts = new CancellationTokenSource();
        var ct = _captureCts.Token;
        _thread = new Thread(() => CaptureLoop(ct)) { IsBackground = true, Name = "VisualizerCapture", Priority = ThreadPriority.BelowNormal };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    private void StopCapture()
    {
        try { _captureCts?.Cancel(); } catch { /* ignore */ }
        _captureCts = null;
        _thread = null;
        for (int i = 0; i < _levels.Length; i++) _levels[i] = 0;
    }

    private void CaptureLoop(CancellationToken ct)
    {
        int failures = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                CaptureSession(ct);
                failures = 0;
            }
            catch (Exception ex)
            {
                if (failures++ == 0) Log.Warn("Visualizer: capture gagal", ex);
                if (failures > 5) return;
            }
            ct.WaitHandle.WaitOne(1000);
        }
    }

    private unsafe void CaptureSession(CancellationToken ct)
    {
        IMMDeviceEnumerator? en = null;
        IMMDevice? dev = null;
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        try
        {
            en = CoreAudio.CreateEnumerator();
            if (en.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out dev) < 0 || dev == null) return;
            client = CoreAudio.Activate<IAudioClient>(dev, CoreAudio.IID_IAudioClient);
            WinRT.Check(client.GetMixFormat(out var fmt));
            int channels, rate, bits;
            bool isFloat;
            try
            {
                ushort tag = (ushort)Marshal.ReadInt16(fmt, 0);
                channels = (ushort)Marshal.ReadInt16(fmt, 2);
                rate = Marshal.ReadInt32(fmt, 4);
                bits = (ushort)Marshal.ReadInt16(fmt, 14);
                isFloat = tag == 3;
                if (tag == 0xFFFE)
                {
                    var sub = Marshal.PtrToStructure<Guid>(fmt + 24);
                    isFloat = sub == CoreAudio.SubtypeIeeeFloat;
                }
                WinRT.Check(client.Initialize(CoreAudio.AUDCLNT_SHAREMODE_SHARED, CoreAudio.AUDCLNT_STREAMFLAGS_LOOPBACK, 2_000_000, 0, fmt, IntPtr.Zero));
            }
            finally
            {
                Marshal.FreeCoTaskMem(fmt);
            }
            if (channels <= 0 || rate <= 0) return;

            var iid = CoreAudio.IID_IAudioCaptureClient;
            WinRT.Check(client.GetService(ref iid, out var capObj));
            capture = (IAudioCaptureClient)capObj;
            WinRT.Check(client.Start());

            const int N = 1024;
            var mono = new float[N];
            var re = new float[N];
            var im = new float[N];
            var bands = new float[BandCount];
            int filled = 0;
            int bytesPerSample = bits / 8;
            var lastData = DateTime.UtcNow;

            while (!ct.IsCancellationRequested)
            {
                Thread.Sleep(15);
                bool got = false;
                for (int guard = 0; guard < 64; guard++)
                {
                    int hr = capture.GetNextPacketSize(out uint packet);
                    if (hr < 0) throw new COMException("GetNextPacketSize", hr);
                    if (packet == 0) break;
                    hr = capture.GetBuffer(out var data, out uint frames, out uint flags, out _, out _);
                    if (hr < 0) throw new COMException("GetBuffer", hr);
                    got = true;
                    bool silent = (flags & CoreAudio.AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                    byte* p = (byte*)data;
                    for (uint f = 0; f < frames; f++)
                    {
                        float sum = 0;
                        if (!silent)
                        {
                            for (int c = 0; c < channels; c++)
                            {
                                byte* s = p + (f * channels + c) * bytesPerSample;
                                sum += isFloat && bits == 32 ? *(float*)s
                                     : bits == 16 ? *(short*)s / 32768f
                                     : bits == 32 ? *(int*)s / 2147483648f
                                     : bits == 24 ? ((s[0] << 8 | s[1] << 16 | s[2] << 24) >> 8) / 8388608f
                                     : 0f;
                            }
                        }
                        mono[filled++] = sum / channels;
                        if (filled == N)
                        {
                            Fft.ToBands(mono, rate, bands, re, im);
                            for (int b = 0; b < BandCount; b++)
                            {
                                float cur = _levels[b], target = bands[b];
                                _levels[b] = target > cur ? cur + (target - cur) * 0.65f : cur * 0.82f + target * 0.18f;
                            }
                            Array.Copy(mono, N / 2, mono, 0, N / 2);
                            filled = N / 2;
                        }
                    }
                    capture.ReleaseBuffer(frames);
                }

                if (got) lastData = DateTime.UtcNow;
                else if (DateTime.UtcNow - lastData > TimeSpan.FromMilliseconds(120))
                    for (int b = 0; b < BandCount; b++) _levels[b] *= 0.85f;
            }
            client.Stop();
        }
        finally
        {
            foreach (var o in new object?[] { capture, client, dev, en })
                if (o != null) try { Marshal.ReleaseComObject(o); } catch { /* ignore */ }
        }
    }
}

/// <summary>Image helpers for album art and icons.</summary>
public static class ImageHelper
{
    public static BitmapImage? Decode(byte[]? data, int decodeWidth)
    {
        if (data == null || data.Length == 0) return null;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            img.DecodePixelWidth = decodeWidth;
            img.StreamSource = new MemoryStream(data);
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch (Exception ex)
        {
            Log.Warn("Gagal decode gambar", ex);
            return null;
        }
    }

    /// <summary>A vivid average color of the image (for glow and visualizer).</summary>
    public static Color AccentColor(BitmapSource src)
    {
        try
        {
            var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            double sx = 24.0 / Math.Max(1, conv.PixelWidth), sy = 24.0 / Math.Max(1, conv.PixelHeight);
            var small = new TransformedBitmap(conv, new ScaleTransform(sx, sy));
            int w = small.PixelWidth, h = small.PixelHeight;
            if (w <= 0 || h <= 0) return Color.FromRgb(0x0A, 0x84, 0xFF);
            var px = new byte[w * h * 4];
            small.CopyPixels(px, w * 4, 0);
            double r = 0, g = 0, b = 0, wsum = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double bb = px[i] / 255.0, gg = px[i + 1] / 255.0, rr = px[i + 2] / 255.0;
                double max = Math.Max(rr, Math.Max(gg, bb)), min = Math.Min(rr, Math.Min(gg, bb));
                double sat = max <= 0 ? 0 : (max - min) / max;
                double weight = 0.05 + sat * sat * max;
                r += rr * weight; g += gg * weight; b += bb * weight; wsum += weight;
            }
            r /= wsum; g /= wsum; b /= wsum;
            // Boost so it reads well on black.
            double m = Math.Max(r, Math.Max(g, b));
            if (m < 0.55 && m > 0) { double k = 0.55 / m; r *= k; g *= k; b *= k; }
            return Color.FromRgb((byte)Math.Clamp(r * 255, 0, 255), (byte)Math.Clamp(g * 255, 0, 255), (byte)Math.Clamp(b * 255, 0, 255));
        }
        catch
        {
            return Color.FromRgb(0x0A, 0x84, 0xFF);
        }
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static Color ParseColor(string? hex, Color fallback)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            var o = ColorConverter.ConvertFromString(hex.Trim());
            return o is Color c ? c : fallback;
        }
        catch
        {
            return fallback;
        }
    }
}
