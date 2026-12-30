using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ScanlineStudio.Abstractions.Localization;
using ScanlineStudio.Abstractions.Radio;
using ScanlineStudio.Application;
using ScanlineStudio.Settings;
using ScanlineStudio.UI.Services;

namespace ScanlineStudio.UI.ViewModels;

/// <summary>Root view-model for the fixed shell (Menu / header cards / Receive-Transmit-Gallery
/// TabControl, spec/09-ui.md) -- replaces the former Dock.Avalonia-based layout entirely; the 5 pane
/// view-models are now plain DI singletons (see ScanlineStudio.Host's Program.cs) rather than dockables
/// built by a factory.</summary>
public partial class MainViewModel : ViewModelBase
{
    /// <summary>Index of the Logbook tab in `MainWindow.axaml`'s main `TabControl` (source order:
    /// Receive=0, Transmit=1, Gallery=2, Guided QSO=3, Logbook=4) -- named so a future tab reorder is at least
    /// grep-able, and guarded by a test asserting the 5th `TabItem`'s header key is
    /// `MainWindow.Tabs.Logbook` (a silent reorder would otherwise switch to the wrong tab with no
    /// compile-time or obvious runtime signal).</summary>
    public const int LogbookTabIndex = 4;
    public const int GuidedQsoTabIndex = 3;

    /// <summary>Same reasoning/guard-test convention as <see cref="LogbookTabIndex"/> (source order
    /// above) -- drives <see cref="OnSelectedTabIndexChanged"/>'s disk/DB reconcile trigger.</summary>
    public const int GalleryTabIndex = 2;

    /// <summary>Same reasoning/guard-test convention as <see cref="LogbookTabIndex"/> -- drives
    /// <see cref="SaveOrApplyAsync"/>'s contextual Ctrl+S routing (ui_transition_plan.md step 2,
    /// T1-3).</summary>
    public const int TransmitTabIndex = 1;

    private readonly IServiceProvider _services;
    private readonly OptionsSettingsService _optionsSettingsService;
    public GuidedTourViewModel Tour { get; }
    public GuidedTourViewModel CalibrationTour { get; }
    public GuidedTourViewModel FavouritesTour { get; }
    public GuidedTourViewModel MacrosTour { get; }

    internal void LaunchTour(int id)
    {
        if (!Tour.Available(id)) return;
        if (id == GuidedTourViewModel.Calibration)
        {
            CalibrationTour.Start(id);
            RadioStatus.OpenToneGeneratorCommand.Execute(null);
        }
        else if (id == GuidedTourViewModel.Favourites)
        {
            FavouritesTour.Start(id);
            RadioStatus.OpenFavouritesEditorCommand.Execute(null);
        }
        else if (id == GuidedTourViewModel.Macros)
        {
            MacrosTour.Start(id);
            OpenMacrosReferenceCommand.Execute(null);
        }
        else if (GuidedTourViewModel.OptionsPage(id) < 0) Tour.Start(id);
    }
    private readonly ISettingsStore _settingsStore;
    private readonly ILocalizationService _localization;
    private readonly IUrlLauncher _urlLauncher;
    private readonly IFeedbackFormLauncher _feedbackForms;
    private readonly IVersionNoticeService _versionNotice;
    private readonly IUpdateChecker _updateChecker;
    private readonly IUpdatePreferencesService _updatePreferences;
    private bool _versionNoticeChecked;
    private readonly ILogger<MainViewModel> _logger;

    /// <summary>User-requested (2026-08-28): the OS window title now shows the app name, version, and
    /// currently active configuration ("Scanline Studio v0.9-&lt;sha&gt; - Cfg: Default"). Name/version
    /// are read ONCE, at construction -- same <see cref="Assembly.GetEntryAssembly"/> +
    /// <see cref="AssemblyProductAttribute"/>/<see cref="AssemblyInformationalVersionAttribute"/>
    /// fallback chain <see cref="AboutWindowViewModel"/> already uses (small enough, and used in only
    /// these 2 places, that duplicating the 3 lines beats a shared helper for 2 callers).</summary>
    private readonly string _applicationName;

    private readonly string _versionDisplay;

    /// <summary>Repo's own GitHub URL (README.md's own citation, `git remote -v`) -- the Help
    /// menu's "Open on GitHub" target.</summary>
    private const string RepositoryUrl = "https://github.com/Ar0xA/Scanline-Studio";

    /// <summary>The app's own domain, same URL as <see cref="AboutWindowViewModel.WebsiteDisplay"/>
    /// -- the Help menu's "Open website" target.</summary>
    private const string WebsiteUrl = "https://scanlinestudio.app";

