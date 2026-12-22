using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace ServTV;

public partial class MainWindow : Window
{
    private const string AppUrl = "https://krkrkrkr7249-glitch.github.io/My-movies-api/";
    private PlayerWindow? _activePlayer;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private const string NativeBridgeJs = @"
(function() {
  function attachWindowsBridge() {
    if (window.startFullscreenPlayer && window.startFullscreenPlayer._servWinBridge) return;
    const origStart = window.startFullscreenPlayer;
    const nativeStart = function(rawItem) {
      try {
        const item = (typeof hydrateItem === 'function') ? hydrateItem(rawItem) : rawItem;
        if (typeof addToHistory === 'function') addToHistory(item);
        const url = item?.raw_url || item?.stream_url || item?.alt_url || '';
        if (!url) {
          if (typeof showToast === 'function') showToast('رابط البث غير متوفر');
          return;
        }
        window.chrome.webview.postMessage({
          type: 'play',
          title: item?.title || 'ServTV',
          url: url,
          altUrl: item?.alt_url || item?.hls_url || '',
          isLive: item?.type === 'بث مباشر'
        });
      } catch (e) {
        if (typeof origStart === 'function') origStart(rawItem);
      }
    };
    nativeStart._servWinBridge = true;
    window.startFullscreenPlayer = nativeStart;
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', attachWindowsBridge);
  } else {
    attachWindowsBridge();
  }
  setTimeout(attachWindowsBridge, 1000);
  setTimeout(attachWindowsBridge, 2500);
})();
";

    public MainWindow()
    {
        InitializeComponent();
        WebView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 2, 6, 4);
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int darkMode = 1;
            DwmSetWindowAttribute(hwnd, 20, ref darkMode, sizeof(int));
        }
        catch { }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            string userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ServTV",
                "WebView2Data"
            );
            Directory.CreateDirectory(userDataFolder);

            var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            await WebView.EnsureCoreWebView2Async(env);

            WebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            WebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            WebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
            WebView.CoreWebView2.Settings.IsSwipeNavigationEnabled = true;

            await WebView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(NativeBridgeJs);

            WebView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
            WebView.CoreWebView2.NavigationCompleted += (_, _) =>
            {
                SplashOverlay.Visibility = Visibility.Collapsed;
            };
            WebView.CoreWebView2.NewWindowRequested += OnNewWindowRequested;

            WebView.CoreWebView2.Navigate(AppUrl);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "تعذر تشغيل واجهة التطبيق (WebView2).\nتأكد من تحديث Microsoft Edge WebView2 Runtime.\n\n" + ex.Message,
                "ServTV",
                MessageBoxButton.OK,
                MessageBoxImage.Error
            );
        }
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        try
        {
            if (!string.IsNullOrWhiteSpace(e.Uri) &&
                (e.Uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 e.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            {
                Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true });
            }
        }
        catch { }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;

            string title = root.TryGetProperty("title", out var tEl) ? (tEl.GetString() ?? "ServTV") : "ServTV";
            string url = root.TryGetProperty("url", out var uEl) ? (uEl.GetString() ?? "") : "";
            string altUrl = root.TryGetProperty("altUrl", out var aEl) ? (aEl.GetString() ?? "") : "";
            bool isLive = root.TryGetProperty("isLive", out var lEl) && lEl.ValueKind == JsonValueKind.True;

            if (string.IsNullOrWhiteSpace(url)) return;

            Dispatcher.Invoke(() => OpenNativePlayer(title, url, altUrl, isLive));
        }
        catch { }
    }

    private void OpenNativePlayer(string title, string url, string altUrl, bool isLive)
    {
        if (_activePlayer != null)
        {
            try { _activePlayer.Close(); } catch { }
            _activePlayer = null;
        }

        var player = new PlayerWindow(title, url, altUrl, isLive);
        player.Owner = this;
        player.OnProgressReported += (itemTitle, percent) =>
        {
            Dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    if (WebView.CoreWebView2 == null) return;
                    string safeTitle = JsonSerializer.Serialize(itemTitle);
                    string js = $"if (typeof setServEpisodeProgress === 'function') {{ setServEpisodeProgress({safeTitle}, {percent}); }} if (typeof renderHome === 'function') {{ renderHome(); }}";
                    await WebView.CoreWebView2.ExecuteScriptAsync(js);
                }
                catch { }
            });
        };
        player.Closed += (_, _) => _activePlayer = null;

        _activePlayer = player;
        player.Show();
    }
}
