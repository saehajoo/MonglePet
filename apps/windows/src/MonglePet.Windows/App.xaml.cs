using Microsoft.Windows.AppLifecycle;
using Microsoft.UI.Xaml;
using MonglePet.Activity;
using MonglePet.Core.Behavior;
using MonglePet.Packages;
using MonglePet.PetLibrary;
using MonglePet.Settings;
using MonglePet.Shell;
using MonglePet.Windows.Runtime;
using MonglePet.Windows.Overlay;

namespace MonglePet.Windows;

internal sealed record ReviewedPetImportResult(
    InstalledPetPackage InstalledPackage,
    CreatorSettingsImportStatus CreatorSettingsStatus);

public partial class App : Application
{
    private const string DevelopmentPackageFamilyName =
        "4B7E245F-A59A-4E0F-84D7-52B511356256_1z32rh13vfry6";
    private const string MainAppInstanceKey = "MonglePet.Main";
    private readonly string? _qaDataRoot = ReadQaDataRoot();
    internal bool IsQaMode => _qaDataRoot is not null;
    internal PreviewUpdater? Updates { get; private set; }
    private Window? _window;
    private AppInstance? _appInstance;
    private Microsoft.UI.Dispatching.DispatcherQueue? _dispatcherQueue;
    private PetInstanceManager? _instanceManager;
    private PetResourceMonitor? _resourceMonitor;
    private PetRestoreJournal? _restoreJournal;
    private readonly WindowsMonitorPlacementService _monitorPlacement = new();
    private WindowsNotificationAreaIcon? _notificationArea;
    private readonly HashSet<Guid> _sessionExcludedInstanceIds = [];
    private readonly Queue<AppActivationArguments> _pendingActivationArguments = [];
    private readonly LatestSettingsPersistence _settingsPersistence;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _selectionSaveTimer;
    private bool _isRuntimeInitialized;
    private bool _isQuitting;

