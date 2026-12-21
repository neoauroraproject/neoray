using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Neoray.App.ViewModels;

namespace Neoray.App.Views.Pages;

public partial class HomePage : UserControl
{
    // Page widths (not window widths) where the layout changes.
    private const double FourAcrossFrom = 1000;
    private const double WideConnectFrom = 1200;
    private const double OneRowProfilesFrom = 640;

    private bool? _fourAcross;

    public HomePage()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ApplyLayout(e.NewSize.Width);
        // The tiles live in a scroller, which would measure them with endless height. Give the grid
        // an exact height instead: the visible height, or the least the tiles need if that's more
        // (only then does the page scroll).
        RightScroll.SizeChanged += (_, _) => FitRightColumn();
        RightGrid.LayoutUpdated += (_, _) => FitRightColumn();
    }

    private void FitRightColumn()
    {
        double visible = RightScroll.Bounds.Height;
        if (visible <= 0)
            return;
        var rows = RightGrid.RowDefinitions;
        double needed = rows[0].MinHeight + Stats.Height + 12
                        + (AdCard.IsVisible ? AdCard.DesiredSize.Height : 0)
                        + ProfileCard.DesiredSize.Height;
        double height = Math.Max(visible, needed);
        if (double.IsNaN(RightGrid.Height) || Math.Abs(RightGrid.Height - height) > 0.5)
            RightGrid.Height = height;
    }

    private void ApplyLayout(double width)
    {
        if (width <= 0)
            return;

        double connect = width >= WideConnectFrom ? 400 : width >= FourAcrossFrom ? 360 : 330;
        Root.ColumnDefinitions[0].Width = new GridLength(connect);

        bool four = width >= FourAcrossFrom;
        if (_fourAcross != four)
        {
            _fourAcross = four;
            Stats.ColumnDefinitions.Clear();
            Stats.RowDefinitions.Clear();
            if (four)
            {
                Stats.ColumnDefinitions.AddRange(Cols("*,12,*,12,*,12,*"));
                Stats.RowDefinitions.Add(new RowDefinition(GridLength.Star));
                Place(PingTile, 0, 0); Place(ShieldTile, 0, 2); Place(UsageTile, 0, 4); Place(KillTile, 0, 6);
            }
            else
            {
                Stats.ColumnDefinitions.AddRange(Cols("*,12,*"));
                Stats.RowDefinitions.AddRange(new RowDefinitions("*,12,*"));
                Place(PingTile, 0, 0); Place(ShieldTile, 0, 2); Place(UsageTile, 2, 0); Place(KillTile, 2, 2);
            }
        }

        SizeTiles(width - connect - 16);

        // Profile chips: icon-only when the right column is narrow, so the card stays one line.
        ProfileChips.Classes.Set("icons", width - connect - 16 < OneRowProfilesFrom);
    }

    /// <summary>
    /// Tiles keep a calm shape: about 4:3 (never taller than wide), whatever the window height.
    /// Spare height goes to the speed card above them, whose chart grows into it.
    /// </summary>
    private void SizeTiles(double rightWidth)
    {
        if (rightWidth <= 0 || _fourAcross is not bool four)
            return;
        int across = four ? 4 : 2;
        double tileWidth = (rightWidth - 12 * (across - 1)) / across;
        double tile = Math.Clamp(tileWidth * 0.72, 118, 170);
        double height = four ? tile : 2 * tile + 12;
        if (double.IsNaN(Stats.Height) || Math.Abs(Stats.Height - height) > 0.5)
            Stats.Height = height;
    }

    private static ColumnDefinitions Cols(string s) => new(s);

    private static void Place(Control c, int row, int col)
    {
        Grid.SetRow(c, row);
        Grid.SetColumn(c, col);
    }

    /// <summary>
    /// A profile or location was picked: close the menu (Flyouts don't on their own). Deferred: Click
    /// fires before the button's Command runs, and closing detaches the button, which empties its
    /// $parent-based Command binding.
    /// </summary>
    private void OnMenuItemClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() => LocationButton.Flyout?.Hide());

    private void OnRowContext(object? sender, ContextRequestedEventArgs e) => RowMenu.OnServerContext(sender, e);

    private void OnSectionContext(object? sender, ContextRequestedEventArgs e) => RowMenu.OnSubscriptionContext(sender, e);

    // Double-click a server to edit it (same as the Servers page).
    private void OnRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: ProfileRow row } && DataContext is MainViewModel vm)
            vm.EditProfileCommand.Execute(row.Id);
    }
}