    /// <summary>The Host project copies the dependency-free HTML guide to this stable location
    /// beside the executable for both build and publish output. Keeping this relative to
    /// <see cref="AppContext.BaseDirectory"/> makes the same command work for framework-dependent,
    /// self-contained, and relocated installations. Resolved per <see cref="ILocalizationService.CurrentCulture"/>
    /// on every access (BACKLOG.md R7), so a mid-session language switch is honored without a
    /// <see cref="ILocalizationService.CultureChanged"/> subscription -- see
    /// <see cref="HelpGuidePathResolver"/> for the English-fallback rule.</summary>
    private string UserGuidePath => HelpGuidePathResolver.Resolve(
        Path.Combine(AppContext.BaseDirectory, "help"),
        _localization.CurrentCulture.TwoLetterISOLanguageName);

    [ObservableProperty]
    private TxImageEditorPaneViewModel? _activeEditor;

    /// <summary>Backs the main `TabControl`'s `SelectedIndex` (`Mode=TwoWay` -- both directions are
    /// load-bearing: the user's own manual tab clicks must flow back here, and "Log QSO" on the RX
    /// pane needs to programmatically switch to <see cref="LogbookTabIndex"/>). The app's first
    /// VM-driven tab switch -- previously this TabControl had no binding at all, pure click-driven
    /// default behavior.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutsideGuidedQso))]
    private int _selectedTabIndex;

    public bool OutsideGuidedQso => SelectedTabIndex != GuidedQsoTabIndex;

    [RelayCommand]
    private void CheckGuidedPicture()
    {
        LogWorkflow(_logger, "CheckGuidedPicture");
        if (TxControls.GuidedQso.ManualPicture) SelectedTabIndex = GuidedQsoTabIndex;
    }

    /// <summary>User-reported gap, 2026-08-26: disk/DB divergence (real report was ~85 images on
    /// disk against 1 DB row) needs a reconcile pass -- triggered here, on Gallery tab SELECTION,
    /// matching the user's own stated trigger point exactly (not app startup, which would run the
    /// scan for a session that never even visits Gallery). <see cref="RxHistoryPaneViewModel.ReconcileDiskThenRefreshAsync"/>
    /// itself guards against repeat runs within one session -- this handler doesn't need its own
    /// such guard.</summary>
    partial void OnSelectedTabIndexChanged(int value)
    {
        if (value != GuidedQsoTabIndex) TxControls.GuidedQso.Disarm();
        _ = Tour.VisitAsync(value, () => RadioStatus.IsDecodingImage);
        if (value == GalleryTabIndex)
        {
            _ = RxHistory.ReconcileDiskThenRefreshAsync();
        }
    }

    /// <summary>Operator's own callsign (spec/09-ui.md menu-row chip, mock2's own top-right
    /// "DL2QSK" green pill) -- real, loaded from <see cref="OptionsSettingsService"/> the same
    /// way <see cref="OptionsWindowViewModel"/> does; null/empty until the user sets it in
    /// Options, in which case the chip stays hidden (see <see cref="HasCallsign"/>).</summary>
    [ObservableProperty]
    private string? _callsign;

    /// <summary>RST default plan (2026-09-01): cached the same way as <see cref="Callsign"/>, read
    /// synchronously by <c>MainWindow.axaml.cs</c>'s <c>LogQsoRequested</c> handler so that handler
    /// can stay synchronous rather than becoming <see langword="async"/> just to read settings fresh
    /// on every click -- see <see cref="LoadOperatorSettingsAsync"/>'s own doc comment for why.</summary>
    [ObservableProperty]
    private string? _defaultRst;

    /// <summary>Null until <see cref="LoadActiveConfigurationNameAsync"/> first resolves it (fresh
    /// install, before anything has seeded/marked a configuration active) -- <see cref="WindowTitleDisplay"/>
    /// falls back to just name+version in that case, rather than showing a stale or guessed name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitleDisplay))]
    private string? _activeConfigurationName;

    /// <summary>The OS window title -- composed, not a static locale string, since it now carries the
    /// currently active configuration name.</summary>
    public string WindowTitleDisplay => ActiveConfigurationName is { } configName
        ? _localization.GetString("MainWindow.TitleWithConfig", _applicationName, _versionDisplay, configName)
        : _localization.GetString("MainWindow.TitleWithVersion", _applicationName, _versionDisplay);

