using CommunityToolkit.Mvvm.ComponentModel;

namespace PickupLab.App.ViewModels;

/// Base for every page shown in the main window's content area.
///
/// To add a section page (Wave 2):
///  1. Subclass PageViewModel (e.g. `CompareViewModel`), read data from `App.Library` / `App.Config`, and
///     override `OnLibraryChanged` to rebuild when the library reloads.
///  2. Add a UserControl in Views/ (e.g. `CompareView.xaml`) whose DataContext is that view model.
///  3. Register the pair in MainWindow.xaml's `ContentControl.Resources` as a
///     `<DataTemplate DataType="{x:Type vm:CompareViewModel}"><views:CompareView /></DataTemplate>`.
///  4. Return it from `AppViewModel.CreatePage` for its AppSection (replacing the PlaceholderViewModel).
public abstract partial class PageViewModel(AppViewModel app, AppSection section) : ObservableObject
{
    public AppViewModel App { get; } = app;
    public AppSection Section { get; } = section;
    public virtual string Title => Section.Title();

    /// Called after every reload of the data folder (sync, edits, settings change).
    public virtual void OnLibraryChanged() { }

    /// Called when the page becomes the visible one.
    public virtual void OnShown() { }
}

/// Stand-in for sections not built yet on Windows.
public sealed class PlaceholderViewModel(AppViewModel app, AppSection section) : PageViewModel(app, section)
{
    public string Message => "Coming soon. This part of Pickup Lab is not in the Windows version yet; it is in the Mac version.";
}
