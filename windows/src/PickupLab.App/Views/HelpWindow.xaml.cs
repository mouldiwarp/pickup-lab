using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using PickupLab.App.Services;

namespace PickupLab.App.Views;

/// One reusable window showing the bundled help pages in WebView2 (Mac: HelpWindow.swift, a WKWebView).
/// Help-internal links open in place; web and mail links open in the default browser or mail app.
/// Without the WebView2 runtime, help opens online on GitHub instead.
public partial class HelpWindow : Window
{
    const string FocusSearchScript =
        "(function(){var s=document.getElementById('help-search');if(s){s.focus();s.select();}})();";

    static HelpWindow? _current;
    static bool _runtimeMissingExplained;

    readonly string _folder;
    readonly UiState _ui;
    readonly Action<string> _toast;
    bool _ready;
    string? _pendingUrl;
    bool _focusSearchPending;

    HelpWindow(string folder, UiState ui, Action<string> toast)
    {
        InitializeComponent();
        _folder = Path.GetFullPath(folder);
        _ui = ui;
        _toast = toast;
        RestorePosition();
        Loaded += async (_, _) => await InitAsync();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// Opens a topic ("user-guide.html#tone-map") and brings the window to the front. focusSearch opens the
    /// contents (or keeps the page showing) and puts the cursor in the search box.
    public static void Open(string topic, bool focusSearch, UiState ui, Action<string> toast)
    {
        if (HelpLinks.Folder is not { } folder || !RuntimeAvailable())
        {
            OpenOnline(focusSearch ? HelpTopics.Contents : topic, toast, runtimeMissing: HelpLinks.Folder is not null);
            return;
        }
        if (_current is null)
        {
            _current = new HelpWindow(folder, ui, toast);
            _current.Closed += (_, _) => _current = null;
            _current.Show();
        }
        var w = _current;
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        if (focusSearch) w.FocusSearch();
        else w.Navigate(topic);
    }

    static bool RuntimeAvailable()
    {
        try { return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); }
        catch (WebView2RuntimeNotFoundException) { return false; }
        catch (Exception) { return true; } // let InitAsync find out
    }

    static void OpenOnline(string topic, Action<string> toast, bool runtimeMissing)
    {
        Shell.Open(HelpLinks.Online(topic));
        if (runtimeMissing && !_runtimeMissingExplained)
        {
            _runtimeMissingExplained = true;
            toast("Help opened online. Install the Microsoft Edge WebView2 Runtime to read it inside Pickup Lab.");
        }
    }

    // MARK: WebView2

    async Task InitAsync()
    {
        try
        {
            var dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PickupLab", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, dataDir);
            await Web.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            var topic = _pendingUrl is { } u ? TopicFor(u) : HelpTopics.Contents;
            Close();
            OpenOnline(topic, _toast, runtimeMissing: true);
            return;
        }
        var core = Web.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = true;
        core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark; // the app is dark
        core.NavigationStarting += OnNavigationStarting;
        core.NewWindowRequested += OnNewWindowRequested;
        core.HistoryChanged += (_, _) => UpdateNavigation();
        core.DocumentTitleChanged += (_, _) =>
            Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? "Pickup Lab Help" : core.DocumentTitle;
        core.NavigationCompleted += (_, _) => RunPendingFocus();
        _ready = true;
        Navigate(_pendingUrl ?? UrlFor(HelpTopics.Contents));
    }

    string UrlFor(string topic)
    {
        var hash = topic.IndexOf('#');
        var page = hash < 0 ? topic : topic[..hash];
        var anchor = hash < 0 ? "" : topic[hash..];
        return new Uri(Path.Combine(_folder, page)).AbsoluteUri + anchor;
    }

    /// Back from a help file URL to its topic, for the online fallback.
    string TopicFor(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.IsFile
            ? Path.GetRelativePath(_folder, u.LocalPath).Replace('\\', '/') + u.Fragment
            : HelpTopics.Contents;

    void Navigate(string topicOrUrl)
    {
        var url = topicOrUrl.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? topicOrUrl : UrlFor(topicOrUrl);
        if (!_ready) { _pendingUrl = url; return; }
        Web.CoreWebView2.Navigate(url);
    }

    void FocusSearch()
    {
        if (!_ready)
        {
            _focusSearchPending = true;
            _pendingUrl ??= UrlFor(HelpTopics.Contents);
            return;
        }
        // Search works from any help page, so keep the one showing.
        _focusSearchPending = true;
        RunPendingFocus();
    }

    async void RunPendingFocus()
    {
        if (!_focusSearchPending || !_ready) return;
        _focusSearchPending = false;
        Web.Focus();
        try { await Web.CoreWebView2.ExecuteScriptAsync(FocusSearchScript); }
        catch (Exception) { /* the page went away; nothing to focus */ }
    }

    bool IsHelpPage(string url)
    {
        if (url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return true;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !u.IsFile) return false;
        var path = Path.GetFullPath(u.LocalPath);
        return path.StartsWith(_folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// Web, mail and anything else outside the help folder: the default app, never inside the help window.
    void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (IsHelpPage(e.Uri)) return;
        e.Cancel = true;
        Shell.Open(e.Uri);
    }

    /// target="_blank" links and window.open.
    void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (IsHelpPage(e.Uri)) Web.CoreWebView2.Navigate(e.Uri);
        else Shell.Open(e.Uri);
    }

    void UpdateNavigation()
    {
        BackButton.IsEnabled = _ready && Web.CoreWebView2.CanGoBack;
        ForwardButton.IsEnabled = _ready && Web.CoreWebView2.CanGoForward;
    }

    // MARK: Toolbar and keys

    void Back_Click(object sender, RoutedEventArgs e) { if (_ready && Web.CoreWebView2.CanGoBack) Web.CoreWebView2.GoBack(); }
    void Forward_Click(object sender, RoutedEventArgs e) { if (_ready && Web.CoreWebView2.CanGoForward) Web.CoreWebView2.GoForward(); }
    void Home_Click(object sender, RoutedEventArgs e) => Navigate(HelpTopics.Contents);

    /// The page showing now, in the default web browser.
    void OpenInBrowser_Click(object sender, RoutedEventArgs e)
    {
        var url = _ready ? Web.CoreWebView2.Source : null;
        Shell.Open(string.IsNullOrEmpty(url) || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ? UrlFor(HelpTopics.Contents) : url);
    }

    /// Alt+Left / Alt+Right when the toolbar has focus (inside the page, WebView2 handles them itself).
    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Alt || e.Key != Key.System) return;
        if (e.SystemKey == Key.Left) { Back_Click(this, e); e.Handled = true; }
        else if (e.SystemKey == Key.Right) { Forward_Click(this, e); e.Handled = true; }
    }

    // MARK: Position

    void RestorePosition()
    {
        if (_ui.HelpWindow is not { Width: >= 200, Height: >= 150 } b) return;
        // Only if it's still on a screen (a monitor may have gone).
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!screen.IntersectsWith(new Rect(b.Left, b.Top, b.Width, 40))) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = b.Left;
        Top = b.Top;
        Width = b.Width;
        Height = b.Height;
        if (b.Maximized) WindowState = WindowState.Maximized;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (!r.IsEmpty && r.Width > 0)
        {
            _ui.HelpWindow = new WindowBounds
            {
                Left = r.Left, Top = r.Top, Width = r.Width, Height = r.Height,
                Maximized = WindowState == WindowState.Maximized,
            };
            _ui.Save();
        }
        base.OnClosing(e);
    }
}
