using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PickupLab.App.ViewModels;

namespace PickupLab.App.Views;

public partial class BatchRunView : UserControl
{
    Window? _window;

    public BatchRunView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            if (_window is not null) _window.PreviewKeyDown += OnKey;
        };
        Unloaded += (_, _) => { if (_window is not null) _window.PreviewKeyDown -= OnKey; };
    }

    /// The space bar does what the big button does, wherever the focus is, except on another button reached with Tab.
    /// Holding it down counts once: it mustn't run on past a result.
    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || Keyboard.Modifiers != ModifierKeys.None || DataContext is not BatchRunViewModel vm) return;
        if (Keyboard.FocusedElement is TextBoxBase || (Keyboard.FocusedElement is ButtonBase b && b != Primary)) return;
        e.Handled = true;
        if (!e.IsRepeat && vm.CanAct) vm.PrimaryCommand.Execute(null);
    }
}
