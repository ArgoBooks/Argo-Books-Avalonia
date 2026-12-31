using System.Collections.ObjectModel;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the application header.
/// </summary>
public partial class HeaderViewModel : ViewModelBase
{
    // A little longer than the toast's 0.3 second slide-out in AppShell.axaml, so it is cleared once off screen.
    private const int ToastSlideOutMs = 350;

    private const int SaveIndicatorShownMs = 3000;

    // The indicators' opacity transition in Header.axaml.
    private const int SaveIndicatorFadeMs = 300;

    #region Page Title

    [ObservableProperty]
    private string? _pageTitle = "Dashboard";

    [ObservableProperty]
    private string? _pageSubtitle;

    [ObservableProperty]
    private bool _showPageTitle = true;

    #endregion

    #region Search

    [ObservableProperty]
    private string? _searchQuery;

    [ObservableProperty]
    private string _searchPlaceholder = "Search transactions, customers, products...";

    [ObservableProperty]
    private bool _showSearch = true;

    [ObservableProperty]
    private bool _showSearchHint = true;

    #endregion

    #region Buttons Visibility

    [ObservableProperty]
    private bool _showQuickActions = true;

    [ObservableProperty]
    private bool _showHelp = true;

    [ObservableProperty]
    private bool _showNotifications = true;

    [ObservableProperty]
    private bool _showSettings = true;

    #endregion

    #region Plan Status

    [ObservableProperty]
    private bool _hasPremium;

    /// <summary>
    /// Gets whether to show the upgrade button (only when user doesn't have Premium).
    /// </summary>
    public bool ShowUpgrade => !HasPremium;