    public MainViewModel(
        WaterfallPaneViewModel waterfall,
        RxImagePaneViewModel rxImage,
        RxHistoryPaneViewModel rxHistory,
        TxControlsPaneViewModel txControls,
        LogbookPaneViewModel logbook,
        DecoderTracePaneViewModel decoderTrace,
        IRadioSessionService radioSession,
        ISstvSessionService sstvSession,
        ILocalizationService localization,
        OptionsSettingsService optionsSettingsService,
        ISettingsStore settingsStore,
        IUrlLauncher urlLauncher,
        IFeedbackFormLauncher feedbackForms,
        IVersionNoticeService versionNotice,
        IUpdateChecker updateChecker,
        IUpdatePreferencesService updatePreferences,
        IAppearanceSettingsService appearanceSettings,
        IServiceProvider services,
        ILogger<MainViewModel> logger,
        ILogger<RadioStatusViewModel> radioStatusLogger,
        OptionalDrmReceptionRecorder? drmRecorder = null)
    {
        _services = services;
        _optionsSettingsService = optionsSettingsService;
        _settingsStore = settingsStore;
        _localization = localization;
        _urlLauncher = urlLauncher;
        _feedbackForms = feedbackForms;
        _versionNotice = versionNotice;
        _updateChecker = updateChecker;
        _updatePreferences = updatePreferences;
        _logger = logger;

        // Same Assembly.GetEntryAssembly() + attribute fallback chain AboutWindowViewModel already
        // uses -- see that class's own doc comment for why GetEntryAssembly (the running
        // ScanlineStudio.Host executable), not this assembly.
        var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        _applicationName = assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? "Scanline Studio";
        _versionDisplay = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";

        Waterfall = waterfall;
        RxImage = rxImage;
        RxHistory = rxHistory;
        TxControls = txControls;
        Tour = new(this, settingsStore, localization, logger);
        Tour.PropertyChanged += (_, _) => NotifyReceiveLayout();
        Logbook = logbook;
        DecoderTrace = decoderTrace;

        // Replaces AppDockFactory.OpenTxImageEditor/CloseTxImageEditor's AddDockable/CloseDockable
        // pair -- a plain nullable property swapped via a ContentControl in the Transmit tab.
        txControls.EditorOpened += editor => ActiveEditor = editor;
        txControls.EditorClosed += () => ActiveEditor = null;

        RadioStatus = new RadioStatusViewModel(radioSession, sstvSession, localization, appearanceSettings, radioStatusLogger, drmRecorder: drmRecorder?.Recorder);

        CalibrationTour = new(settingsStore, localization, logger, () => GuidedTourViewModel.Calibration,
            id => id == GuidedTourViewModel.Calibration && !RadioStatus.IsTuning && Tour.Available(id));
        FavouritesTour = new(settingsStore, localization, logger, () => GuidedTourViewModel.Favourites,
            id => id == GuidedTourViewModel.Favourites && Tour.Available(id));
        MacrosTour = new(settingsStore, localization, logger, () => GuidedTourViewModel.Macros,
            id => id == GuidedTourViewModel.Macros && Tour.Available(id));
        // CanChangeMode notifications already marshal the rig's tuning changes onto the UI thread.
        Tour.ShowCommand.CanExecuteChanged += (_, _) =>
        {
            CalibrationTour.UpdateAvailability();
            FavouritesTour.UpdateAvailability();
            MacrosTour.UpdateAvailability();
        };

        // Plain reference hand-off, not an XAML ancestor-lookup binding -- see
        // TxControlsPaneViewModel.RadioStatus's own doc comment for why.
        txControls.RadioStatus = RadioStatus;
        ConnectWorkflow();

        // Reverse of the above (RadioStatusViewModel.TxControls's own doc comment): lets the
        // Transceiver card's "Stop TX" button reach TxControlsPaneViewModel.StopTransmitCommand.
        RadioStatus.TxControls = txControls;

        // Backlog item (user request, 2026-08-17): "it should ALWAYS open the editor by default, no
        // need for a button" -- auto-open the blank-placeholder editor immediately so the Transmit
        // tab's center column is never empty on first landing. Triggered HERE, not from
        // TxControlsPaneViewModel's own constructor: EditorOpened needs a subscriber attached
        // before OpenBlankEditorCommand's own async chain reaches its EditorOpened?.Invoke(editor)
        // call, and TxControlsPaneViewModel's constructor runs (as a DI-resolved parameter) BEFORE
        // this constructor -- and therefore before the subscription two lines above -- even exists.
        // No persisted "last loaded image" restoration happens anywhere at startup (confirmed via
        // LoadTxPaneUiSettingsAsync, which only restores AutoFollowRxMode/favorite-mode picks), so
        // this can never clobber a remembered real image -- there isn't one.
        //
        // Tier B audit finding: moved to run AFTER RadioStatus is assigned above (was before) --
        // on a fresh install with no settings.json yet, JsonSettingsStore.LoadAsync returns an
        // already-completed task, so this whole async chain (including the EditorOpened callback
        // above, synchronously) used to run to completion INLINE at this point in the constructor,
        // before RadioStatus existed. Nothing on that path reads RadioStatus today, so this was
        // harmless in practice, but it's a real first-run-only ordering hazard removed for free by
        // reordering rather than something to rely on staying harmless as this constructor grows.
        _ = OpenBlankEditorSafelyAsync(txControls);

        _ = LoadOperatorSettingsAsync();
        _ = LoadActiveConfigurationNameAsync();

        // Live-locale-switch review (2026-09-20): WindowTitle is the only GetString-backed member
        // here, and it's a computed getter (see just above), so a blanket "everything may have
        // changed" refresh is all this VM needs -- no stored field to re-derive. Last statement in
        // the constructor, deliberately: ILocalizationService is a long-lived singleton and this VM
        // is a DI singleton too, so this subscription is never unsubscribed, and a throw anywhere
        // earlier in this constructor must not leave a half-constructed instance subscribed.
        localization.CultureChanged += OnCultureChanged;
    }

