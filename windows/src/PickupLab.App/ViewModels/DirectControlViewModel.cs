using CommunityToolkit.Mvvm.Input;
using PickupLab.Core;

namespace PickupLab.App.ViewModels;

/// The Direct Control page (DirectControlView.swift). The measurement itself is `AppViewModel.Direct`.
public sealed partial class DirectControlViewModel : PageViewModel
{
    public DirectRunner Direct => App.Direct;

    public DirectControlViewModel(AppViewModel app) : base(app, AppSection.DirectControl)
    {
        app.Direct.PropertyChanged += (_, _) => OnPropertyChanged(string.Empty);
        app.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AppViewModel.DeviceAddressText)) OnPropertyChanged(string.Empty); };
    }

    public override void OnShown() => OnPropertyChanged(string.Empty);
    public override void OnLibraryChanged() => OnPropertyChanged(string.Empty);

    public string Address => App.DeviceConfigured ? App.Config.DeviceBaseDescription : "No address set";
    public bool CanEdit => !Direct.Active;
    public bool CanCheck => !Direct.Working && App.DeviceConfigured;
    public bool IsPickup { get => Direct.Mode == DirectMode.Pickup; set { if (value) Direct.Mode = DirectMode.Pickup; } }
    public bool IsGuitar { get => Direct.Mode == DirectMode.Guitar; set { if (value) Direct.Mode = DirectMode.Guitar; } }
    public string Name { get => Direct.Name; set => Direct.Name = value; }
    public string NameNote => DirectControlClient.NameRule + " It's the same on the Tonefinder and in your library.";
    public bool NameBad => !Direct.NameOk;
    public bool ShowWarning => !Direct.Working && Direct.IsError;
    public bool ShowReady => !Direct.Working && !Direct.IsError && Direct.Ready;
    public string? ResultLabel => App.Library.View(Direct.Result ?? "") is { } v ? "Open " + v.Name : null;

    [RelayCommand] Task Check() => Direct.Check();
    [RelayCommand] void StopWaiting() => Direct.StopWaiting();
    [RelayCommand] void OpenResult() => App.OpenPickup(Direct.Result);

    [RelayCommand]
    async Task Start()
    {
        if (!Direct.CanStart) return;
        var what = Direct.Mode == DirectMode.Pickup ? "pickup" : "guitar";
        if (App.Dialogs.Confirm($"Start measuring {Direct.Name}?",
                $"The {what} should be connected and the exciter in place. Only the Tonefinder's touchscreen can stop it."))
            await Direct.Start();
    }
}
