using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using LibVLCSharp.Shared;

namespace ServTV;

public partial class PlayerWindow : Window
{
    private readonly string _title;
    private readonly string _primaryUrl;
    private readonly string _altUrl;
    private readonly bool _isLive;

    private LibVLC? _libVLC;
    private MediaPlayer? _mediaPlayer;
    private Media? _currentMedia;
    private bool _usedAltUrl;
    private bool _isDraggingSlider;
    private bool _isFullscreen;
    private bool _isCleaningUp;

    private WindowStyle _savedWindowStyle = WindowStyle.SingleBorderWindow;
    private WindowState _savedWindowState = WindowState.Normal;
    private ResizeMode _savedResizeMode = ResizeMode.CanResize;

    private readonly DispatcherTimer _uiTimer;
    private readonly DispatcherTimer _hudHideTimer;

    private readonly float[] _speeds = { 1.0f, 1.25f, 1.5f, 2.0f, 0.75f };
    private int _speedIndex;

    private readonly (string Label, string? Ratio)[] _aspects =
    {
        ("📐 أصلي", null),
        ("📐 16:9", "16:9"),
        ("📐 21:9", "21:9"),
        ("📐 4:3", "4:3")
    };
    private int _aspectIndex;

    public event Action<string, int>? OnProgressReported;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public PlayerWindow(string title, string primaryUrl, string altUrl, bool isLive)
    {
        InitializeComponent();
        _title = string.IsNullOrWhiteSpace(title) ? "ServTV" : title;
        _primaryUrl = primaryUrl;
        _altUrl = altUrl;
        _isLive = isLive;

        Title = $"ServTV — {_title}";
        TitleText.Text = _title;

        if (_isLive)
        {
            SeekRow.Visibility = Visibility.Collapsed;
            RewindBtn.Visibility = Visibility.Collapsed;
            ForwardBtn.Visibility = Visibility.Collapsed;
            SpeedBtn.Visibility = Visibility.Collapsed;
            StatusText.Text = "● بث مباشر — مشغّل ServTV المدمج";
        }

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _uiTimer.Tick += UiTimer_Tick;

        _hudHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        _hudHideTimer.Tick += (_, _) =>
        {
            _hudHideTimer.Stop();
            if (_mediaPlayer?.IsPlaying == true && !_isDraggingSlider)
            {
                TopHud.Visibility = Visibility.Collapsed;
                BottomHud.Visibility = Visibility.Collapsed;
                Cursor = Cursors.None;
            }
        };

        SourceInitialized += (_, _) =>
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int darkMode = 1;
                DwmSetWindowAttribute(hwnd, 20, ref darkMode, sizeof(int));
            }
            catch { }
        };

        Loaded += PlayerWindow_Loaded;
    }

    private void PlayerWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            Core.Initialize();
            _libVLC = new LibVLC(
                "--network-caching=1500",
                "--live-caching=1200",
                "--file-caching=1500",
                "--clock-jitter=0",
                "--no-osd"
            );
            _mediaPlayer = new MediaPlayer(_libVLC);
            _mediaPlayer.Volume = 100;

            _mediaPlayer.Playing += (_, _) => Dispatcher.InvokeAsync(() =>
            {
                BufferingBadge.Visibility = Visibility.Collapsed;
                PlayPauseBtn.Content = "⏸ إيقاف";
                StatusText.Text = _isLive ? "● بث مباشر شغّال" : "مشغّل ServTV المدمج (4K / 8K)";
                ResetHudAutoHide();
            });

            _mediaPlayer.Buffering += (_, args) => Dispatcher.InvokeAsync(() =>
            {
                if (args.Cache < 99f)
                {
                    BufferingBadge.Visibility = Visibility.Visible;
                    BufferingText.Text = $"⏳ جاري التحميل... {(int)args.Cache}%";
                }
                else
                {
                    BufferingBadge.Visibility = Visibility.Collapsed;
                }
            });

            _mediaPlayer.EncounteredError += (_, _) => Dispatcher.InvokeAsync(() =>
            {
                if (!_usedAltUrl && !string.IsNullOrWhiteSpace(_altUrl) && _altUrl != _primaryUrl)
                {
                    _usedAltUrl = true;
                    StatusText.Text = "جاري التحويل للسيرفر الاحتياطي...";
                    StartPlayback(_altUrl);
                }
                else
                {
                    BufferingBadge.Visibility = Visibility.Visible;
                    BufferingText.Text = "⚠️ تعذر تشغيل الرابط — تأكد من الإنترنت أو جرّب لاحقاً";
                }
            });

            VideoView.MediaPlayer = _mediaPlayer;
            StartPlayback(_primaryUrl);
            _uiTimer.Start();
            ResetHudAutoHide();
        }
        catch (Exception ex)
        {
            BufferingBadge.Visibility = Visibility.Visible;
            BufferingText.Text = "⚠️ خطأ في تهيئة المشغّل: " + ex.Message;
        }
    }

    private void StartPlayback(string url)
    {
        if (_libVLC == null || _mediaPlayer == null) return;
        try
        {
            _currentMedia?.Dispose();
            _currentMedia = new Media(_libVLC, url, FromType.FromLocation);
            _currentMedia.AddOption(":avcodec-hw=any");
            _currentMedia.AddOption(":network-caching=1500");
            _currentMedia.AddOption(":http-user-agent=ServTV/2.1 (Windows)");
            _currentMedia.AddOption(":http-reconnect=true");
            _mediaPlayer.Play(_currentMedia);
        }
        catch (Exception ex)
        {
            BufferingBadge.Visibility = Visibility.Visible;
            BufferingText.Text = "⚠️ تعذر فتح البث: " + ex.Message;
        }
    }

    private void UiTimer_Tick(object? sender, EventArgs e)
    {
        if (_mediaPlayer == null || _isLive || _isDraggingSlider) return;
        long length = _mediaPlayer.Length;
        long time = _mediaPlayer.Time;
        if (length > 0 && time >= 0)
        {
            CurrentTimeText.Text = FormatTime(time);
            TotalTimeText.Text = FormatTime(length);
            SeekSlider.Value = Math.Clamp((double)time / length * 1000.0, 0, 1000);
        }
    }

    private static string FormatTime(long ms)
    {
        var ts = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
    }

    private void ResetHudAutoHide()
    {
        TopHud.Visibility = Visibility.Visible;
        BottomHud.Visibility = Visibility.Visible;
        Cursor = Cursors.Arrow;
        _hudHideTimer.Stop();
        _hudHideTimer.Start();
    }

    private void OverlayRoot_MouseMove(object sender, MouseEventArgs e) => ResetHudAutoHide();

    private void OverlayRoot_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        ResetHudAutoHide();
        if (e.ClickCount == 2)
        {
            ToggleFullscreen();
        }
    }

    private void PlayPauseBtn_Click(object sender, RoutedEventArgs e)
    {
        TogglePlayPause();
        ResetHudAutoHide();
    }

    private void TogglePlayPause()
    {
        if (_mediaPlayer == null) return;
        if (_mediaPlayer.IsPlaying)
        {
            _mediaPlayer.Pause();
            PlayPauseBtn.Content = "▶ تشغيل";
        }
        else
        {
            _mediaPlayer.Play();
            PlayPauseBtn.Content = "⏸ إيقاف";
        }
    }

    private void RewindBtn_Click(object sender, RoutedEventArgs e)
    {
        SeekRelative(-10_000);
        ResetHudAutoHide();
    }

    private void ForwardBtn_Click(object sender, RoutedEventArgs e)
    {
        SeekRelative(10_000);
        ResetHudAutoHide();
    }

    private void SeekRelative(long deltaMs)
    {
        if (_mediaPlayer == null || _isLive || _mediaPlayer.Length <= 0) return;
        long target = Math.Clamp(_mediaPlayer.Time + deltaMs, 0, _mediaPlayer.Length);
        _mediaPlayer.Time = target;
    }

    private void SeekSlider_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingSlider = true;
        _hudHideTimer.Stop();
    }

    private void SeekSlider_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        _isDraggingSlider = false;
        if (_mediaPlayer != null && _mediaPlayer.Length > 0)
        {
            _mediaPlayer.Time = (long)(SeekSlider.Value / 1000.0 * _mediaPlayer.Length);
        }
        ResetHudAutoHide();
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_mediaPlayer != null)
        {
            _mediaPlayer.Volume = (int)e.NewValue;
        }
    }

    private void AspectBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mediaPlayer == null) return;
        _aspectIndex = (_aspectIndex + 1) % _aspects.Length;
        _mediaPlayer.AspectRatio = _aspects[_aspectIndex].Ratio;
        AspectBtn.Content = _aspects[_aspectIndex].Label;
        ResetHudAutoHide();
    }

    private void SpeedBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mediaPlayer == null || _isLive) return;
        _speedIndex = (_speedIndex + 1) % _speeds.Length;
        float speed = _speeds[_speedIndex];
        _mediaPlayer.SetRate(speed);
        SpeedBtn.Content = $"{speed:0.##}x";
        ResetHudAutoHide();
    }

    private void AudioBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mediaPlayer == null) return;
        var menu = new ContextMenu();
        var tracks = _mediaPlayer.AudioTrackDescription;
        if (tracks == null || tracks.Length == 0)
        {
            menu.Items.Add(new MenuItem { Header = "لا توجد مسارات صوت إضافية", IsEnabled = false });
        }
        else
        {
            foreach (var tr in tracks)
            {
                var item = new MenuItem
                {
                    Header = tr.Name,
                    IsCheckable = true,
                    IsChecked = tr.Id == _mediaPlayer.AudioTrack
                };
                int trackId = tr.Id;
                item.Click += (_, _) => _mediaPlayer?.SetAudioTrack(trackId);
                menu.Items.Add(item);
            }
        }
        menu.PlacementTarget = AudioBtn;
        menu.IsOpen = true;
        ResetHudAutoHide();
    }

    private void SubtitleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_mediaPlayer == null) return;
        var menu = new ContextMenu();
        var tracks = _mediaPlayer.SpuDescription;
        if (tracks == null || tracks.Length == 0)
        {
            menu.Items.Add(new MenuItem { Header = "لا توجد ترجمات مدمجة", IsEnabled = false });
        }
        else
        {
            foreach (var tr in tracks)
            {
                var item = new MenuItem
                {
                    Header = tr.Name,
                    IsCheckable = true,
                    IsChecked = tr.Id == _mediaPlayer.Spu
                };
                int spuId = tr.Id;
                item.Click += (_, _) => _mediaPlayer?.SetSpu(spuId);
                menu.Items.Add(item);
            }
        }
        menu.PlacementTarget = SubtitleBtn;
        menu.IsOpen = true;
        ResetHudAutoHide();
    }

    private void FullscreenBtn_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void ToggleFullscreen()
    {
        if (!_isFullscreen)
        {
            _savedWindowStyle = WindowStyle;
            _savedWindowState = WindowState;
            _savedResizeMode = ResizeMode;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            _isFullscreen = true;
            FullscreenBtn.Content = "❐ تصغير";
        }
        else
        {
            WindowStyle = _savedWindowStyle;
            ResizeMode = _savedResizeMode;
            WindowState = _savedWindowState;
            _isFullscreen = false;
            FullscreenBtn.Content = "⛶ ملء الشاشة";
        }
        ResetHudAutoHide();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        ResetHudAutoHide();
        switch (e.Key)
        {
            case Key.Space:
                TogglePlayPause();
                e.Handled = true;
                break;
            case Key.Right:
                SeekRelative(10_000);
                e.Handled = true;
                break;
            case Key.Left:
                SeekRelative(-10_000);
                e.Handled = true;
                break;
            case Key.Up:
                VolumeSlider.Value = Math.Min(100, VolumeSlider.Value + 5);
                e.Handled = true;
                break;
            case Key.Down:
                VolumeSlider.Value = Math.Max(0, VolumeSlider.Value - 5);
                e.Handled = true;
                break;
            case Key.M:
                if (_mediaPlayer != null) _mediaPlayer.Mute = !_mediaPlayer.Mute;
                e.Handled = true;
                break;
            case Key.F:
            case Key.F11:
                ToggleFullscreen();
                e.Handled = true;
                break;
            case Key.Escape:
                if (_isFullscreen) ToggleFullscreen();
                else Close();
                e.Handled = true;
                break;
        }
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_isCleaningUp) return;
        _isCleaningUp = true;

        _uiTimer.Stop();
        _hudHideTimer.Stop();

        try
        {
            if (!_isLive && _mediaPlayer != null && _mediaPlayer.Length > 0 && _mediaPlayer.Time > 0)
            {
                int pct = (int)Math.Clamp((double)_mediaPlayer.Time / _mediaPlayer.Length * 100.0, 1, 100);
                OnProgressReported?.Invoke(_title, pct);
            }
        }
        catch { }

        var playerToDispose = _mediaPlayer;
        var mediaToDispose = _currentMedia;
        var vlcToDispose = _libVLC;

        _mediaPlayer = null;
        _currentMedia = null;
        _libVLC = null;
        VideoView.MediaPlayer = null;

        Task.Run(() =>
        {
            try { playerToDispose?.Stop(); } catch { }
            try { playerToDispose?.Dispose(); } catch { }
            try { mediaToDispose?.Dispose(); } catch { }
            try { vlcToDispose?.Dispose(); } catch { }
        });
    }
}