    private void OnCultureChanged()
    {
        OnPropertyChanged(string.Empty);
        Tour.RefreshLanguage();
        CalibrationTour.RefreshLanguage();
        FavouritesTour.RefreshLanguage();
        MacrosTour.RefreshLanguage();
    }

    // Tier B audit finding: OpenBlankEditorCommand.ExecuteAsync's own try/catch (inside
    // TxControlsPaneViewModel.OpenEditorWithLoadedSourceAsync) does not cover every statement this
    // command chain can reach (e.g. CloseBlankEditorForReplacement's own EditorClosed invocation) --
    // an exception escaping there from this fire-and-forget call would surface only as a
    // nondeterministic, context-free "unobserved task exception" log at GC time, same failure class
    // LoadOperatorSettingsAsync's own try/catch already guards against just below. Isolated the same way.
    private async Task OpenBlankEditorSafelyAsync(TxControlsPaneViewModel txControls)
    {
        try
        {
            await txControls.OpenBlankEditorCommand.ExecuteAsync(null);
        }
        catch (Exception ex)
        {
            Log.OpenBlankEditorFailed(_logger, ex);
        }
    }

    public WaterfallPaneViewModel Waterfall { get; }

    public RxImagePaneViewModel RxImage { get; }

    public RxHistoryPaneViewModel RxHistory { get; }

    public TxControlsPaneViewModel TxControls { get; }

    public LogbookPaneViewModel Logbook { get; }

    public DecoderTracePaneViewModel DecoderTrace { get; }

    public RadioStatusViewModel RadioStatus { get; }

    /// <summary>What the menu-row chip actually displays -- "N0CALL" (the standard ham-radio
    /// placeholder callsign) until the user sets a real one in Options, matching mock2's own
    /// chip always being present rather than appearing/disappearing.</summary>
    public string CallsignDisplay => string.IsNullOrWhiteSpace(Callsign) ? OperatorSettings.CallsignFallback : Callsign;

    partial void OnCallsignChanged(string? value)
    {
        OnPropertyChanged(nameof(CallsignDisplay));
        OnPropertyChanged(nameof(NeedsCallsign));
    }

    /// <summary>Carries the freshly-DI-resolved <see cref="OptionsWindowViewModel"/> so
    /// `MainWindow`'s code-behind can construct/show the actual `Window` -- a view-model must never
    /// construct a View itself, and there is no `IDialogService` abstraction yet (first
    /// dialog/Window in the app; not worth building one for a single caller).</summary>
    public event Action<OptionsWindowViewModel>? OptionsRequested;

    /// <summary>File &gt; Exit -- same view-model-never-touches-a-Window reasoning as
    /// <see cref="OptionsRequested"/>; the code-behind owns the actual <c>Close()</c> call.</summary>
    public event Action? ExitRequested;