    public App()
    {
        InitializeComponent();
        if (_qaDataRoot is not null)
            UnhandledException += (_, e) =>
            {
                Directory.CreateDirectory(_qaDataRoot);
                File.AppendAllText(Path.Combine(_qaDataRoot, "qa-unhandled.log"), e.Exception + Environment.NewLine);
            };
        IsPackaged = WindowsPackageIdentity.IsCurrentProcessPackaged();
        string appLocalDataRoot;
        if (_qaDataRoot is not null)
        {
            appLocalDataRoot = _qaDataRoot;
        }
        else if (IsPackaged)
        {
            appLocalDataRoot =
                global::Windows.Storage.ApplicationData.Current.LocalFolder.Path;
        }
        else
        {
            appLocalDataRoot = Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.Create);
            DataMigrationResult =
                WindowsAppDataMigration.TryMigrateFromPackageLocalState(
                    appLocalDataRoot,
                    [DevelopmentPackageFamilyName]);
        }
        PetLibrary = new PetLibraryStore(
            PetLibraryPaths.FromAppLocalDataRoot(appLocalDataRoot));
        PetImporter = new PetPackageImporter(PetLibrary);
        PetExporter = new PetPackageExporter(
            appVersion: CurrentAppSemanticVersion().ToString());
        PetExportCoordinator = new PetPackageExportCoordinator();
        PetEditor = new UserPetPackageEditor(PetLibrary, new WindowsUserPetAtlasBuilder());
        SettingsStore = new AppSettingsStore(
            AppSettingsPaths.FromAppLocalDataRoot(appLocalDataRoot),
            legacyMotionCycleMillisecondsResolver:
                ResolveLegacyMotionCycleMilliseconds,
            legacyPetDefinitionAvailabilityResolver:
                CanResolveLegacyPetDefinition);
        _settingsPersistence = new LatestSettingsPersistence(
            () => CurrentSettings,
            SettingsStore.Save);
        _settingsPersistence.FailureChanged += SettingsPersistence_FailureChanged;
        ApplicationCatalog = new WindowsApplicationCatalog();
    }

    public PetLibraryStore PetLibrary { get; }

    private static string? ReadQaDataRoot()
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "--qa-data-root");
        if (index < 0) return null;
        if (index + 1 >= args.Length || !Path.IsPathFullyQualified(args[index + 1]))
            throw new ArgumentException("--qa-data-root requires an absolute isolated data directory.");
        return Path.GetFullPath(args[index + 1]);
    }

    public bool IsPackaged { get; }

    public WindowsAppDataMigrationResult? DataMigrationResult { get; }

    public PetPackageImporter PetImporter { get; }

    public PetPackageExporter PetExporter { get; }

    public PetPackageExportCoordinator PetExportCoordinator { get; }

    public UserPetPackageEditor PetEditor { get; }

    public AppSettingsStore SettingsStore { get; }

    public IWindowsApplicationCatalog ApplicationCatalog { get; }

    public AppSettingsLoadResult? SettingsLoadResult { get; private set; }

    public AppSettings CurrentSettings { get; private set; } = AppSettings.Default;

    public Guid? ActiveInstallationId => CurrentSettings.SelectedPetInstance?.PetKey is
        PetBehaviorKey.Installed installed
            ? installed.InstallationId
            : null;

    public LoadedPetPackage? ActivePackage => _instanceManager?.SelectedContext?.Package;

    public Overlay.PetOverlayWindow? Overlay { get; private set; }

    public string? OverlayInitializationError { get; private set; }

    public string? SettingsStatusMessage { get; private set; }

    public string? SettingsSaveFailureMessage => _settingsPersistence.Failure?.Message;

    public string? NotificationAreaInitializationError { get; private set; }

    public BehaviorProfile ActiveBehaviorProfile =>
        CurrentSettings.SelectedBehaviorProfile ??
        BehaviorProfileDefaults.Create(
            BehaviorProfileDefaults.KeyForInstallation(ActiveInstallationId));

    public IReadOnlyList<string> ActiveMotionIds =>
        ActivePackage?.Manifest.Motions.Select(motion => motion.Id).ToList() ?? [];

    public IReadOnlyList<MonitorWorkArea> AvailableMonitorWorkAreas() =>
        _monitorPlacement.AvailableWorkAreas();

    public ActivitySnapshot? LatestActivitySnapshot => _instanceManager?.LatestActivitySnapshot;

    internal IReadOnlyList<PetRuntimeSnapshot> ActivePetSnapshots =>
        _instanceManager?.Snapshots ?? [];

    public bool AreAllPetsPaused => _instanceManager?.IsPaused ?? false;

    public PetResourceWarning? ResourceWarning => _resourceMonitor?.Warning;

    public PetRestoreRecoveryState? SafeStartRecovery { get; private set; }

    public event EventHandler? InitializationCompleted;

    public event EventHandler? SettingsStateChanged;

    public event EventHandler? SelectedPetInstanceChanged;

    public IntPtr MainWindowHandle => _window is null
        ? IntPtr.Zero
        : WinRT.Interop.WindowNative.GetWindowHandle(_window);

    public bool ShouldHideSettingsWindowOnClose => !_isQuitting && _notificationArea is not null;

    public bool IsQuitting => _isQuitting;

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        string[] commandLineArguments = Environment.GetCommandLineArgs().Skip(1).ToArray();
        AppActivationArguments activationArguments =
            AppInstance.GetCurrent().GetActivatedEventArgs();
        AppInstance primaryInstance = AppInstance.FindOrRegisterForKey(_qaDataRoot is null ? MainAppInstanceKey :
            MainAppInstanceKey + ".QA." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(_qaDataRoot))));
        if (!primaryInstance.IsCurrent)
        {
            if (activationArguments.Kind != ExtendedActivationKind.Protocol &&
                WindowsUrlProtocolCommand.TryGetProtocolUri(
                    commandLineArguments,
                    out Uri? commandLineProtocolUri) &&
                commandLineProtocolUri is not null)
            {
                bool forwarded = WindowsProtocolActivationMessage.TrySend(
                        commandLineProtocolUri,
                        Environment.ProcessPath ?? throw new InvalidOperationException(
                            "현재 실행 파일 경로를 확인할 수 없습니다."),
                        TimeSpan.FromSeconds(5));
                if (!forwarded)
                {
                    primaryInstance.RedirectActivationToAsync(activationArguments)
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();
                }
            }
            else
            {
                primaryInstance.RedirectActivationToAsync(activationArguments)
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();
            }
            Exit();
            return;
        }

        _appInstance = primaryInstance;
        _appInstance.Activated += AppInstance_Activated;
        _dispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        bool isStartupLaunch = WindowsRunAtLoginCommand.IsStartupLaunch(
            commandLineArguments);
        if (!IsPackaged && !IsQaMode)
        {
            Updates = new PreviewUpdater(CanInstallUpdate);
            Updates.Changed += RefreshNotificationArea;
        }
        var mainWindow = new MainWindow();
        _window = mainWindow;
        mainWindow.RunWhenContentReady(() => CompleteInitialLaunch(
            mainWindow,
            activationArguments,
            commandLineArguments,
            isStartupLaunch));
        mainWindow.Activate();
        mainWindow.ApplyMinimumSize();
        mainWindow.ApplyWindowIcons();
    }

    private void AppInstance_Activated(object? sender, AppActivationArguments args)
    {
        void Dispatch()
        {
            if (!_isRuntimeInitialized)
            {
                _pendingActivationArguments.Enqueue(args);
                return;
            }

            HandleActivation(args, []);
        }
        if (_dispatcherQueue?.TryEnqueue(Dispatch) != true)
        {
            Dispatch();
        }
    }

    private void CompleteInitialLaunch(
        MainWindow mainWindow,
        AppActivationArguments activationArguments,
        IReadOnlyList<string> commandLineArguments,
        bool isStartupLaunch)
    {
        if (_isRuntimeInitialized || _isQuitting)
        {
            return;
        }

        InitializeOverlay();
        InitializeNotificationArea();
        _isRuntimeInitialized = true;
        Updates?.Start();
        InitializationCompleted?.Invoke(this, EventArgs.Empty);
        if (isStartupLaunch)
        {
            mainWindow.HideForStartup();
        }

        HandleActivation(activationArguments, commandLineArguments);
        while (_pendingActivationArguments.TryDequeue(out AppActivationArguments? pending))
        {
            HandleActivation(pending, []);
        }
        if (_qaDataRoot is not null && commandLineArguments.Contains("--qa-movement-smoke"))
            _ = mainWindow.RunMovementSmokeAsync(_qaDataRoot);
    }

    internal IReadOnlyList<PetRuntimeContext> QaContexts => _qaDataRoot is not null
        ? _instanceManager?.Contexts ?? [] : throw new InvalidOperationException("Requires isolated QA data.");

    internal void RestoreQaSettings(AppSettings settings)
    {
        if (_qaDataRoot is null) throw new InvalidOperationException("Requires isolated QA data.");
        CurrentSettings = settings;
        SynchronizePetInstances();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        _settingsPersistence.SaveLatest();
    }

    private void HandleActivation(
        AppActivationArguments activationArguments,
        IReadOnlyList<string> commandLineArguments)
    {
        Uri? protocolUri = null;
        if (activationArguments.Kind == ExtendedActivationKind.Protocol &&
            activationArguments.Data is
                global::Windows.ApplicationModel.Activation.IProtocolActivatedEventArgs protocol)
        {
            protocolUri = protocol.Uri;
        }
        else if (activationArguments.Data is
                     global::Windows.ApplicationModel.Activation.ICommandLineActivatedEventArgs
                     commandLineActivation &&
                 WindowsUrlProtocolCommand.TryGetProtocolUri(
                     commandLineActivation.Operation.Arguments,
                     out Uri? redirectedCommandLineUri))
        {
            protocolUri = redirectedCommandLineUri;
        }
        else if (activationArguments.Data is
                     global::Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs
                     launchActivation &&
                 WindowsUrlProtocolCommand.TryGetProtocolUri(
                     launchActivation.Arguments,
                     out Uri? redirectedLaunchUri))
        {
            protocolUri = redirectedLaunchUri;
        }
        else if (WindowsUrlProtocolCommand.TryGetProtocolUri(
                     commandLineArguments,
                     out Uri? commandLineUri))
        {
            protocolUri = commandLineUri;
        }

        if (protocolUri is null)
        {
            if (commandLineArguments.Count == 0 && _window is MainWindow existingWindow)
            {
                existingWindow.ShowAndActivate();
            }
            return;
        }

        HandleProtocolUri(protocolUri);
    }

    private void HandleProtocolUri(Uri protocolUri)
    {
        ArgumentNullException.ThrowIfNull(protocolUri);

        if (_window is not MainWindow mainWindow)
        {
            return;
        }

        try
        {
            RemotePetImportDeepLink deepLink =
                RemotePetImportDeepLink.Parse(
                    WindowsUrlProtocolCommand.NormalizeForApplication(protocolUri));
            mainWindow.OpenRemotePetImport(
                deepLink.Source.CanonicalWebUri.AbsoluteUri,
                errorMessage: null);
        }
        catch (RemotePetImportException exception)
        {
            mainWindow.OpenRemotePetImport(
                canonicalUrl: null,
                errorMessage: exception.Message);
        }
    }

    public string ActivateBuiltInMongle()
    {
        EnsureSettingsWritingEnabled();
        ActivateBuiltInPet();
        return "기본 몽글이로 전환했습니다.";
    }

    public InstalledPetPackage ImportPackage(string sourcePath)
    {
        PetPackageImportReview review = ReviewPackage(sourcePath);
        return ImportReviewedPackage(review).InstalledPackage;
    }

    public PetPackageImportReview ReviewPackage(
        string sourcePath,
        RemotePetSemanticVersion? publishedMinimumAppVersion = null) =>
        PetImporter.Review(
            sourcePath,
            CurrentAppSemanticVersion(),
            publishedMinimumAppVersion);

    private static RemotePetSemanticVersion CurrentAppSemanticVersion()
    {
        Version? version = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version;
        return version is null
            ? new RemotePetSemanticVersion(1, 5, 0)
            : new RemotePetSemanticVersion(
                Math.Max(version.Major, 0),
                Math.Max(version.Minor, 0),
                Math.Max(version.Build, 0));
    }

    internal ReviewedPetImportResult ImportReviewedPackage(
        PetPackageImportReview review)
    {
        if (!review.CanInstall)
        {
            throw new PetLibraryException(
                PetLibraryError.ImportBlocked,
                "이 펫은 현재 MonglePet에서 완전하게 추가할 수 없습니다. 가져오기 내용을 다시 확인해 주세요.");
        }
        EnsureSettingsWritingEnabled();
        InstalledPetPackage installed = PetImporter.ImportReviewed(
            review,
            PetPackageInstallMode.InstallSeparately);
        try
        {
            var petKey = new PetBehaviorKey.Installed(installed.InstallationId);
            ImportedPetSettingsResult imported =
                ActivePetSettingsEditor.AddImportedPetInstance(
                    CurrentSettings,
                    petKey,
                    review.RecommendedProfile,
                    review.ContainsRecommendedProfile,
                    review.RecommendedDisplay,
                    review.RecommendedProfileIncludesDisplay);
            CommitSettingsAndSynchronize(imported.Settings, selectedPetChanged: true);
            return new ReviewedPetImportResult(
                installed,
                imported.CreatorSettingsStatus);
        }
        catch (Exception addException)
        {
            try
            {
                PetLibrary.RemoveInstallation(installed.InstallationId);
            }
            catch (Exception cleanupException)
            {
                throw new InvalidOperationException(
                    $"펫 추가를 완료하지 못했고 설치 정리도 필요합니다: {installed.InstallationId:D}",
                    new AggregateException(addException, cleanupException));
            }
            throw;
        }
    }

    private void CommitNewPet(
        InstalledPetPackage installed,
        BehaviorProfile? sourceProfile,
        OverlaySettings? sourceOverlay)
    {
        var petKey = new PetBehaviorKey.Installed(installed.InstallationId);
        AppSettings updatedSettings = ActivePetSettingsEditor.AddPetInstance(
            CurrentSettings,
            petKey,
            sourceProfile,
            sourceOverlay);
        CommitSettingsAndSynchronize(updatedSettings, selectedPetChanged: true);
    }

    public string ExportActivePackage(
        string destinationPath,
        bool includesRecommendedProfile,
        bool includesApplicationRules,
        bool includesBehavior,
        bool includesMovement,
        bool includesPetting,
        bool includesSpeech,
        bool includesDisplay)
    {
        (InstalledPetPackage installed, BehaviorProfile? profile, OverlaySettings overlay) =
            PrepareActivePackageExport(
                includesRecommendedProfile,
                includesApplicationRules,
                includesBehavior,
                includesMovement,
                includesPetting,
                includesSpeech,
                includesDisplay);
        return PetExporter.Export(
            installed,
            destinationPath,
            profile,
            includesApplicationRules,
            overlay);
    }

    public Task<PetPackageExportResult> ExportActivePackageAsync(
        string destinationPath,
        bool includesRecommendedProfile,
        bool includesApplicationRules,
        bool includesBehavior,
        bool includesMovement,
        bool includesPetting,
        bool includesSpeech,
        bool includesDisplay,
        IProgress<PetPackageExportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        (InstalledPetPackage installed, BehaviorProfile? profile, OverlaySettings overlay) =
            PrepareActivePackageExport(
                includesRecommendedProfile,
                includesApplicationRules,
                includesBehavior,
                includesMovement,
                includesPetting,
                includesSpeech,
                includesDisplay);
        return PetExporter.ExportAsync(
            installed,
            destinationPath,
            profile,
            includesApplicationRules,
            overlay,
            progress,
            cancellationToken);
    }

    public PetPackageAssetSizeReport AnalyzeActivePackageAssets()
    {
        LoadedPetPackage activePackage = ActivePackage
            ?? throw new PetPackageExportException(
                PetPackageExportError.InvalidDestination,
                "내보낼 내 펫을 찾을 수 없습니다.");
        InstalledPetPackage installed = ActiveInstallationId is Guid installationId
            ? PetLibrary.GetInstallation(installationId)
            : new InstalledPetPackage(Guid.Empty, activePackage.PackageRootPath, activePackage);
        return PetExporter.AnalyzeAssets(installed);
    }

    private (InstalledPetPackage Installed, BehaviorProfile? Profile, OverlaySettings Overlay)
        PrepareActivePackageExport(
            bool includesRecommendedProfile,
            bool includesApplicationRules,
            bool includesBehavior,
            bool includesMovement,
            bool includesPetting,
            bool includesSpeech,
            bool includesDisplay)
    {
        LoadedPetPackage activePackage = ActivePackage
            ?? throw new PetPackageExportException(
                PetPackageExportError.InvalidDestination,
                "내보낼 내 펫을 찾을 수 없습니다.");
        InstalledPetPackage installed = ActiveInstallationId is Guid installationId
            ? PetLibrary.GetInstallation(installationId)
            : new InstalledPetPackage(Guid.Empty, activePackage.PackageRootPath, activePackage);
        BehaviorProfile? profile = null;
        if (includesRecommendedProfile)
        {
            BehaviorProfile source = ActiveBehaviorProfile;
            BehaviorProfile portable = BehaviorProfileDefaults.Create(
                source.PetKey,
                source.ProfileId);
            if (includesBehavior)
            {
                portable = portable with
                {
                    StationaryBehaviorMode = source.StationaryBehaviorMode,
                    StationarySequenceId = source.StationarySequenceId,
                    RandomSequenceIds = source.RandomSequences,
                    Sequences = source.Sequences,
                    AutomaticRules = source.AutomaticRules,
                    AutomaticRulePriorityOrder = source.RulePriorityOrder,
                };
            }
            if (includesMovement) portable = portable with { Movement = source.Movement };
            if (includesPetting) portable = portable with
            {
                PettingMotionId = null,
                PettingBehaviorId = source.PettingBehaviorId,
            };
            if (includesSpeech) portable = portable with
            {
                Speech = includesBehavior
                    ? source.Speech
                    : WithoutBehaviorTriggeredSpeech(source.Speech),
            };
            profile = portable;
        }
        OverlaySettings overlay = includesRecommendedProfile && includesDisplay
            ? CurrentSettings.Overlay
            : OverlaySettings.Default;
        return (installed, profile, overlay);
    }

    public InstalledPetPackage ActivateInstallation(Guid installationId)
    {
        EnsureSettingsWritingEnabled();
        InstalledPetPackage installed = PetLibrary.GetInstallation(installationId);
        ActivateInstalledPackage(installed);
        return installed;
    }

    public InstalledPetPackage ActivateInstallationCopyingSelectedProfile(
        Guid installationId,
        BehaviorProfile sourceProfile)
    {
        ArgumentNullException.ThrowIfNull(sourceProfile);
        EnsureSettingsWritingEnabled();
        InstalledPetPackage installed = PetLibrary.GetInstallation(installationId);
        ActivateInstalledPackage(installed, sourceProfile);
        return installed;
    }

    public InstalledPetPackage AddInstallationAsNewInstance(Guid installationId)
    {
        EnsureSettingsWritingEnabled();
        InstalledPetPackage installed = PetLibrary.GetInstallation(installationId);
        AppSettings updatedSettings = ActivePetSettingsEditor.AddPetInstance(
            CurrentSettings,
            new PetBehaviorKey.Installed(installed.InstallationId));
        CommitSettingsAndSynchronize(updatedSettings, selectedPetChanged: true);
        return installed;
    }

    public InstalledPetPackage AddInstallationCopyAsNewInstance(
        Guid installationId,
        BehaviorProfile sourceProfile,
        OverlaySettings sourceOverlay)
    {
        ArgumentNullException.ThrowIfNull(sourceProfile);
        ArgumentNullException.ThrowIfNull(sourceOverlay);
        EnsureSettingsWritingEnabled();
        InstalledPetPackage installed = PetLibrary.GetInstallation(installationId);
        AppSettings updatedSettings = ActivePetSettingsEditor.AddPetInstance(
            CurrentSettings,
            new PetBehaviorKey.Installed(installed.InstallationId),
            sourceProfile,
            sourceOverlay);
        CommitSettingsAndSynchronize(updatedSettings, selectedPetChanged: true);
        return installed;
    }

    public InstalledPetPackage DuplicateSelectedPet(string displayName)
    {
        EnsureSettingsWritingEnabled();
        LoadedPetPackage package = ActivePackage
            ?? throw new InvalidOperationException("사본을 만들 내 펫을 찾을 수 없습니다.");
        BehaviorProfile sourceProfile = ActiveBehaviorProfile;
        OverlaySettings sourceOverlay = CurrentSettings.SelectedPetInstance?.Overlay
            ?? OverlaySettings.Default;
        InstalledPetPackage copied = PetEditor.CreateEditableCopy(
            package,
            package.PackageRootPath,
            displayName);
        try
        {
            return AddInstallationCopyAsNewInstance(
                copied.InstallationId,
                sourceProfile,
                sourceOverlay);
        }
        catch (Exception addException)
        {
            try
            {
                PetLibrary.RemoveInstallation(copied.InstallationId);
            }
            catch (Exception cleanupException)
            {
                throw new InvalidOperationException(
                    $"펫 사본을 추가하지 못했고 생성한 콘텐츠 정리도 필요합니다: {copied.InstallationId:D}",
                    new AggregateException(addException, cleanupException));
            }
            throw;
        }
    }

    public async Task<InstalledPetPackage> EditSelectedPetAsync(
        Func<InstalledPetPackage, Task<InstalledPetPackage>> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        EnsureSettingsWritingEnabled();
        ActivePetInstance selected = CurrentSettings.SelectedPetInstance
            ?? throw new InvalidOperationException("편집할 내 펫을 찾을 수 없습니다.");
        LoadedPetPackage sourcePackage = ResolvePackage(selected.PetKey);
        InstalledPetPackage editableSource;
        bool createdCopy = false;
        if (selected.PetKey is PetBehaviorKey.Installed installedKey &&
            CurrentSettings.ActivePetInstances.Count(value =>
                value.PetKey == selected.PetKey) == 1)
        {
            editableSource = PetLibrary.GetInstallation(installedKey.InstallationId);
        }
        else
        {
            editableSource = PetEditor.CreateEditableCopy(
                sourcePackage,
                sourcePackage.PackageRootPath,
                sourcePackage.Manifest.DisplayName);
            createdCopy = true;
        }

        try
        {
            InstalledPetPackage edited = await edit(editableSource);
            if (createdCopy)
            {
                var petKey = new PetBehaviorKey.Installed(edited.InstallationId);
                AppSettings updated = ActivePetSettingsEditor.ReassignPetKeepingIdentity(
                    CurrentSettings,
                    selected.InstanceId,
                    petKey);
                CommitSettingsAndSynchronize(updated, selectedPetChanged: true);
            }
            else
            {
                _instanceManager?.InvalidateInstance(selected.InstanceId);
                SynchronizePetInstances();
                SettingsStateChanged?.Invoke(this, EventArgs.Empty);
                SelectedPetInstanceChanged?.Invoke(this, EventArgs.Empty);
            }
            return edited;
        }
        catch (Exception editException)
        {
            if (createdCopy)
            {
                try
                {
                    PetLibrary.RemoveInstallation(editableSource.InstallationId);
                }
                catch (Exception cleanupException)
                {
                    throw new InvalidOperationException(
                        $"펫 편집을 완료하지 못했고 생성한 콘텐츠 정리도 필요합니다: {editableSource.InstallationId:D}",
                        new AggregateException(editException, cleanupException));
                }
            }
            throw;
        }
    }

    private static PetSpeechSettings WithoutBehaviorTriggeredSpeech(
        PetSpeechSettings source) => source with
    {
        Phrases = source.Phrases
            .Where(phrase => phrase.Trigger is PetSpeechTrigger.Periodic)
            .ToArray(),
    };

    public void ActivateBundledPet()
    {
        EnsureSettingsWritingEnabled();
        ActivateBuiltInPet();
    }

    public void PreviewOverlaySettings(OverlaySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        CurrentSettings = CurrentSettings.WithSelectedOverlay(settings);
        SynchronizePetInstances();
    }

    public void SaveOverlaySettings(OverlaySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        EnsureSettingsWritingEnabled();
        AppSettings next = CurrentSettings.WithSelectedOverlay(settings);
        CurrentSettings = next;
        SynchronizePetInstances();
        RefreshNotificationArea();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        _settingsPersistence.SaveLatest();
    }

    public void PersistCurrentSettings()
    {
        EnsureSettingsWritingEnabled();
        _settingsPersistence.SaveLatest();
    }

    public void SaveGlobalMovementBoundary(GlobalMovementBoundarySettings boundary)
    {
        EnsureSettingsWritingEnabled();
        CurrentSettings = CurrentSettings with { GlobalMovementBoundary = boundary };
        SynchronizePetInstances();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        _settingsPersistence.SaveLatest();
    }

    public bool RetryCurrentSettingsSave()
    {
        if (!SettingsStore.IsWritingEnabled)
        {
            return false;
        }
        return _settingsPersistence.Retry();
    }

    public void SetUserPresentation(PetPresentation presentation)
    {
        EnsureSettingsWritingEnabled();
        AppSettings next = CurrentSettings.WithSelectedPresentation(presentation);
        CurrentSettings = next;
        SynchronizePetInstances();
        RefreshNotificationArea();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        _settingsPersistence.SaveLatest();
    }

    public void SelectPetInstance(Guid instanceId)
    {
        EnsureSettingsWritingEnabled();
        if (CurrentSettings.SelectedPetInstanceId == instanceId)
        {
            return;
        }
        CurrentSettings = ActivePetSettingsEditor.Select(CurrentSettings, instanceId);
        if (SafeStartRecovery is null)
        {
            _instanceManager?.SelectInstance(instanceId);
            Overlay = _instanceManager?.SelectedContext?.Overlay;
            RefreshNotificationArea();
        }
        SelectedPetInstanceChanged?.Invoke(this, EventArgs.Empty);
        ScheduleSelectedPetSave();
    }

    public void AddSamePetInstance(bool copiesSelectedSettings)
    {
        EnsureSettingsWritingEnabled();
        CurrentSettings = ActivePetSettingsEditor.AddSamePet(
            CurrentSettings,
            copiesSelectedSettings);
        SynchronizePetInstances();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        _settingsPersistence.SaveLatest();
    }

    public void RenamePetInstance(Guid instanceId, string? nickname)
    {
        EnsureSettingsWritingEnabled();
        CurrentSettings = ActivePetSettingsEditor.Rename(CurrentSettings, instanceId, nickname);
        SynchronizePetInstances();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        _settingsPersistence.SaveLatest();
    }

    public void DeletePetCompletely(Guid instanceId)
    {
        EnsureSettingsWritingEnabled();
        ActivePetInstance removing = CurrentSettings.ActivePetInstances.FirstOrDefault(value =>
            value.InstanceId == instanceId)
            ?? throw new ArgumentException("삭제할 내 펫을 찾을 수 없습니다.", nameof(instanceId));
        if (removing.PetKey is PetBehaviorKey.BuiltIn &&
            CurrentSettings.ActivePetInstances.Count(value =>
                value.PetKey is PetBehaviorKey.BuiltIn) <= 1)
        {
            throw new InvalidOperationException("기본 몽글이는 최소 한 마리 남겨야 합니다.");
        }

        AppSettings previous = CurrentSettings;
        AppSettings updated = ActivePetSettingsEditor.Remove(previous, instanceId);
        Guid? installationToRemove = removing.PetKey is PetBehaviorKey.Installed installed &&
            !updated.ActivePetInstances.Any(value => value.PetKey == removing.PetKey)
                ? installed.InstallationId
                : null;
        SettingsStore.Save(updated);
        if (installationToRemove is Guid installationId)
        {
            try
            {
                string removedRoot = PetLibrary.GetInstallation(installationId).RootPath;
                PetLibrary.RemoveInstallation(installationId);
                PetImageSurfaceCache.InvalidateDirectory(removedRoot);
                PetFrameAlphaMaskLoader.InvalidateDirectory(removedRoot);
            }
            catch (Exception removalException)
            {
                try
                {
                    SettingsStore.Save(previous);
                }
                catch (Exception rollbackException)
                {
                    throw new InvalidOperationException(
                        "펫 콘텐츠 삭제와 설정 복원에 모두 실패했습니다.",
                        new AggregateException(removalException, rollbackException));
                }
                throw new InvalidOperationException(
                    "펫 콘텐츠를 삭제하지 못해 기존 내 펫 설정을 복원했습니다.",
                    removalException);
            }
        }
        CurrentSettings = updated;
        SynchronizePetInstances();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        SelectedPetInstanceChanged?.Invoke(this, EventArgs.Empty);
    }

    public void MovePetInstance(Guid instanceId, int targetIndex)
    {
        EnsureSettingsWritingEnabled();
        CurrentSettings = ActivePetSettingsEditor.Move(CurrentSettings, instanceId, targetIndex);
        SynchronizePetInstances();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        _settingsPersistence.SaveLatest();
    }

    public void SetAllPetPresentations(PetPresentation presentation)
    {
        EnsureSettingsWritingEnabled();
        CurrentSettings = ActivePetSettingsEditor.SetAllPresentations(
            CurrentSettings,
            presentation);
        SynchronizePetInstances();
        RefreshNotificationArea();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        _settingsPersistence.SaveLatest();
    }

    public void ToggleAllPetsPaused()
    {
        _instanceManager?.SetPaused(!AreAllPetsPaused);
        RefreshNotificationArea();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void TogglePetPaused(Guid instanceId)
    {
        _instanceManager?.ToggleInstancePaused(instanceId);
        RefreshNotificationArea();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ResumeSafeStart(bool excludesLastRestoredInstance)
    {
        if (SafeStartRecovery is not { } recovery)
        {
            return;
        }
        SafeStartRecovery = null;
        _restoreJournal?.Complete();
        _sessionExcludedInstanceIds.Clear();
        if (excludesLastRestoredInstance && recovery.InstanceId != Guid.Empty)
        {
            _sessionExcludedInstanceIds.Add(recovery.InstanceId);
        }
        SynchronizePetInstances();
        SettingsStatusMessage = _sessionExcludedInstanceIds.Count == 0
            ? "활성 펫 복원을 다시 시작했습니다."
            : "마지막 복원 펫을 제외하고 시작했습니다.";
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RestorePetInstance(Guid instanceId)
    {
        if (!CurrentSettings.ActivePetInstances.Any(instance => instance.InstanceId == instanceId))
        {
            throw new ArgumentException("복원할 활성 펫이 없습니다.", nameof(instanceId));
        }
        if (SafeStartRecovery is not null)
        {
            _sessionExcludedInstanceIds.Clear();
            foreach (ActivePetInstance instance in CurrentSettings.ActivePetInstances)
            {
                if (instance.InstanceId != instanceId)
                {
                    _sessionExcludedInstanceIds.Add(instance.InstanceId);
                }
            }
            SafeStartRecovery = null;
            _restoreJournal?.Complete();
        }
        else
        {
            _sessionExcludedInstanceIds.Remove(instanceId);
        }
        CurrentSettings = ActivePetSettingsEditor.Select(CurrentSettings, instanceId);
        SynchronizePetInstances();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        _settingsPersistence.SaveLatest();
    }

    public string PetDisplayName(PetBehaviorKey key) => key switch
    {
        PetBehaviorKey.BuiltIn => "몽글이",
        PetBehaviorKey.Installed installed =>
            PetLibrary.GetInstallation(installed.InstallationId).Package.Manifest.DisplayName,
        _ => "알 수 없는 펫",
    };

    internal LoadedPetPackage PetPackage(Guid instanceId, PetBehaviorKey key) =>
        _instanceManager?.PackageFor(instanceId) ?? ResolvePackage(key);

    public void ShowSettings()
    {
        if (_window is not MainWindow mainWindow)
        {
            return;
        }

        mainWindow.ShowAndActivate();
    }

    public void BringPetToCurrentScreen()
    {
        EnsureSettingsWritingEnabled();
        if (_instanceManager is not { SelectedInstanceId: Guid instanceId })
        {
            throw new InvalidOperationException("이동할 펫 오버레이가 없습니다.");
        }
        OverlaySettings nextOverlay = _instanceManager.BringToCurrentScreen(instanceId);
        AppSettings next = ActivePetSettingsEditor.SetOverlay(
            CurrentSettings,
            instanceId,
            nextOverlay);
        CurrentSettings = next;
        SynchronizePetInstances();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        _settingsPersistence.SaveLatest();
    }

    internal bool CanInstallUpdate()
    {
        if (_isQuitting || !_isRuntimeInitialized || !SettingsStore.IsWritingEnabled ||
            PetExportCoordinator.State.Status == PetPackageExportCoordinatorStatus.Running ||
            _window is not MainWindow window || !window.PrepareForUpdate()) return false;
        FlushSelectedPetSave();
        return SettingsSaveFailureMessage == null;
    }

    public void QuitApplication()
    {
        if (_isQuitting)
        {
            return;
        }

        _isQuitting = true;
        Updates?.Dispose();
        FlushSelectedPetSave();
        if (_window is MainWindow mainWindow)
        {
            mainWindow.PrepareForShutdown();
        }
        if (_notificationArea is not null)
        {
            _notificationArea.ErrorOccurred -= NotificationArea_ErrorOccurred;
            _notificationArea.Dispose();
            _notificationArea = null;
        }
        _resourceMonitor?.Dispose();
        _resourceMonitor = null;
        if (_instanceManager is not null)
        {
            _instanceManager.OverlayChanged -= InstanceManager_OverlayChanged;
            _instanceManager.Dispose();
            _instanceManager = null;
        }
        if (_appInstance is not null)
        {
            _appInstance.Activated -= AppInstance_Activated;
            _appInstance.UnregisterKey();
            _appInstance = null;
        }
        Window? window = _window;
        _window = null;
        if (window is not null)
        {
            // Let queued XAML input and value-change work drain before Exit while
            // still guaranteeing that notification-area quit terminates the
            // process after the final window closes.
            bool exitQueued = _dispatcherQueue?.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                Exit) == true;
            window.Close();
            if (!exitQueued)
            {
                Exit();
            }
        }
        else
        {
            Exit();
        }
    }

    public void SaveBehaviorSelection(
        StationaryBehaviorMode mode,
        string? stationarySequenceId,
        IReadOnlyList<string>? randomSequenceIds = null)
    {
        EnsureSettingsWritingEnabled();
        BehaviorProfile current = ActiveBehaviorProfile;
        string? resolvedStationary = stationarySequenceId;
        if (mode == StationaryBehaviorMode.Fixed &&
            resolvedStationary is not null &&
            !current.Sequences.Any(sequence =>
                string.Equals(sequence.Id, resolvedStationary, StringComparison.Ordinal)))
        {
            resolvedStationary = null;
        }

        BehaviorProfile updated = current with
        {
            StationaryBehaviorMode = mode,
            StationarySequenceId = resolvedStationary,
            RandomSequenceIds = (randomSequenceIds ?? current.RandomSequences)
                .Where(id => current.Sequences.Any(sequence => string.Equals(
                    sequence.Id,
                    id,
                    StringComparison.Ordinal)))
                .Distinct(StringComparer.Ordinal)
                .ToArray(),
        };
        SaveBehaviorProfile(updated);
    }

    public void SaveBehaviorProfile(BehaviorProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        EnsureSettingsWritingEnabled();
        if (profile.PetKey != BehaviorProfileDefaults.KeyForInstallation(ActiveInstallationId))
        {
            throw new AppSettingsException(
                AppSettingsError.InvalidSettings,
                "현재 펫과 다른 행동 프로필은 편집할 수 없습니다.");
        }

        AppSettings next = CurrentSettings.WithSelectedBehaviorProfile(profile);
        CurrentSettings = next;
        SynchronizePetInstances();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        _settingsPersistence.SaveLatest();
    }

    public void SaveBehaviorProfileTransactionally(BehaviorProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        EnsureSettingsWritingEnabled();
        if (profile.PetKey != BehaviorProfileDefaults.KeyForInstallation(ActiveInstallationId))
        {
            throw new AppSettingsException(
                AppSettingsError.InvalidSettings,
                "현재 펫과 다른 행동 프로필은 편집할 수 없습니다.");
        }

        AppSettings next = CurrentSettings.WithSelectedBehaviorProfile(profile);
        SettingsStore.Save(next);
        CurrentSettings = next;
        SynchronizePetInstances();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ReplaceActiveMotionReferences(string motionId, string? replacementMotionId) =>
        SaveBehaviorProfile(BehaviorProfileMotionReferences.Replacing(
            ActiveBehaviorProfile,
            motionId,
            replacementMotionId));

    public string RemoveInstallation(Guid installationId)
    {
        EnsureSettingsWritingEnabled();
        InstalledPetPackage removing = PetLibrary.GetInstallation(installationId);
        PetBehaviorKey removedKey = new PetBehaviorKey.Installed(installationId);
        CurrentSettings = ActivePetSettingsEditor.ReplaceAllPetReferences(
            CurrentSettings,
            removedKey,
            PetBehaviorKey.BuiltInKey);
        PetLibrary.RemoveInstallation(installationId);
        SettingsStore.Save(CurrentSettings);
        SynchronizePetInstances();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);

        return $"'{removing.Package.Manifest.DisplayName}' 설치를 삭제했습니다.";
    }

    private void InitializeOverlay()
    {
        try
        {
            AppSettingsLoadResult loadResult = SettingsStore.Load();
            SettingsLoadResult = loadResult;
            CurrentSettings = loadResult.Settings ?? AppSettings.Default;
            AppSettings upgradedSettings =
                BuiltInBehaviorProfileDefaults.UpgradeLegacyNeutralProfiles(CurrentSettings);
            if (upgradedSettings != CurrentSettings && SettingsStore.IsWritingEnabled)
            {
                CurrentSettings = upgradedSettings;
                SettingsStore.Save(CurrentSettings);
            }
            AppSettings recoveredSettings = ActivePetSettingsEditor.RecoverUnreferencedInstallations(
                CurrentSettings,
                PetLibrary.GetInstalledPackages().Select(value => value.InstallationId));
            if (recoveredSettings != CurrentSettings && SettingsStore.IsWritingEnabled)
            {
                CurrentSettings = recoveredSettings;
                SettingsStore.Save(CurrentSettings);
            }
            SettingsStatusMessage = loadResult.Issues.Count == 0
                ? null
                : string.Join(" ", loadResult.Issues);

            string settingsDirectory = Path.GetDirectoryName(SettingsStore.SettingsPath)
                ?? throw new InvalidOperationException("설정 폴더를 확인할 수 없습니다.");
            _restoreJournal = new PetRestoreJournal(
                Path.Combine(settingsDirectory, "pet-restore-journal.json"));
            SafeStartRecovery = _restoreJournal.Load();
            _instanceManager = new PetInstanceManager(
                ResolvePackage,
                _monitorPlacement,
                _restoreJournal);
            _instanceManager.OverlayChanged += InstanceManager_OverlayChanged;
            if (SafeStartRecovery is null)
            {
                SynchronizePetInstances();
            }
            else
            {
                SettingsStatusMessage = "이전 실행이 펫 복원 중 종료되어 안전 시작으로 열었습니다.";
            }
            _resourceMonitor = new PetResourceMonitor(() =>
                _instanceManager?.Snapshots ?? []);
            _resourceMonitor.WarningChanged += ResourceMonitor_WarningChanged;
            _resourceMonitor.Start();
        }
        catch (Exception exception)
        {
            OverlayInitializationError = exception.Message;
        }
    }

    private void ActivateInstalledPackage(
        InstalledPetPackage installed,
        BehaviorProfile? sourceProfile = null)
    {
        Guid instanceId = CurrentSettings.SelectedPetInstanceId;
        var petKey = new PetBehaviorKey.Installed(installed.InstallationId);
        CurrentSettings = sourceProfile is null
            ? ActivePetSettingsEditor.ReplacePet(
                CurrentSettings,
                instanceId,
                petKey)
            : ActivePetSettingsEditor.ReplacePetCopyingProfile(
                CurrentSettings,
                instanceId,
                petKey,
                sourceProfile);
        SettingsStore.Save(CurrentSettings);
        _instanceManager?.InvalidateInstance(instanceId);
        SynchronizePetInstances();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ActivateBuiltInPet()
    {
        Guid instanceId = CurrentSettings.SelectedPetInstanceId;
        CurrentSettings = ActivePetSettingsEditor.ReplacePet(
            CurrentSettings,
            instanceId,
            PetBehaviorKey.BuiltInKey);
        SettingsStore.Save(CurrentSettings);
        _instanceManager?.InvalidateInstance(instanceId);
        SynchronizePetInstances();
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private LoadedPetPackage LoadBuiltInMongle() =>
        new PetPackageLoader().LoadDirectory(BuiltInMonglePath);

    private void InitializeNotificationArea()
    {
        try
        {
            _notificationArea = new WindowsNotificationAreaIcon(
                NotificationAreaState,
                Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"),
                HandleNotificationAreaCommand,
                IsQaMode ? null : HandleProtocolUri,
                isolationKey: _qaDataRoot);
            _notificationArea.ErrorOccurred += NotificationArea_ErrorOccurred;
        }
        catch (Exception exception)
        {
            NotificationAreaInitializationError = exception.Message;
            SettingsStatusMessage = exception.Message;
        }
    }

    private NotificationAreaState NotificationAreaState => new(
        ActivePetSnapshots.Select(snapshot =>
        {
            ActivePetInstance? instance = CurrentSettings.ActivePetInstances.FirstOrDefault(value =>
                value.InstanceId == snapshot.InstanceId);
            return new NotificationAreaPetState(
                snapshot.InstanceId,
                snapshot.DisplayName,
                snapshot.Presentation == PetPresentation.Awake,
                instance?.Overlay.ClickThrough ?? false,
                snapshot.InstanceId == CurrentSettings.SelectedPetInstanceId);
        }).ToList(),
        AreAllPetsPaused,
        ResourceWarning is not null,
        SafeStartRecovery is not null,
        Updates?.Release?.Number,
        Updates?.Required == true);

    private void RefreshNotificationArea()
    {
        try
        {
            _notificationArea?.Update(NotificationAreaState);
        }
        catch (Exception exception)
        {
            NotificationArea_ErrorOccurred(
                this,
                new NotificationAreaErrorEventArgs(exception));
        }
    }

    private void HandleNotificationAreaCommand(NotificationAreaMenuItem item)
    {
        NotificationAreaCommand command = item.Command
            ?? throw new ArgumentException("notification area 명령이 없습니다.", nameof(item));
        Guid? instanceId = item.InstanceId;
        switch (command)
        {
            case NotificationAreaCommand.WakeAllPets:
                SetAllPetPresentations(PetPresentation.Awake);
                break;
            case NotificationAreaCommand.TuckAwayAllPets:
                SetAllPetPresentations(PetPresentation.TuckedAway);
                break;
            case NotificationAreaCommand.ToggleAllPetsPaused:
                ToggleAllPetsPaused();
                break;
            case NotificationAreaCommand.SelectPet:
                SelectPetInstance(RequiredInstanceId(instanceId));
                ShowSettings();
                break;
            case NotificationAreaCommand.TogglePetAwake:
                Guid presentationInstanceId = RequiredInstanceId(instanceId);
                ActivePetInstance presentationInstance = CurrentSettings.ActivePetInstances.Single(value =>
                    value.InstanceId == presentationInstanceId);
                CurrentSettings = ActivePetSettingsEditor.SetPresentation(
                    CurrentSettings,
                    presentationInstanceId,
                    presentationInstance.Presentation == PetPresentation.Awake
                        ? PetPresentation.TuckedAway
                        : PetPresentation.Awake);
                SynchronizePetInstances();
                SettingsStateChanged?.Invoke(this, EventArgs.Empty);
                _settingsPersistence.SaveLatest();
                break;
            case NotificationAreaCommand.ToggleClickThrough:
                Guid clickInstanceId = RequiredInstanceId(instanceId);
                ActivePetInstance clickInstance = CurrentSettings.ActivePetInstances.Single(value =>
                    value.InstanceId == clickInstanceId);
                CurrentSettings = ActivePetSettingsEditor.SetOverlay(
                    CurrentSettings,
                    clickInstanceId,
                    clickInstance.Overlay with
                {
                    ClickThrough = !clickInstance.Overlay.ClickThrough,
                });
                SynchronizePetInstances();
                SettingsStateChanged?.Invoke(this, EventArgs.Empty);
                _settingsPersistence.SaveLatest();
                break;
            case NotificationAreaCommand.BringPetToCurrentScreen:
                Guid bringInstanceId = RequiredInstanceId(instanceId);
                OverlaySettings overlay = _instanceManager?.BringToCurrentScreen(bringInstanceId)
                    ?? throw new InvalidOperationException("활성 펫 런타임을 찾지 못했습니다.");
                CurrentSettings = ActivePetSettingsEditor.SetOverlay(
                    CurrentSettings,
                    bringInstanceId,
                    overlay);
                SynchronizePetInstances();
                _settingsPersistence.SaveLatest();
                break;
            case NotificationAreaCommand.OpenSettings:
                // TrackPopupMenu owns foreground activation until its native
                // callback returns. Defer the WinUI activation so the settings
                // HWND can become the actual foreground window afterwards.
                if (!Microsoft.UI.Dispatching.DispatcherQueue
                    .GetForCurrentThread()
                    .TryEnqueue(ShowSettings))
                {
                    ShowSettings();
                }
                break;
            case NotificationAreaCommand.ShowUpdate:
                _dispatcherQueue?.TryEnqueue(() => Updates?.Show());
                break;
            case NotificationAreaCommand.InstallerQuit:
                _dispatcherQueue?.TryEnqueue(() =>
                {
                    if (CanInstallUpdate()) QuitApplication();
                });
                break;
            case NotificationAreaCommand.Quit:
                // The command originates in the notification area's native
                // window procedure. Defer teardown until that procedure has
                // returned so Dispose does not destroy its own HWND mid-call.
                if (!Microsoft.UI.Dispatching.DispatcherQueue
                    .GetForCurrentThread()
                    .TryEnqueue(QuitApplication))
                {
                    throw new InvalidOperationException(
                        "앱 종료 작업을 UI 큐에 예약하지 못했습니다.");
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(command), command, null);
        }
    }

    private Guid RequiredInstanceId(Guid? instanceId) => instanceId is Guid id && id != Guid.Empty
        ? id
        : CurrentSettings.SelectedPetInstanceId;

    private void NotificationArea_ErrorOccurred(
        object? sender,
        NotificationAreaErrorEventArgs e)
    {
        SettingsStatusMessage = e.Exception.Message;
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private long? ResolveLegacyMotionCycleMilliseconds(
        Guid? selectedInstallationId,
        string motionId)
    {
        LoadedPetPackage package = LoadBuiltInMongle();
        if (selectedInstallationId is Guid installationId)
        {
            try
            {
                package = PetLibrary.GetInstallation(installationId).Package;
            }
            catch (PetLibraryException)
            {
                return null;
            }
        }

        string resolvedMotionId = string.Equals(
            motionId,
            "__monglepet_current_pet_default__",
            StringComparison.Ordinal)
            ? package.DefaultMotionId
            : motionId;
        PetPackageMotion? motion = package.Manifest.Motions.FirstOrDefault(value =>
            string.Equals(value.Id, resolvedMotionId, StringComparison.Ordinal));
        if (motion is null || motion.Frames.Count == 0)
        {
            return null;
        }

        try
        {
            long total = motion.Frames.Sum(frame => checked((long)frame.DurationMs));
            return total > 0 ? total : null;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    private bool CanResolveLegacyPetDefinition(Guid? selectedInstallationId)
    {
        if (selectedInstallationId is null)
        {
            return true;
        }

        try
        {
            PetLibrary.GetInstallation(selectedInstallationId.Value);
            return true;
        }
        catch (PetLibraryException)
        {
            return false;
        }
    }

    private LoadedPetPackage ResolvePackage(PetBehaviorKey key) => key switch
    {
        PetBehaviorKey.BuiltIn => LoadBuiltInMongle(),
        PetBehaviorKey.Installed installed =>
            PetLibrary.GetInstallation(installed.InstallationId).Package,
        _ => throw new InvalidOperationException("지원하지 않는 펫 식별자입니다."),
    };

    private void ScheduleSelectedPetSave()
    {
        if (_selectionSaveTimer is null)
        {
            Microsoft.UI.Dispatching.DispatcherQueue dispatcher =
                Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            _selectionSaveTimer = dispatcher.CreateTimer();
            _selectionSaveTimer.IsRepeating = false;
            _selectionSaveTimer.Interval = TimeSpan.FromMilliseconds(180);
            _selectionSaveTimer.Tick += SelectionSaveTimer_Tick;
        }

        _selectionSaveTimer.Stop();
        _selectionSaveTimer.Start();
    }

    private void SelectionSaveTimer_Tick(
        Microsoft.UI.Dispatching.DispatcherQueueTimer sender,
        object args)
    {
        sender.Stop();
        try
        {
            _settingsPersistence.SaveLatest();
        }
        catch (Exception exception)
        {
            SettingsStatusMessage = $"선택한 펫을 저장하지 못했습니다. {exception.Message}";
            SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void FlushSelectedPetSave()
    {
        if (_selectionSaveTimer?.IsRunning != true)
        {
            return;
        }

        _selectionSaveTimer.Stop();
        try
        {
            _settingsPersistence.SaveLatest();
        }
        catch
        {
            // The app is already closing; the previous atomic settings file remains valid.
        }
    }

    private void SynchronizePetInstances(ISet<Guid>? excludedInstanceIds = null)
    {
        if (_instanceManager is null || SafeStartRecovery is not null)
        {
            return;
        }
        var excluded = new HashSet<Guid>(_sessionExcludedInstanceIds);
        if (excludedInstanceIds is not null)
        {
            excluded.UnionWith(excludedInstanceIds);
        }
        _instanceManager.Synchronize(CurrentSettings, excluded);
        Overlay = _instanceManager.SelectedContext?.Overlay;
        if (_instanceManager.RestoreIssues.Count > 0)
        {
            SettingsStatusMessage = string.Join(
                " ",
                _instanceManager.RestoreIssues.Select(issue =>
                    $"펫 {issue.InstanceId:D} 복원 실패: {issue.Message}"));
        }
        RefreshNotificationArea();
    }

    private void InstanceManager_OverlayChanged(
        object? sender,
        PetOverlayChangedEventArgs e)
    {
        try
        {
            if (!SettingsStore.IsWritingEnabled)
            {
                return;
            }
            CurrentSettings = ActivePetSettingsEditor.SetOverlay(
                CurrentSettings,
                e.InstanceId,
                e.Overlay);
            _settingsPersistence.SaveLatest();
        }
        catch (Exception exception)
        {
            SettingsStatusMessage = $"펫 위치를 저장하지 못했습니다: {exception.Message}";
            SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ResourceMonitor_WarningChanged(object? sender, EventArgs e)
    {
        RefreshNotificationArea();
    }

    private void SettingsPersistence_FailureChanged(object? sender, EventArgs e) =>
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);

    private string BuiltInMonglePath => Path.Combine(
        AppContext.BaseDirectory,
        "BuiltInPets",
        "Mongle.monglepet");

    private void EnsureSettingsWritingEnabled()
    {
        if (!SettingsStore.IsWritingEnabled)
        {
            throw new AppSettingsException(
                AppSettingsError.WritingDisabled,
                "보호 중인 설정 schema가 있어 펫 라이브러리 변경을 저장할 수 없습니다.");
        }
    }

    private void CommitSettingsAndSynchronize(
        AppSettings updated,
        bool selectedPetChanged)
    {
        AppSettings previous = CurrentSettings;
        SettingsStore.Save(updated);
        try
        {
            CurrentSettings = updated;
            SynchronizePetInstances();
        }
        catch (Exception applyException)
        {
            try
            {
                SettingsStore.Save(previous);
                CurrentSettings = previous;
                SynchronizePetInstances();
            }
            catch (Exception rollbackException)
            {
                throw new InvalidOperationException(
                    "내 펫 설정 적용과 이전 설정 복원에 모두 실패했습니다.",
                    new AggregateException(applyException, rollbackException));
            }
            throw;
        }
        SettingsStateChanged?.Invoke(this, EventArgs.Empty);
        if (selectedPetChanged)
        {
            SelectedPetInstanceChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void TryRemoveInstallation(Guid installationId)
    {
        try
        {
            PetLibrary.RemoveInstallation(installationId);
        }
        catch (PetLibraryException)
        {
        }
    }

}