    partial void OnHasPremiumChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowUpgrade));
        OnPropertyChanged(nameof(ShowTrial));
        OnPropertyChanged(nameof(ShowPartner));
    }

    /// <summary>The partner organisation the Premium came through, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PartnerText))]
    [NotifyPropertyChangedFor(nameof(ShowPartner))]
    private string? _partnerName;

    /// <summary>The line naming the partner the Premium came through, shown where the upgrade button would be.</summary>
    public string? PartnerText => PartnerName == null ? null : "Premium through {0}".TranslateFormat(PartnerName);

    public bool ShowPartner => HasPremium && PartnerName != null;

    /// <summary>How long the Premium trial has left, shown beside the upgrade button while it runs.</summary>
    [ObservableProperty]
    private string? _trialText;

    public bool ShowTrial => !HasPremium && TrialText != null;

    partial void OnTrialTextChanged(string? value) => OnPropertyChanged(nameof(ShowTrial));

    /// <summary>Reads the trial's end date again, after the website has been asked or the plan has changed.</summary>
    public void RefreshTrial()
    {
        var days = PremiumTrialService.DaysLeft(App.SettingsService?.GlobalSettings.PremiumTrialEndsUtc, App.PremiumTrialNowUtc);
        TrialText = days switch
        {
            0 => null,
            1 => "Premium trial: 1 day left".Translate(),
            _ => "Premium trial: {0} days left".TranslateFormat(days)
        };
    }

    #endregion

    #region Notifications

    [ObservableProperty]
    private bool _hasUnreadNotifications;

    [ObservableProperty]
    private int _unreadNotificationCount;

    [ObservableProperty]
    private bool _showNotificationCount = true;

    /// <summary>
    /// List of notifications.
    /// </summary>
    public ObservableCollection<NotificationItem> Notifications { get; } = [];

    #endregion

    #region Notification Toast

    [ObservableProperty]
    private bool _showNotificationToast;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToastTitle))]
    [NotifyPropertyChangedFor(nameof(ToastMessage))]
    [NotifyPropertyChangedFor(nameof(ToastType))]
    [NotifyPropertyChangedFor(nameof(ToastAccentBrush))]
    [NotifyPropertyChangedFor(nameof(ToastIconBgBrush))]
    [NotifyPropertyChangedFor(nameof(ToastHasAction))]
    private NotificationItem? _toastNotification;

    /// <summary>Whether clicking the toast does something, which gives it the hand cursor.</summary>
    public bool ToastHasAction => ToastNotification?.OnClick != null;

    /// <summary>
    /// Pre-resolved title for the toast popup. Returns empty when no toast is active,
    /// so the binding never has to traverse a null ToastNotification.
    /// </summary>
    public string ToastTitle => ToastNotification?.Title ?? string.Empty;

    /// <summary>
    /// Pre-resolved message for the toast popup.
    /// </summary>
    public string ToastMessage => ToastNotification?.Message ?? string.Empty;

    /// <summary>
    /// Pre-resolved type for the toast popup. Drives which type icon is shown.
    /// Falls back to System when no toast is active so bindings never traverse null.
    /// </summary>
    public NotificationType ToastType => ToastNotification?.Type ?? NotificationType.System;

    /// <summary>
    /// Pre-resolved accent brush (solid type color) for the toast's left rail and icon glyph.
    /// Returns Transparent when no toast is active.
    /// </summary>
    public IBrush ToastAccentBrush => ToastNotification != null
        ? NotificationTypeConverters.BrushFor(ToastNotification.Type)
        : Brushes.Transparent;

    /// <summary>
    /// Pre-resolved soft tint brush for the toast's icon chip background.
    /// Returns Transparent when no toast is active.
    /// </summary>
    public IBrush ToastIconBgBrush => ToastNotification != null
        ? NotificationTypeConverters.IconTintBrushFor(ToastNotification.Type)
        : Brushes.Transparent;

    private CancellationTokenSource? _toastCancellationTokenSource;
    private CancellationTokenSource? _savedFeedbackCts;

    #endregion

    #region Save State

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUnsavedMarker))]
    private bool _hasUnsavedChanges;

    /// <summary>Whether the asterisk beside Save shows, which stays hidden while a change that saves itself is on its way to the file.</summary>
    public bool ShowUnsavedMarker => HasUnsavedChanges && !App.UnsavedMarkerHeld;

    /// <summary>Redraws the asterisk after <see cref="App.UnsavedMarkerHeld"/> changes.</summary>
    public void RefreshUnsavedMarker() => OnPropertyChanged(nameof(ShowUnsavedMarker));

    [ObservableProperty]
    private bool _showSavingIndicator;

    [ObservableProperty]
    private bool _showSavedIndicator;

    [ObservableProperty]
    private double _savedIndicatorOpacity;

    [ObservableProperty]
    private bool _showNoChangesIndicator;

    [ObservableProperty]
    private double _noChangesIndicatorOpacity;

    #endregion

    #region Unsaved Changes Reminder

    [ObservableProperty]
    private bool _showUnsavedChangesReminder;

    private DispatcherTimer? _unsavedChangesReminderTimer;

    /// <summary>
    /// Called when HasUnsavedChanges changes. Starts or stops the reminder timer.
    /// </summary>
    partial void OnHasUnsavedChangesChanged(bool value)
    {
        if (value)
        {
            StartUnsavedChangesReminderTimer();
        }
        else
        {
            // Stop the timer and hide the reminder when changes are saved
            StopUnsavedChangesReminderTimer();
            ShowUnsavedChangesReminder = false;
        }
    }

    /// <summary>
    /// Starts the unsaved changes reminder timer based on settings.
    /// </summary>
    private void StartUnsavedChangesReminderTimer()
    {
        if (App.CompanyManager?.IsSampleCompany == true)
            return;

        var settings = App.CompanyManager?.CompanyData?.Settings.Notifications;
        if (settings == null || !settings.UnsavedChangesReminder)
            return;

        StopUnsavedChangesReminderTimer();

        var minutes = Math.Max(1, settings.UnsavedChangesReminderMinutes);
        _unsavedChangesReminderTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(minutes)
        };
        _unsavedChangesReminderTimer.Tick += (_, _) =>
        {
            // Only show if still has unsaved changes and setting is still enabled
            var currentSettings = App.CompanyManager?.CompanyData?.Settings.Notifications;
            if (HasUnsavedChanges && currentSettings?.UnsavedChangesReminder == true &&
                App.CompanyManager?.IsSampleCompany != true)
            {
                ShowUnsavedChangesReminder = true;
            }
            _unsavedChangesReminderTimer?.Stop();
        };
        _unsavedChangesReminderTimer.Start();
    }

    /// <summary>
    /// Stops the unsaved changes reminder timer.
    /// </summary>
    private void StopUnsavedChangesReminderTimer()
    {
        _unsavedChangesReminderTimer?.Stop();
        _unsavedChangesReminderTimer = null;
    }

    /// <summary>
    /// Dismisses the unsaved changes reminder banner and restarts the timer.
    /// </summary>
    [RelayCommand]
    private void DismissUnsavedChangesReminder()
    {
        ShowUnsavedChangesReminder = false;
        // Restart the timer so the banner will appear again after the configured interval
        if (HasUnsavedChanges)
        {
            StartUnsavedChangesReminderTimer();
        }
    }

    /// <summary>
    /// Restarts the unsaved changes reminder timer with current settings.
    /// Call this when the reminder settings change.
    /// </summary>
    public void RestartUnsavedChangesReminderTimer()
    {
        if (HasUnsavedChanges)
        {
            ShowUnsavedChangesReminder = false;
            StartUnsavedChangesReminderTimer();
        }
    }

    #endregion

    #region Undo/Redo

    /// <summary>
    /// The undo/redo button group view model.
    /// </summary>
    public UndoRedoButtonGroupViewModel UndoRedoViewModel { get; } = new();

    /// <summary>
    /// The shared undo/redo manager for the application.
    /// </summary>
    public static Services.UndoRedoManager SharedUndoRedoManager { get; } = new();

    #endregion

    /// <summary>
    /// Default constructor for design-time.
    /// </summary>
    public HeaderViewModel() : this(null)
    {
        // Design-time defaults
        PageTitle = "Dashboard";
        HasUnreadNotifications = true;
        UnreadNotificationCount = 3;
    }

    /// <summary>
    /// Constructor with dependency injection.
    /// </summary>
    /// <param name="navigationService">Navigation service.</param>
    public HeaderViewModel(INavigationService? navigationService)
    {
        UndoRedoViewModel.SetUndoRedoManager(SharedUndoRedoManager);

        // Sync HasUnsavedChanges with undo/redo state
        SharedUndoRedoManager.StateChanged += (_, _) =>
        {
            HasUnsavedChanges = App.HasUnsavedCompanyChanges;
        };

        // Initialize with the current undo/redo state (should be at saved state initially)
        HasUnsavedChanges = App.HasUnsavedCompanyChanges;

        Services.LanguageService.Instance.LanguageChanged += (_, _) => OnPropertyChanged(nameof(PartnerText));
    }

    #region Commands

    /// <summary>
    /// Opens the quick actions panel.
    /// </summary>
    [RelayCommand]
    private void OpenQuickActions()
    {
        OpenQuickActionsRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Opens the file menu.
    /// </summary>
    [RelayCommand]
    private void OpenFileMenu()
    {
        OpenFileMenuRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Opens the help panel.
    /// </summary>
    [RelayCommand]
    private void OpenHelp()
    {
        OpenHelpRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Opens the Refer a friend window.</summary>
    [RelayCommand]
    private void OpenReferFriend()
    {
        OpenReferFriendRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Opens the notifications panel.
    /// </summary>
    [RelayCommand]
    private void OpenNotifications()
    {
        // Opening the panel supersedes the toast popup, so hide it.
        HideToast();
        OpenNotificationsRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Opens the settings modal.
    /// </summary>
    [RelayCommand]
    private void OpenSettings()
    {
        OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Saves the current company file.
    /// </summary>
    [RelayCommand]
    private void Save()
    {
        if (HasUnsavedChanges)
            ShowSavingIndicator = true;
        SaveRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Opens the version history modal.
    /// </summary>
    [RelayCommand]
    private void OpenHistory()
    {
        OpenHistoryRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Opens the upgrade dialog.
    /// </summary>
    [RelayCommand]
    private void OpenUpgrade()
    {
        OpenUpgradeRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Event raised when quick actions panel should be opened.
    /// </summary>
    public event EventHandler? OpenQuickActionsRequested;

    /// <summary>
    /// Event raised when notifications panel should be opened.
    /// </summary>
    public event EventHandler? OpenNotificationsRequested;

    /// <summary>
    /// Event raised when file menu should be opened.
    /// </summary>
    public event EventHandler? OpenFileMenuRequested;

    /// <summary>
    /// Event raised when help panel should be opened.
    /// </summary>
    public event EventHandler? OpenHelpRequested;

    /// <summary>
    /// Event raised when upgrade modal should be opened.
    /// </summary>
    public event EventHandler? OpenUpgradeRequested;

    /// <summary>Event raised when the Refer a friend window should be opened.</summary>
    public event EventHandler? OpenReferFriendRequested;

    /// <summary>
    /// Event raised when settings modal should be opened.
    /// </summary>
    public event EventHandler? OpenSettingsRequested;

    /// <summary>
    /// Event raised when save is requested.
    /// </summary>
    public event EventHandler? SaveRequested;

    /// <summary>
    /// Event raised when version history modal should be opened.
    /// </summary>
    public event EventHandler? OpenHistoryRequested;

    /// <summary>
    /// Event raised when a search key is pressed (for Quick Actions navigation).
    /// </summary>
    public event EventHandler<SearchKeyAction>? SearchKeyPressed;

    /// <summary>
    /// Raises the SearchKeyPressed event.
    /// </summary>
    public void OnSearchKeyPressed(SearchKeyAction action)
    {
        SearchKeyPressed?.Invoke(this, action);
    }

    #endregion

    #region Public Methods

    /// <summary>
    /// Sets the current page title.
    /// </summary>
    /// <param name="title">Page title.</param>
    /// <param name="subtitle">Optional subtitle.</param>
    public void SetPageTitle(string? title, string? subtitle = null)
    {
        PageTitle = title;
        PageSubtitle = subtitle;
    }

    /// <summary>
    /// Adds a notification and shows a toast popup for 10 seconds.
    /// </summary>
    /// <param name="notification">Notification to add.</param>
    public void AddNotification(NotificationItem notification)
    {
        Notifications.Insert(0, notification);
        if (!notification.IsRead)
        {
            UnreadNotificationCount++;
            HasUnreadNotifications = true;
        }

        ShowToast(notification);
    }

    /// <summary>
    /// Shows a toast popup for the given notification. Auto-dismisses after 10 seconds.
    /// </summary>
    private async void ShowToast(NotificationItem notification)
    {
        try
        {
            // Cancel and dispose any existing toast timer
            _toastCancellationTokenSource?.Cancel();
            _toastCancellationTokenSource?.Dispose();
            var cts = new CancellationTokenSource();
            _toastCancellationTokenSource = cts;

            ToastNotification = notification;
            ShowNotificationToast = true;

            try
            {
                await Task.Delay(10000, cts.Token);
                // Auto-dismiss: leave notification as unread
                ShowNotificationToast = false;
                // Delay clearing so the slide-out animation finishes
                await Task.Delay(ToastSlideOutMs, CancellationToken.None);
                ToastNotification = null;
            }
            catch (TaskCanceledException)
            {
                // Toast was dismissed manually, do nothing
            }
            finally
            {
                cts.Dispose();
                if (_toastCancellationTokenSource == cts)
                    _toastCancellationTokenSource = null;
            }
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "ShowToast");
        }
    }

    /// <summary>
    /// Dismisses the notification toast and marks the notification as read.
    /// </summary>
    [RelayCommand]
    private async Task DismissNotificationToastAsync()
    {
        _toastCancellationTokenSource?.Cancel();
        _toastCancellationTokenSource?.Dispose();
        _toastCancellationTokenSource = null;

        if (ToastNotification is { IsRead: false } notification)
        {
            notification.IsRead = true;
            UnreadNotificationCount = Math.Max(0, UnreadNotificationCount - 1);
            HasUnreadNotifications = UnreadNotificationCount > 0;
        }

        ShowNotificationToast = false;
        // Delay clearing so the slide-out animation finishes
        await Task.Delay(ToastSlideOutMs);
        // Leave the current toast alone if a new one arrived during the animation.
        if (!ShowNotificationToast)
            ToastNotification = null;
    }

    /// <summary>Does what clicking the same notification in the panel does, and closes the toast.</summary>
    [RelayCommand]
    private async Task OpenNotificationToastAsync()
    {
        var action = ToastNotification?.OnClick;
        if (action == null)
            return;

        var dismissing = DismissNotificationToastAsync();
        action();
        await dismissing;
    }

    /// <summary>
    /// Hides the toast popup without changing the notification's read state.
    /// Used when another surface (such as the notifications panel) supersedes it.
    /// </summary>
    private async void HideToast()
    {
        if (!ShowNotificationToast)
            return;

        _toastCancellationTokenSource?.Cancel();
        _toastCancellationTokenSource?.Dispose();
        _toastCancellationTokenSource = null;

        ShowNotificationToast = false;
        // Delay clearing so the slide-out animation finishes
        await Task.Delay(ToastSlideOutMs, CancellationToken.None);
        // Leave the current toast alone if a new one arrived during the animation.
        if (!ShowNotificationToast)
            ToastNotification = null;
    }

    /// <summary>
    /// Marks all notifications as read.
    /// </summary>
    public void MarkAllNotificationsAsRead()
    {
        foreach (var notification in Notifications)
        {
            notification.IsRead = true;
        }
        UnreadNotificationCount = 0;
        HasUnreadNotifications = false;
    }

    /// <summary>
    /// Clears all notifications.
    /// </summary>
    public void ClearNotifications()
    {
        Notifications.Clear();
        UnreadNotificationCount = 0;
        HasUnreadNotifications = false;
        HideToast();
    }

    /// <summary>
    /// Shows the appropriate feedback when save is clicked.
    /// Shows "Saved" if there were changes, or "No changes found" if there were none.
    /// </summary>
    public async void ShowSavedFeedback(bool forceSaved = false)
    {
        try
        {
            ShowSavingIndicator = false;

            // Cancel any previous feedback animation
            _savedFeedbackCts?.Cancel();
            _savedFeedbackCts?.Dispose();
            var cts = new CancellationTokenSource();
            _savedFeedbackCts = cts;

            if (HasUnsavedChanges || forceSaved)
            {
                // There were changes (or Save As) - show "Saved"
                ShowNoChangesIndicator = false;
                HasUnsavedChanges = false;
                ShowSavedIndicator = true;
                SavedIndicatorOpacity = 1.0;

                await Task.Delay(SaveIndicatorShownMs, cts.Token);
                SavedIndicatorOpacity = 0;
                await Task.Delay(SaveIndicatorFadeMs, cts.Token);
                ShowSavedIndicator = false;
            }
            else
            {
                // No changes - show "No changes found"
                ShowSavedIndicator = false;
                ShowNoChangesIndicator = true;
                NoChangesIndicatorOpacity = 1.0;

                await Task.Delay(SaveIndicatorShownMs, cts.Token);
                NoChangesIndicatorOpacity = 0;
                await Task.Delay(SaveIndicatorFadeMs, cts.Token);
                ShowNoChangesIndicator = false;
            }
        }
        catch (TaskCanceledException)
        {
            // Superseded by a newer call, do nothing
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "ShowSavedFeedback");
        }
        finally
        {
            _savedFeedbackCts = null;
        }
    }

    #endregion
}

/// <summary>
/// Represents a notification item.
/// </summary>
public class NotificationItem : ObservableObject
{
    /// <summary>
    /// Unique identifier.
    /// </summary>
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>
    /// Notification title.
    /// </summary>
    public string? Title { get; set; }

    /// <summary>
    /// Notification message.
    /// </summary>
    public string? Message { get; set; }

    /// <summary>
    /// When the notification was created.
    /// </summary>
    public DateTime Timestamp { get; set; } = DateTime.Now;

    /// <summary>
    /// Notification type for styling.
    /// </summary>
    public NotificationType Type { get; set; }

    /// <summary>
    /// Optional action run when the notification is clicked (e.g. navigate to the related page).
    /// </summary>
    public Action? OnClick { get; set; }

    /// <summary>
    /// Whether the notification has been read.
    /// </summary>
    public bool IsRead
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>
    /// Whether this is the last notification in the list.
    /// </summary>
    public bool IsLast
    {
        get;
        set => SetProperty(ref field, value);
    }

}

/// <summary>
/// Types of notifications.
/// </summary>
public enum NotificationType
{
    /// <summary>
    /// Informational notification.
    /// </summary>
    Info,

    /// <summary>
    /// Success notification.
    /// </summary>
    Success,

    /// <summary>
    /// Warning notification.
    /// </summary>
    Warning,

    /// <summary>
    /// System/update notification.
    /// </summary>
    System
}

/// <summary>
/// Keyboard actions for search navigation.
/// </summary>
public enum SearchKeyAction
{
    /// <summary>
    /// Escape key pressed - close panel.
    /// </summary>
    Escape,

    /// <summary>
    /// Up arrow key pressed - move selection up.
    /// </summary>
    Up,

    /// <summary>
    /// Down arrow key pressed - move selection down.
    /// </summary>
    Down,

    /// <summary>
    /// Enter key pressed - execute selection.
    /// </summary>
    Enter
}