    /// <summary>Help &gt; About (spec/18-path-to-1.0.md High item 5) -- same
    /// view-model-never-touches-a-Window reasoning as <see cref="OptionsRequested"/>. Not
    /// DI-resolved, unlike <see cref="OptionsWindowViewModel"/> -- <see cref="MainViewModel"/>
    /// already holds the one real dependency <see cref="AboutWindowViewModel"/> needs
    /// (<see cref="IUrlLauncher"/>, see its own doc comment), so a plain <c>new</c> here is
    /// simpler than registering it in the container for a single caller.</summary>
    public event Action<AboutWindowViewModel>? AboutRequested;

    /// <summary>Creates the Options view-model through its registered factory, outside the root
    /// provider's disposal tracking; the dialog's own <c>Closed</c> handler disposes it.</summary>
    private OptionsWindowViewModel CreateOptionsViewModel()
    {
        var options = _services.GetRequiredService<Func<OptionsWindowViewModel>>()();
        options.Input = RxImage.Input;
        options.CanRunTour = Tour.Available;
        options.IsReceivingPicture = () => RadioStatus.IsDecodingImage;
        options.SelectedTourTab = SelectedTabIndex;
        return options;
    }

    [RelayCommand]
    private void OpenSetup()
    {
        if (!Tour.Available(GuidedTourViewModel.Audio)) return;
        Log.OpenOptionsInvoked(_logger);
        Tour.Leave();
        var options = CreateOptionsViewModel();
        options.StartWizardCommand.Execute(null);
        OptionsRequested?.Invoke(options);
    }

    [RelayCommand]
    private void OpenOptions()
    {
        Log.OpenOptionsInvoked(_logger);
        OptionsRequested?.Invoke(CreateOptionsViewModel());
    }

    /// <summary>Configurations &gt; Macros (stub survey Tier 3) -- same
    /// view-model-never-touches-a-Window/DI-resolved-via-IServiceProvider shape as
    /// <see cref="OpenOptions"/> above. Storage's own former entry here (stub survey Tier 2) was
    /// removed once its one setting (the RX images folder) moved into Options &gt; General
    /// alongside the new Config/Database/Log rows.</summary>
    public event Action<MacrosReferenceWindowViewModel>? MacrosReferenceRequested;

    [RelayCommand]
    private void OpenMacrosReference()
    {
        Log.OpenMacrosReferenceInvoked(_logger);
        MacrosReferenceRequested?.Invoke(_services.GetRequiredService<MacrosReferenceWindowViewModel>());
    }

    /// <summary>Configurations-preset backlog, Phase 4b (2026-08-28, cascading-menu redesign) -- the
    /// whole feature now lives inside the "Configurations" menu itself (per-configuration cascading
    /// submenus, `MainWindow.axaml.cs`'s own `SubmenuOpened` handler), so there is no standalone
    /// window/command to open anymore -- only this plain resolver, called fresh every time that menu
    /// opens.</summary>
    public ConfigurationsManagerWindowViewModel ResolveConfigurationsManagerViewModel() =>
        _services.GetRequiredService<ConfigurationsManagerWindowViewModel>();

    /// <summary>The header-row callsign chip's click target -- previously a static, non-interactive
    /// chip with nothing wired to it at all. Callsign/OperatorName/OperatorGrid live on the TX tab
    /// (<see cref="OptionsWindowViewModel.TxTabIndex"/>), so this jumps straight there instead of
    /// opening on whatever tab happened to be selected last time.</summary>
    [RelayCommand]
    private void OpenOptionsToTxTab()
    {
        Log.OpenOptionsInvoked(_logger);
        // No subscriber means no window, so nothing would ever dispose the view-model.
        if (OptionsRequested is not { } handler)
        {
            return;
        }

        var optionsViewModel = CreateOptionsViewModel();
        optionsViewModel.SelectedTabIndex = OptionsWindowViewModel.TxTabIndex;
        handler(optionsViewModel);
    }

    /// <summary>The radio-connection give-up popup's own "Config" button jump target (user request)
    /// -- rig/CAT connection settings live on the Radio tab, so this jumps straight there instead
    /// of opening on whatever tab happened to be selected last time. Same shape as
    /// <see cref="OpenOptionsToTxTab"/> above; invoked from <c>MainWindow.axaml.cs</c>'s own
    /// give-up-popup handler (that popup's view-model has no DI access of its own, see
    /// <see cref="RadioConnectionGaveUpWindowViewModel"/>'s own doc comment), not bound directly
    /// to a XAML Command the way <see cref="OpenOptionsToTxTab"/> is.</summary>
    [RelayCommand]
    private void OpenOptionsToRadioTab()
    {
        Log.OpenOptionsInvoked(_logger);
        // No subscriber means no window, so nothing would ever dispose the view-model.
        if (OptionsRequested is not { } handler)
        {
            return;
        }

        var optionsViewModel = CreateOptionsViewModel();
        optionsViewModel.SelectedTabIndex = OptionsWindowViewModel.RadioTabIndex;
        handler(optionsViewModel);
    }

