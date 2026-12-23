using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Neoray.App.Motion;
using Neoray.App.ViewModels;

namespace Neoray.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    public MainViewModel ViewModel => _vm;
    private AppTab _lastTab = AppTab.Home;

    public MainWindow()
    {
        InitializeComponent();
        if (Services.Loc.IsRtl)
        {
            // The content is mirrored, the top bar is not: the logo stays on the left and Paste / Add /
            // Settings on the right, as in English, clear of Windows' own caption buttons. Only the
            // page tabs read right to left.
            RootPanel.FlowDirection = Avalonia.Media.FlowDirection.RightToLeft;
            Classes.Add("rtl");
            TopBar.FlowDirection = Avalonia.Media.FlowDirection.LeftToRight;
            // Its parent is mirrored, so the left gap is the margin's right side.
            TopBar.Margin = new Avalonia.Thickness(0, 0, 24, 0);
            NavTrack.FlowDirection = Avalonia.Media.FlowDirection.RightToLeft;
        }
        _vm = new MainViewModel(App.Engine);
        _vm.ReadClipboard = ReadClipboardAsync;
        _vm.ReadClipboardFiles = ReadClipboardFilesAsync;
        _vm.SaveLockedFile = SaveLockedFileAsync;
        _vm.SaveTextFile = SaveTextFileAsync;
        _vm.WriteClipboard = WriteClipboardAsync;
        _vm.IsWindowOnScreen = () => IsVisible && WindowState != WindowState.Minimized;
        DataContext = _vm;

        Opened += OnApplyStartupWindowState;
        ScalingChanged += (_, _) => FitToScreen(); // the display scale changed, or the window moved to another screen
        // Narrow windows: drop the wordmark and the Paste label so the top bar never overlaps.
        SizeChanged += (_, e) =>
        {
            bool compact = e.NewSize.Width < 1080;
            Wordmark.IsVisible = !compact;
            PasteLabel.IsVisible = !compact;
            EditFields.MaxHeight = Math.Clamp(e.NewSize.Height - 250, 220, 470); // Save stays on screen
        };
        Classes.Set("motion", _vm.MotionEnabled);
        _vm.PropertyChanged += OnVmPropertyChanged;
        AddHandler(KeyDownEvent, OnGlobalKeyDown, RoutingStrategies.Tunnel);

        AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        AddHandler(DragDrop.DropEvent, OnDrop);
        // As administrator, Explorer's drops only arrive the classic way (see ElevatedFileDrop).
        Action<IReadOnlyList<string>> onFiles = files => Dispatcher.UIThread.Post(async () =>
        {
            if (await _vm.ImportFilesAsync(files))
                _vm.IsAddSheetOpen = false;
        });
        Opened += async (_, _) =>
        {
            ElevatedFileDrop.TryEnable(this, onFiles);
            await Task.Delay(1500);
            ElevatedFileDrop.TryEnable(this, onFiles); // after Avalonia has finished its own setup
        };

        if (Environment.GetCommandLineArgs().Contains("--connect", StringComparer.OrdinalIgnoreCase))
        {
            Opened += async (_, _) =>
            {
                await Task.Delay(800);
                _vm.ConnectToggleCommand.Execute(null);
            };
        }
    }

    private async Task WriteClipboardAsync(string text)
    {
        var clipboard = Clipboard ?? GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
            await clipboard.SetTextAsync(text);
    }

    private async Task<string?> ReadClipboardAsync()
    {
        var clipboard = Clipboard ?? GetTopLevel(this)?.Clipboard;
        return clipboard is null ? null : await clipboard.GetTextAsync();
    }

    private async Task<IReadOnlyList<string>> ReadClipboardFilesAsync()
    {
        var clipboard = Clipboard ?? GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
            return [];
        return await clipboard.GetDataAsync(DataFormats.Files) switch
        {
            IEnumerable<IStorageItem> items => items.Select(i => i.TryGetLocalPath()).OfType<string>().ToList(),
            IEnumerable<string> paths => paths.ToList(),
            _ => [],
        };
    }

    /// <summary>Save a locked config as a .neoray file where the user picks.</summary>
    private async Task<string?> SaveLockedFileAsync(string suggestedName, byte[] bytes)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save locked config",
            SuggestedFileName = suggestedName,
            DefaultExtension = "neoray",
            ShowOverwritePrompt = true,
            FileTypeChoices =
            [
                new FilePickerFileType("Neoray locked config") { Patterns = ["*.neoray"] },
            ],
        });
        if (file is null)
            return null;
        await using (var stream = await file.OpenWriteAsync())
        {
            if (stream.CanSeek)
                stream.SetLength(0);
            await stream.WriteAsync(bytes);
        }
        return file.Name;
    }

    /// <summary>Save shared text (a JSON config) where the user picks.</summary>
    private async Task<string?> SaveTextFileAsync(string suggestedName, string text)
    {
        var extension = Path.GetExtension(suggestedName).TrimStart('.');
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = ["*." + extension] }],
        });
        if (file is null)
            return null;
        await using var stream = await file.OpenWriteAsync();
        if (stream.CanSeek)
            stream.SetLength(0);
        await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(text));
        return file.Name;
    }

    /// <summary>Choose file: .neoray, .ovpn, WireGuard .conf, or a text/JSON file of links.</summary>
    private async void OnChooseFilesClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose config files",
                AllowMultiple = true,
                FileTypeFilter =
                [
                    new FilePickerFileType("Locked configs, VPN configs and link lists") { Patterns = MainViewModel.ImportFilePatterns },
                    FilePickerFileTypes.All,
                ],
            });
            var paths = picked.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
            if (paths.Count > 0 && await _vm.ImportFilesAsync(paths))
                _vm.IsAddSheetOpen = false;
        }
        catch (Exception ex)
        {
            _vm.Toast("Couldn't open the file", ex.Message);
        }
    }

    /// <summary>
    /// Small laptops (1366x768 at 125% is only 1093x614 usable) can't fit the default size:
    /// shrink the window, and its minimum if needed, to the screen's working area and recenter.
    /// </summary>
    private void FitToScreen()
    {
        var screen = Screens.ScreenFromVisual(this) ?? Screens.Primary;
        if (screen is null)
            return;
        var scale = screen.Scaling > 0 ? screen.Scaling : 1;
        var area = screen.WorkingArea;
        double availW = area.Width / scale - 16, availH = area.Height / scale - 16;
        if (availW <= 0 || availH <= 0)
            return;

        MinWidth = Math.Min(MinWidth, availW);
        MinHeight = Math.Min(MinHeight, availH);
        if (WindowState != WindowState.Normal || (Width <= availW && Height <= availH))
            return;

        Width = Math.Min(Width, availW);
        Height = Math.Min(Height, availH);
        Position = new PixelPoint(
            area.X + (int)((area.Width - Width * scale) / 2),
            area.Y + (int)((area.Height - Height * scale) / 2));
    }

    private async void OnApplyStartupWindowState(object? sender, EventArgs e)
    {
        FitToScreen();
        try
        {
            var settings = await App.Engine.GetSettingsAsync();
            if (settings.HideOnStart)
                Hide();
            else if (settings.StartMinimal)
                WindowState = WindowState.Minimized;
        }
        catch
        {
            // Startup preference is cosmetic; never block the window on it.
        }
    }

    private void OnGlobalKeyDown(object? sender, KeyEventArgs e)
    {
        // Ctrl+V anywhere adds servers, unless the user is typing in a text field.
        if (e.Key == Key.V && e.KeyModifiers == KeyModifiers.Control && FocusManager?.GetFocusedElement() is not TextBox)
        {
            _vm.PasteClipboardCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && (_vm.IsAddSheetOpen || _vm.IsEditSheetOpen || _vm.IsGroupSheetOpen || _vm.IsShareSheetOpen || _vm.IsUpdateSheetOpen))
        {
            _vm.IsAddSheetOpen = false;
        _vm.IsLockSheetOpen = false;
            _vm.CloseSheetsCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (Matches(_vm.HotkeyShow, e))
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
            e.Handled = true;
        }
        else if (Matches(_vm.HotkeyToggleProxy, e))
        {
            _vm.SetProxyModeCommand.Execute(null);
            e.Handled = true;
        }
        else if (Matches(_vm.HotkeyToggleTun, e))
        {
            _vm.SetTunModeCommand.Execute(null);
            e.Handled = true;
        }
    }

    private static bool Matches(string? gesture, KeyEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(gesture))
            return false;
        try
        {
            var parsed = KeyGesture.Parse(gesture);
            return parsed.Key == e.Key && parsed.KeyModifiers == e.KeyModifiers;
        }
        catch
        {
            return false;
        }
    }

    private void OnScrimPressed(object? sender, PointerPressedEventArgs e)
    {
        _vm.IsAddSheetOpen = false;
        _vm.IsLockSheetOpen = false;
        _vm.CloseSheetsCommand.Execute(null);
    }

    // ── Drag and drop: text with links, or .txt / .conf / .json files ──
    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        var ok = e.Data.Contains(DataFormats.Text) || e.Data.Contains(DataFormats.Files);
        e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        if (ok && this.FindControl<Border>("DropHint") is { } hint)
            hint.IsVisible = true;
    }

    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        if (this.FindControl<Border>("DropHint") is { } hint)
            hint.IsVisible = false;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        OnDragLeave(sender, e);
        try
        {
            if (e.Data.GetFiles() is { } files && files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() is { Count: > 0 } paths)
            {
                if (await _vm.ImportFilesAsync(paths))
                    _vm.IsAddSheetOpen = false;
                return;
            }
            var text = e.Data.GetText();
            if (!string.IsNullOrWhiteSpace(text))
                await _vm.ImportFromTextAsync(text);
        }
        catch (Exception ex)
        {
            _vm.Toast("Couldn't read the dropped item", ex.Message);
        }
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.MotionEnabled))
        {
            Classes.Set("motion", _vm.MotionEnabled);
            return;
        }
        if (e.PropertyName?.EndsWith("SheetOpen", StringComparison.Ordinal) == true)
        {
            // A sheet always opens at its top, wherever it was scrolled to last time.
            foreach (var scroller in this.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("sheet"))
                         .SelectMany(b => b.GetVisualDescendants().OfType<ScrollViewer>()))
                scroller.ScrollToHome();
            return;
        }
        if (e.PropertyName == nameof(MainViewModel.SettingsCategory) && _vm.SelectedTab == AppTab.Settings)
        {
            Dispatcher.UIThread.Post(() => PlayCards(from: 1), DispatcherPriority.Loaded); // the category list itself stays put
            return;
        }
        if (e.PropertyName != nameof(MainViewModel.SelectedTab))
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (_vm.SelectedTab == _lastTab)
                return;
            _lastTab = _vm.SelectedTab;
            PlayCards();
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The cards of the page that just opened rise into place one after another, top first.</summary>
    private void PlayCards(int from = 0)
    {
        if (!_vm.MotionEnabled || this.FindControl<Panel>("ContentHost") is not { } host)
            return;

        var cards = host.GetVisualDescendants().OfType<Border>()
            .Where(b => (b.Classes.Contains("card") || b.Classes.Contains("tile") || b.Classes.Contains("subcard")) && b.IsEffectivelyVisible
                        // Only the outer ones: a tile inside a card moves with it.
                        && !b.GetVisualAncestors().TakeWhile(a => a != host).OfType<Border>().Any(p => p.Classes.Contains("card") || p.Classes.Contains("tile")))
            .Skip(from).Take(10).ToList();
        for (var i = 0; i < cards.Count; i++)
        {
            var anim = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(380),
                Delay = TimeSpan.FromMilliseconds(i * 32),
                FillMode = FillMode.Backward, // hidden while it waits its turn, untouched afterwards
                Easing = new CubicEaseOut(),
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0d), new Setter(TranslateTransform.YProperty, 16d) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d), new Setter(TranslateTransform.YProperty, 0d) } },
                },
            };
            _ = anim.RunAsync(cards[i]);
        }
    }
}
