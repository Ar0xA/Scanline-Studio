using Avalonia.Controls;
using ScanlineStudio.UI.ViewModels;

namespace ScanlineStudio.UI.Views;

public partial class OptionsWindowView : Window
{
    public OptionsWindowView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is OptionsWindowViewModel vm)
            {
                vm.RequestClose += Close;
                // See OptionsWindowViewModel.RestartRequiredWarningRequested's own doc comment --
                // Save awaits this before actually closing, so the acknowledgement is seen first.
                vm.RestartRequiredWarningRequested += async () =>
                {
                    var dialogVm = new RestartRequiredDialogViewModel();
                    var dialog = new RestartRequiredDialogView { DataContext = dialogVm };
                    if (vm.IsKeyingTestActive) vm.StopKeyingTestCommand.Execute(null);
                    await dialog.ShowDialog(this);
                };
                // See OptionsWindowViewModel.SampleRateChangeDeferredWarningRequested's own doc
                // comment -- same await-before-close shape as RestartRequiredWarningRequested above.
                vm.SampleRateChangeDeferredWarningRequested += () => ShowAudioWarningAsync(
                    vm.SampleRateWarningTitle, vm.SampleRateWarningMessage);
                vm.InputWarningRequested += message => ShowAudioWarningAsync(vm.InputWarningTitle, message);
                async Task ShowAudioWarningAsync(string title, string message)
                {
                    if (!IsVisible) return;
                    var dialogVm = new SampleRateChangeDeferredDialogViewModel(title, message);
                    var dialog = new SampleRateChangeDeferredDialogView { DataContext = dialogVm };
                    if (vm.IsKeyingTestActive) vm.StopKeyingTestCommand.Execute(null);
                    await dialog.ShowDialog(this);
                }
                // See OptionsWindowViewModel.HamlibLibraryReloadFailedWarningRequested's own doc
                // comment -- same await-before-close shape as the two dialogs above, but this one's
                // message carries a real per-attempt failure detail (HamlibLibraryReloadFailedMessage),
                // not a static locale string.
                vm.HamlibLibraryReloadFailedWarningRequested += async () =>
                {
                    var dialogVm = new HamlibLibraryReloadFailedDialogViewModel(vm.HamlibLibraryReloadFailedMessage ?? string.Empty);
                    var dialog = new HamlibLibraryReloadFailedDialogView { DataContext = dialogVm };
                    if (vm.IsKeyingTestActive) vm.StopKeyingTestCommand.Execute(null);
                    await dialog.ShowDialog(this);
                };
                // Tier C audit finding (risk): unguarded before this fix -- RequestClose can fire
                // AFTER the window already closed (e.g. the user closes it manually while the
                // settings-save/SetCultureAsync await is still in flight; the continuation then
                // reaches RequestClose?.Invoke() and calls Close() on an already-closed window).
                // Unsubscribing on Closed makes that a guaranteed no-op instead of relying on
                // Window.Close() being benign when called twice.
                Closed += (_, _) => vm.RequestClose -= Close;
                // A Tune tone left running (PTT keyed) must not outlive this dialog -- covers every
                // close path (Save, Cancel, the window's own X button), not just Cancel, since none
                // of those routes is more "correct" to leave a transmitter keyed after.
                Closed += (_, _) => vm.StopTuneIfActive();
                // Same reasoning as StopTuneIfActive above, for the Radio/CAT tab's own Test PTT.
                Closed += (_, _) => vm.StopTestPttIfActive();
                // Code-review finding: this dialog's own view-model is a fresh instance per open
                // (Program.cs's factory, untracked by the container) but subscribes to the singleton radio session's ConnectionEvents stream
                // -- without this, every Options open permanently rooted a dead view-model graph.
                Closed += (_, _) => vm.Dispose();
            }
        };
    }
}
