using System.Numerics;
using Hadar.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Hadar.App;

public sealed partial class MainWindow : Window, IShellHost
{
    private readonly FixEngine _engine = new(FixEngine.DefaultDataDirectory);
    private readonly List<Tile> _tiles = [];
    private readonly List<FixRow> _rows = [];
    private readonly Dictionary<string, List<Fix>> _fixes = [];
    private readonly HashSet<string> _activeTrials = [];
    private Tile? _current;
    private bool _busy;
    private int _refresh;
    /// <summary>What was last read from the computer. Reading can take seconds, so it never happens on the window's thread.</summary>
    private Dictionary<string, FixState> _states = [];

    public MainWindow()
    {
        InitializeComponent();
        Shell.Attach(this, this, Say("footer.version", ("version", AppIdentity.DisplayVersion)));
        Shell.Loaded += OnLoaded;
        Shell.KeyDown += (_, args) =>
        {
            if (args.Key != global::Windows.System.VirtualKey.Escape || _current is null || _busy) return;
            args.Handled = true;
            ShowHome();
        };
        // Coming back to the window: the program may have changed its settings meanwhile.
        Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated) RefreshStates();
        };
        BuildHome();
        // Opening a program directly (used for checking the screens): --app=vlc
        var direct = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--app="))?[6..];
        if (_tiles.FirstOrDefault(t => t.App.Id == direct) is { } tile) OpenApp(tile, animate: false);
    }

    private async void OnLoaded(object sender, RoutedEventArgs args)
    {
        Shell.Loaded -= OnLoaded;
        if (PortableRoot is not null && await _replacement.OpenedAsync(Environment.GetCommandLineArgs(), PortableRoot, default)) Shell.ShowProblem(Say("kit.update.notCompleted"));
        await Shell.CheckUpdateAsync();
    }

    // ---- Home: one block per program ----

    private void BuildHome()
    {
        _tiles.Clear();
        _fixes.Clear();
        var hidden = new List<Fix>();
        foreach (var fix in FixCatalog.LoadEmbedded())
        {
            if (fix.Testers && !_settings.Beta && !_activeTrials.Contains(fix.Id)) { hidden.Add(fix); continue; }
            if (!_fixes.TryGetValue(fix.App, out var list)) _fixes[fix.App] = list = [];
            list.Add(fix);
        }

        // For checking the screens: --missing=vlc,other pretends those programs are not installed.
        var missing = (Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--missing="))?[10..] ?? "").Split(',');
        // Programs that are not installed stay visible, but cannot be opened. Installed ones come first.
        var apps = FixCatalog.LoadApps().Where(a => _fixes.ContainsKey(a.Id))
            .Select(a => (App: a, Installed: !missing.Contains(a.Id) && _engine.IsInstalled(a)))
            .OrderByDescending(a => a.Installed);
        foreach (var (app, installed) in apps) _tiles.Add(CreateTile(app, installed, installed ? _engine.FindExecutable(app) : null));

        Tiles.ItemsSource = _tiles.Select(t => t.Button).ToList();
        EmptyText.Visibility = _tiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshStates();
        _ = FindMoreAsync(missing);
        _ = FindActiveTrialsAsync(hidden);
    }

    /// <summary>A fix for testers that is already on stays visible after leaving the trial versions, so it can be turned off.</summary>
    private async Task FindActiveTrialsAsync(List<Fix> hidden)
    {
        if (hidden.Count == 0) return;
        var active = await Task.Run(() => hidden.Where(f => ReadState(f) == FixState.On).Select(f => f.Id).ToList());
        // Only on the home screen: a page that is already open is not replaced under the user's hand.
        if (active.Count == 0 || _busy || _current is not null) return;
        _activeTrials.UnionWith(active);
        BuildHome();
    }

    private Tile CreateTile(AppInfo app, bool installed, string? executable)
    {
        var tile = new Tile(app, installed);
        if (!installed) return tile;
        tile.Button.Click += (_, _) => OpenApp(tile);
        _ = LoadIconAsync(tile, executable);
        return tile;
    }

    /// <summary>Looks again, by shortcuts, for programs that were not in their usual folder. Slow, so the window is already open.</summary>
    private async Task FindMoreAsync(string[] missing)
    {
        foreach (var old in _tiles.Where(t => !t.Installed && !missing.Contains(t.App.Id)).ToList())
        {
            string? path;
            try { path = await Task.Run(() => _engine.FindByShortcut(old.App)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (path is null || !_tiles.Contains(old)) continue; // The home screen may have been rebuilt meanwhile.
            _tiles[_tiles.IndexOf(old)] = CreateTile(old.App, true, path);
            Tiles.ItemsSource = _tiles.Select(t => t.Button).ToList();
            RefreshStates();
        }
    }

    private async Task LoadIconAsync(Tile tile, string? path)
    {
        // The icon is read from the program installed on this computer; nothing of it ships with Hadar.
        if (path is null) return;
        try
        {
            var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            using var thumbnail = await file.GetThumbnailAsync(global::Windows.Storage.FileProperties.ThumbnailMode.SingleItem, 96);
            if (thumbnail is null) return;
            var image = new BitmapImage();
            await image.SetSourceAsync(thumbnail);
            tile.SetIcon(image);
            if (_current == tile) ShowHeaderIcon(tile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            // Without an icon the block simply keeps its plain symbol.
        }
    }

    private void ShowHome()
    {
        _current = null;
        _rows.Clear();
        Rows.Children.Clear();
        Shell.Problem.IsOpen = false;
        BackButton.Visibility = Visibility.Collapsed;
        HeaderIcon.Visibility = Visibility.Collapsed;
        Shell.Title = Say("app.name");
        Shell.Subtitle = Say("app.about");
        AppPanel.Visibility = Visibility.Collapsed;
        HomePanel.Visibility = Visibility.Visible;
        RefreshStates();
        Appear(HomePanel);
        Shell.FocusView();
    }

    // ---- A program: its fixes ----

    private void OpenApp(Tile tile, bool animate = true)
    {
        _current = tile;
        Shell.Problem.IsOpen = false;
        BackButton.Visibility = Visibility.Visible;
        Shell.Title = tile.App.Name;
        Shell.Subtitle = tile.App.Description;
        ShowHeaderIcon(tile);

        Rows.Children.Clear();
        _rows.Clear();
        foreach (var fix in _fixes[tile.App.Id])
        {
            if (Rows.Children.Count > 0) Rows.Children.Add(new MenuFlyoutSeparator());
            var row = new FixRow(fix);
            row.Toggle.IsOn = _states.GetValueOrDefault(fix.Id) == FixState.On;
            row.Toggle.IsEnabled = _states.ContainsKey(fix.Id);
            row.Toggle.Toggled += async (_, _) =>
            {
                if (row.Suppress) return;
                await ChangeAsync(row, row.Toggle.IsOn);
            };
            _rows.Add(row);
            Rows.Children.Add(row.Layout);
        }

        HomePanel.Visibility = Visibility.Collapsed;
        AppPanel.Visibility = Visibility.Visible;
        if (animate) Appear(AppPanel);
        Shell.FocusView();
    }

    private void ShowHeaderIcon(Tile tile)
    {
        HeaderIcon.Source = tile.Icon;
        HeaderIcon.Visibility = tile.Icon is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task ChangeAsync(FixRow row, bool turnOn)
    {
        if (_busy) { await RevertAsync(row); return; }
        _busy = true;
        _refresh++; // Drops a reading that started before this change.
        row.Busy = true;
        Shell.Problem.IsOpen = false;
        var fix = row.Fix;
        var name = _current?.App.Name ?? fix.App;
        try
        {
            if (_engine.RunningApps(fix).Count > 0)
            {
                if (!await Shell.ConfirmAsync(Say("running", ("name", name)), Say("running.detail", ("name", name)), Say("running.close")))
                {
                    await RevertAsync(row);
                    return;
                }
                if (!await AppCloser.CloseAsync(fix.CloseApps, TimeSpan.FromSeconds(8)))
                {
                    Shell.ShowProblem(Say("problem.close", ("name", name)));
                    await RevertAsync(row);
                    return;
                }
            }
            if (!Environment.IsPrivilegedProcess && await Task.Run(() => _engine.NeedsAdministrator(fix, turnOn)))
            {
                var allowed = await Administrator.StartAsync(fix, turnOn);
                if (allowed is null) { await RevertAsync(row); return; } // The user said no to Windows.
                if (allowed is false)
                {
                    Shell.ShowProblem(Say("problem.shortcut", ("name", name)));
                    await RevertAsync(row);
                    return;
                }
            }
            await Task.Run(() => { if (turnOn) _engine.Apply(fix); else _engine.Undo(fix); });
            Log.Write($"{fix.Id}: {(turnOn ? "הופעל" : "כובה")}");
            await RevertAsync(row); // Shows what is really in the file now.
        }
        catch (AppRunningException)
        {
            Shell.ShowProblem(Say("problem.reopened", ("name", name)));
            await RevertAsync(row);
        }
        catch (NoShortcutException)
        {
            Shell.ShowProblem(Say("problem.noShortcut", ("name", name)));
            await RevertAsync(row);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write($"{fix.Id}: השינוי נכשל", ex);
            Shell.ShowProblem(Say("problem.save", ("reason", ex.Message)));
            await RevertAsync(row);
        }
        finally
        {
            row.Busy = false;
            _busy = false;
        }
    }

    /// <summary>Sets the switch to what the settings file says, without triggering a change.</summary>
    private async Task RevertAsync(FixRow row)
    {
        var state = await Task.Run(() => ReadState(row.Fix));
        _states[row.Fix.Id] = state;
        row.Show(state == FixState.On);
    }

    private FixState ReadState(Fix fix)
    {
        try { return _engine.GetState(fix); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return FixState.Off; }
    }

    private async void RefreshStates()
    {
        if (_busy) return;
        var turn = ++_refresh;
        var fixes = _tiles.Where(t => t.Installed).SelectMany(t => _fixes[t.App.Id]).ToList();
        var states = await Task.Run(() => fixes.ToDictionary(f => f.Id, ReadState));
        // A change by the user, or a newer refresh, knows better than this one.
        if (_busy || turn != _refresh) return;
        _states = states;
        foreach (var row in _rows)
        {
            row.Show(states.GetValueOrDefault(row.Fix.Id) == FixState.On);
            row.Toggle.IsEnabled = true;
        }
        ShowCounts();
    }

    private void ShowCounts()
    {
        foreach (var tile in _tiles.Where(t => t.Installed))
        {
            var fixes = _fixes[tile.App.Id];
            var on = fixes.Count(f => _states.GetValueOrDefault(f.Id) == FixState.On);
            tile.Caption.Text = Say("tile.active", ("on", on), ("all", fixes.Count));
        }
    }

    // ---- Shared ----

    private static void Appear(UIElement element)
    {
        // A short rise and fade-in. The transitions are off while the starting position is set.
        element.OpacityTransition = null;
        element.TranslationTransition = null;
        element.Opacity = 0;
        element.Translation = new Vector3(0, 14, 0);
        element.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            element.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(220) };
            element.TranslationTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(220) };
            element.Opacity = 1;
            element.Translation = Vector3.Zero;
        });
    }

    private void Back_Click(object sender, RoutedEventArgs args) { if (!_busy) ShowHome(); }

    /// <summary>A block on the home screen: the program's icon, its name, and how many of its fixes are on.</summary>
    private sealed class Tile
    {
        public AppInfo App { get; }
        public Button Button { get; }
        public TextBlock Caption { get; }
        public ImageSource? Icon { get; private set; }
        private readonly Image _picture;
        private readonly FontIcon _fallback;

        public bool Installed { get; }

        public Tile(AppInfo app, bool installed)
        {
            App = app;
            Installed = installed;
            _picture = new Image { Width = 56, Height = 56, Visibility = Visibility.Collapsed };
            _fallback = new FontIcon { Glyph = "\uECAA", FontSize = 40, Width = 56, Height = 56 };
            var icon = new Grid { Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Center };
            icon.Children.Add(_fallback);
            icon.Children.Add(_picture);
            Caption = new TextBlock
            {
                Style = (Style)Application.Current.Resources["SecondaryCaptionStyle"],
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var content = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(icon);
            content.Children.Add(new TextBlock { Text = app.Name, Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"], HorizontalAlignment = HorizontalAlignment.Center });
            content.Children.Add(Caption);
            Button = new Button { Width = 190, Height = 150, Padding = new Thickness(12), CornerRadius = new CornerRadius(8), Content = content };
            AutomationProperties.SetName(Button, app.Name);
            if (installed) return;
            Caption.Text = Say("tile.missing");
            Button.IsEnabled = false;
        }

        public void SetIcon(ImageSource source)
        {
            Icon = source;
            _picture.Source = source;
            _picture.Visibility = Visibility.Visible;
            _fallback.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>One row of the card: title and description on the right, the switch (or a ring while working) on the left.</summary>
    private sealed class FixRow
    {
        public Fix Fix { get; }
        public Grid Layout { get; }
        public ToggleSwitch Toggle { get; }
        public bool Suppress { get; private set; }
        private readonly ProgressRing _ring;

        public FixRow(Fix fix)
        {
            Fix = fix;
            Toggle = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetName(Toggle, fix.Title);
            _ring = new ProgressRing { Width = 20, Height = 20, MinWidth = 20, MinHeight = 20, IsActive = false, Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center };

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = fix.Title, Style = (Style)Application.Current.Resources["RowTitleStyle"] });
            text.Children.Add(new TextBlock
            {
                Text = fix.Description,
                TextReadingOrder = TextReadingOrder.UseFlowDirection, // A text that opens with "VLC" still reads from the right.
                Style = (Style)Application.Current.Resources["SecondaryCaptionStyle"],
                TextWrapping = TextWrapping.Wrap
            });
            if (fix.Warning.Length > 0) text.Children.Add(new TextBlock
            {
                Text = fix.Warning,
                TextReadingOrder = TextReadingOrder.UseFlowDirection,
                Style = (Style)Application.Current.Resources["CautionCaptionStyle"],
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            });

            var control = new Grid { MinWidth = 96, VerticalAlignment = VerticalAlignment.Center };
            control.Children.Add(Toggle);
            control.Children.Add(_ring);

            Layout = new Grid { ColumnSpacing = 16 };
            Layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Layout.Children.Add(text);
            Grid.SetColumn(control, 1);
            Layout.Children.Add(control);
        }

        public bool Busy
        {
            set
            {
                _ring.IsActive = value;
                _ring.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                Toggle.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        public void Show(bool on)
        {
            if (Toggle.IsOn == on) return;
            Suppress = true;
            try { Toggle.IsOn = on; }
            finally { Suppress = false; }
        }
    }
}