    [RelayCommand]
    private void OpenAbout()
    {
        Log.OpenAboutInvoked(_logger);
        AboutRequested?.Invoke(new AboutWindowViewModel(_urlLauncher));
    }

    [RelayCommand]
    private void OpenUserGuide()
    {
        Log.OpenUserGuideInvoked(_logger);
        _urlLauncher.Open(UserGuidePath);
    }

    [RelayCommand]
    private void OpenGuidedQsoHelp()
    {
        Log.OpenGuidedQsoHelpInvoked(_logger);
        var topic = new UriBuilder(new Uri(UserGuidePath)) { Fragment = "guided-qso" };
        _urlLauncher.Open(topic.Uri.AbsoluteUri);
    }

    [RelayCommand]
    private void OpenOnGitHub()
    {
        Log.OpenOnGitHubInvoked(_logger);
        _urlLauncher.Open(RepositoryUrl);
    }

    [RelayCommand]
    private void OpenWebsite()
    {
        Log.OpenWebsiteInvoked(_logger);
        _urlLauncher.Open(WebsiteUrl);
    }

    [RelayCommand]
    private void OpenApplicationLog()
    {
        Log.OpenApplicationLogInvoked(_logger);
        _urlLauncher.Open(AppLogPaths.LogDirectory);
    }

    /// <summary>Single-subscriber request/response hook, same shape as
    /// <c>RxHistory.ConfirmRequested</c>: MainWindow shows the dialog and completes the task when it closes.</summary>
    public Func<VersionNoticeDialogViewModel, Task>? VersionNoticeRequested { get; set; }

    /// <summary>Single-subscriber hook, same shape as <see cref="VersionNoticeRequested"/>.</summary>
    public Func<SettingsRecoveryDialogViewModel, Task>? SettingsRecoveryNoticeRequested { get; set; }

    /// <summary>Called from MainWindow.Opened, before the version notice: tells the user their settings file
    /// was restored, reset or cannot be read. The notice is taken once, so it shows at most once.</summary>
    public async Task ShowSettingsRecoveryNoticeIfAnyAsync()
    {
        if (SettingsRecoveryNoticeRequested is not { } showDialog
            || _services.GetService<ISettingsRecoveryNotice>()?.TakeNotice() is not { } notice)
        {
            return;
        }

        Log.SettingsRecoveryNoticeShowing(_logger, notice.Kind, notice.Path);
        await showDialog(new SettingsRecoveryDialogViewModel(_localization, notice));
    }

    /// <summary>Called once from MainWindow.Opened. No ConfigureAwait(false): the handler creates a Window,
    /// so the continuation must stay on the UI thread.</summary>
    public async Task ShowVersionNoticeIfNeededAsync()
    {
        if (_versionNoticeChecked || VersionNoticeRequested is not { } showDialog)
        {
            return;
        }

        _versionNoticeChecked = true;
        if (!await _versionNotice.ShouldShowAsync())
        {
            return;
        }

        Log.VersionNoticeShowing(_logger, _versionNotice.CurrentVersion);
        var dialog = new VersionNoticeDialogViewModel(_localization, _versionNotice.CurrentVersion, _versionNotice.IsPrerelease);
        await showDialog(dialog);
        if (dialog.DontShowAgain)
        {
            await _versionNotice.DismissCurrentVersionAsync();
        }
    }

    /// <summary>Single-subscriber hook, same shape as <see cref="VersionNoticeRequested"/>.</summary>
    public Func<UpdateCheckDialogViewModel, Task>? UpdateCheckRequested { get; set; }

    /// <summary>Shared by the startup check and Help → Check for updates, so the two never run at once.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckForUpdatesCommand))]
    private bool _isCheckingForUpdates;

    /// <summary>Startup check, run after the version notice. Silent unless a not-skipped update exists; makes no
    /// network request at all when the user chose "never". Stays on the UI thread (no ConfigureAwait(false)).</summary>
    public async Task CheckForUpdatesOnStartupAsync(CancellationToken ct)
    {
        if (IsCheckingForUpdates || UpdateCheckRequested is null || AppVersion.TryParse(_versionNotice.CurrentVersion) is null)
        {
            return;
        }

        IsCheckingForUpdates = true;
        try
        {
            var preferences = await _updatePreferences.LoadAsync(ct);
            if (preferences.NeverNotify)
            {
                Log.StartupUpdateCheckDisabled(_logger);
                return;
            }

            var result = await _updateChecker.CheckAsync(_versionNotice.CurrentVersion, ct);
            if (result.Status != UpdateCheckStatus.UpdateAvailable || result.LatestVersion?.ToString() == preferences.SkippedVersion)
            {
                return;
            }

            await ShowUpdateDialogAsync(result, preferences);
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))]
    private async Task CheckForUpdatesAsync(CancellationToken ct)
    {
        Log.CheckForUpdatesInvoked(_logger);
        IsCheckingForUpdates = true;
        try
        {
            var preferences = await _updatePreferences.LoadAsync(ct);
            var result = await _updateChecker.CheckAsync(_versionNotice.CurrentVersion, ct);
            await ShowUpdateDialogAsync(result, preferences);
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    private bool CanCheckForUpdates() => !IsCheckingForUpdates;

    private async Task ShowUpdateDialogAsync(UpdateCheckResult result, UpdatePreferences preferences)
    {
        if (UpdateCheckRequested is not { } showDialog)
        {
            return;
        }

        var dialog = new UpdateCheckDialogViewModel(_localization, _urlLauncher, result, _versionNotice.CurrentVersion, preferences);
        await showDialog(dialog);
        var updated = dialog.ToPreferences();
        if (updated != preferences)
        {
            await _updatePreferences.SaveAsync(updated);
        }
    }

    [RelayCommand]
    private Task ReportBugAsync()
    {
        Log.ReportBugInvoked(_logger);
        return _feedbackForms.OpenAsync(FeedbackForm.Bug);
    }

    [RelayCommand]
    private Task SendFeedbackAsync()
    {
        Log.SendFeedbackInvoked(_logger);
        return _feedbackForms.OpenAsync(FeedbackForm.Feedback);
    }

    [RelayCommand]
    private void Exit()
    {
        Log.ExitInvoked(_logger);
        ExitRequested?.Invoke();
    }

    /// <summary>Ctrl+S follows the active pane. An unavailable action never falls through to RX.</summary>
    [RelayCommand]
    private async Task SaveOrApplyAsync()
    {
        if (Tour.Active) return;
        if (SelectedTabIndex == TransmitTabIndex && ActiveEditor is { } editor)
        {
            if (!editor.IsDirtySinceLastCheckpoint) return;
            Log.SaveOrApplyInvoked(_logger, "SaveTemplate");
            await editor.SaveTemplateWithAutoNameAsync();
            return;
        }

        IAsyncRelayCommand? command = SelectedTabIndex switch
        {
            0 => RxImage.SaveFrameCommand,
            GalleryTabIndex => RxHistory.ExportFrameCommand,
            LogbookTabIndex => Logbook.IsEditing ? Logbook.UpdateCommand : Logbook.LogCommand,
            _ => null,
        };
        if (command?.CanExecute(null) != true) return;
        Log.SaveOrApplyInvoked(_logger, SelectedTabIndex switch { 0 => "SaveFrame", GalleryTabIndex => "Export", _ => "Logbook" });
        await command.ExecuteAsync(null);
    }

    /// <summary>Not private: also called from <c>MainWindow.axaml.cs</c>'s <see cref="OptionsRequested"/>
    /// handler once the Options window closes, so the header-row callsign chip
    /// (<see cref="CallsignDisplay"/>) picks up a callsign the user just typed and saved. Before this,
    /// this method only ever ran once, from the constructor -- the chip kept showing whatever
    /// callsign (or "N0CALL") was on disk at app startup until the next full restart, even after a
    /// successful Save (user-reported bug, 2026-08-23). Public, not internal -- this project has no
    /// <c>InternalsVisibleTo</c> wired up anywhere (see e.g. <c>AboutWindowViewModel</c>'s own doc
    /// comment), so a test needing to call this directly couldn't otherwise.
    ///
    /// Also refreshes the default report for new log drafts and the configured keying method.
    ///
    /// User-reported (2026-09-20): also pushes the fresh Callsign/Name/Grid into
    /// <see cref="ActiveEditor"/> (<see cref="TxImageEditorPaneViewModel.RefreshOperatorSettings"/>)
    /// when a TX image editor is open -- otherwise its %m/{name}/{grid}/{dist}/{bearing} macro
    /// preview kept resolving against whatever <see cref="OperatorSettings"/> snapshot was current
    /// when the editor opened, since that field is not itself reloaded by this method.</summary>
    public async Task LoadOperatorSettingsAsync()
    {
        TxControls.GuidedQso.StationSettingsChanged();
        try
        {
            var snapshot = await _optionsSettingsService.LoadAsync();
            Callsign = snapshot.Callsign;
            DefaultRst = snapshot.DefaultRst;
            _keying = (snapshot.RadioBackendId, snapshot.HamlibPttType);
            TxControls.GuidedQso.StationSettingsChanged();
            OnPropertyChanged(nameof(KeyingDisplay));
            ActiveEditor?.RefreshOperatorSettings(new OperatorSettings
            {
                Callsign = snapshot.Callsign,
                Name = snapshot.OperatorName,
                Grid = snapshot.OperatorGrid,
                DefaultRst = snapshot.DefaultRst,
            });
        }
        catch (Exception ex)
        {
            Log.LoadOperatorSettingsFailed(_logger, ex);
        }
    }

    /// <summary>User-requested (2026-08-28): re-read after every Configurations-menu switch too
    /// (<c>MainWindow.axaml.cs</c>'s own <c>RefreshAfterConfigurationChange</c>), same reasoning as
    /// every other refresh-on-switch call there -- a switch changes which configuration is active.
    /// Public for the same reason <see cref="LoadOperatorSettingsAsync"/> is.</summary>
    public async Task LoadActiveConfigurationNameAsync()
    {
        try
        {
            var settings = await _settingsStore.LoadAsync();
            if (!_receiveViewChanged)
            {
                settings.TryReadSection(ReceiveViewKey, ReceiveViewJsonContext.Default.Boolean, out _simpleReceive, out _);
                NotifyReceiveLayout();
            }

            ActiveConfigurationName = settings.GetSection(
                ConfigurationPresetSettings.SectionKey, ConfigurationPresetSettingsJsonContext.Default.ConfigurationPresetSettings)?.ActivePresetName;
        }
        catch (Exception ex)
        {
            Log.LoadActiveConfigurationNameFailed(_logger, ex);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "OpenOptions command invoked")]
        public static partial void OpenOptionsInvoked(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug, Message = "OpenMacrosReference command invoked")]
        public static partial void OpenMacrosReferenceInvoked(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug, Message = "OpenAbout command invoked")]
        public static partial void OpenAboutInvoked(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Open user guide command invoked")]
        public static partial void OpenUserGuideInvoked(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Open Guided QSO help command invoked")]
        public static partial void OpenGuidedQsoHelpInvoked(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug, Message = "OpenOnGitHub command invoked")]
        public static partial void OpenOnGitHubInvoked(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug, Message = "OpenWebsite command invoked")]
        public static partial void OpenWebsiteInvoked(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug, Message = "OpenApplicationLog command invoked")]
        public static partial void OpenApplicationLogInvoked(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Showing the version notice for {Version}")]
        public static partial void VersionNoticeShowing(ILogger logger, string version);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Showing settings recovery notice: {Kind} for {Path}")]
        public static partial void SettingsRecoveryNoticeShowing(ILogger logger, SettingsRecoveryKind kind, string path);

        [LoggerMessage(Level = LogLevel.Debug, Message = "CheckForUpdates command invoked")]
        public static partial void CheckForUpdatesInvoked(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "Startup update check is turned off by the user")]
        public static partial void StartupUpdateCheckDisabled(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug, Message = "ReportBug command invoked")]
        public static partial void ReportBugInvoked(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug, Message = "SendFeedback command invoked")]
        public static partial void SendFeedbackInvoked(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Exit command invoked")]
        public static partial void ExitInvoked(ILogger logger);

        [LoggerMessage(Level = LogLevel.Debug, Message = "Ctrl+S dispatched to {Target}")]
        public static partial void SaveOrApplyInvoked(ILogger logger, string target);

        [LoggerMessage(Level = LogLevel.Error, Message = "Loading operator settings failed; menu-row callsign chip stays hidden and Log QSO's RST fields stay unprefilled")]
        public static partial void LoadOperatorSettingsFailed(ILogger logger, Exception ex);

        [LoggerMessage(Level = LogLevel.Error, Message = "Loading the active configuration name failed; window title omits it")]
        public static partial void LoadActiveConfigurationNameFailed(ILogger logger, Exception ex);

        [LoggerMessage(Level = LogLevel.Error, Message = "Auto-opening the blank TX editor at startup failed; Transmit tab may stay empty")]
        public static partial void OpenBlankEditorFailed(ILogger logger, Exception ex);
    }
}
