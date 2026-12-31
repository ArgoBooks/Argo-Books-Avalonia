using System.Collections.ObjectModel;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.Accountant;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The accountant opens a client's copy: who it is from, its dates, its password and what may be changed in it.</summary>
public sealed partial class OpenAccountantCopyModalViewModel : ViewModelBase
{
    private readonly Func<bool> _hasLicence;
    private readonly Func<string, string, Task> _openCopy;
    private readonly Func<string, Task<string?>> _recallPassword;
    private readonly Action<string, string?> _keepPassword;
    private readonly Action _join;
    private string? _path;

    /// <param name="hasLicence">Whether the accountant licence is on this computer; without it the window offers the free sign-up instead.</param>
    /// <param name="openCopy">Opens the copy at a path with a password, throwing <see cref="AccountantFileException"/> when it cannot.</param>
    /// <param name="recallPassword">The password remembered for a copy's file, or null.</param>
    /// <param name="rememberPassword">Keeps the password for a copy's file on this computer, or forgets it when null.</param>
    /// <param name="join">Opens the sign-up for Argo Books for Accountants.</param>
    public OpenAccountantCopyModalViewModel(Func<bool>? hasLicence = null, Func<string, string, Task>? openCopy = null,
        Func<string, Task<string?>>? recallPassword = null, Action<string, string?>? rememberPassword = null, Action? join = null)
    {
        _hasLicence = hasLicence ?? (() => App.AccountantMode?.IsActive == true);
        _openCopy = openCopy ?? App.OpenAccountantCopyWithPasswordAsync;
        _recallPassword = recallPassword ?? App.RecallCopyPasswordAsync;
        _keepPassword = rememberPassword ?? App.RememberCopyPassword;
        _join = join ?? (() => App.OpenAccountantSignUp());
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClientInitial))]
    private string _clientName = string.Empty;

    public string ClientInitial => AccountantCopyText.Initial(ClientName);

    [ObservableProperty]
    private string _fromText = string.Empty;

    [ObservableProperty]
    private string _fileText = string.Empty;

    public ObservableCollection<AccountantFact> Facts { get; } = [];

    public ObservableCollection<AccountantRule> Rules { get; } = [];

    [ObservableProperty]
    private string _passwordLabel = string.Empty;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private bool _rememberPassword = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLicence))]
    private bool _needsLicence;

    public bool HasLicence => !NeedsLicence;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCopyCommand))]
    private bool _isBusy;

    private string _owner = string.Empty;

    partial void OnPasswordChanged(string value) => Error = null;

    /// <summary>Reads the copy's clear header and shows the window, with the remembered password filled in when there is one.</summary>
    /// <exception cref="AccountantFileException">The file is not an accountant's copy, or a newer Argo Books made it.</exception>
    public async Task ShowAsync(string path)
    {
        var header = await AccountantCopyService.ReadCopyHeaderAsync(path);
        _path = path;
        _owner = string.IsNullOrWhiteSpace(header.OwnerName) ? header.CompanyName : header.OwnerName!;
        ClientName = header.CompanyName;
        FromText = "From {0} · made on {1}".TranslateFormat(_owner, DateFormatService.Format(header.MadeAt.ToLocalTime()));
        FileText = "{0} · {1}".TranslateFormat(Path.GetFileName(path), Utilities.FileSizeText.Format(SizeOf(path)));
        PasswordLabel = "The password {0} chose for this copy".TranslateFormat(_owner);

        var dividing = DateFormatService.Format(header.DividingDate);
        Facts.Clear();
        Facts.Add(new AccountantFact("You can change records up to".Translate(), dividing));
        Facts.Add(new AccountantFact("Records".Translate(), header.ReceiptCount > 0
            ? "{0}, with {1} receipts".TranslateFormat(header.RecordCount.ToString("N0"), header.ReceiptCount.ToString("N0"))
            : header.RecordCount.ToString("N0")));
        Facts.Add(new AccountantFact("{0}'s plan".TranslateFormat(_owner), AccountantCopyText.Plan(header.Plan)));

        Rules.Clear();
        Rules.Add(new AccountantRule("Add, change and delete expenses, sales, payments, assets, loans and owner money dated up to {0}".TranslateFormat(dividing), true));
        Rules.Add(new AccountantRule("Fix categories and tax codes, and mark sales tax returns as filed".Translate(), true));
        Rules.Add(new AccountantRule("Add and change customers, suppliers and products".Translate(), true));
        Rules.Add(new AccountantRule("Records after {0}, pay runs and the lines of sent invoices are read only".TranslateFormat(dividing), false));
        Rules.Add(new AccountantRule("Emails, the payment portal, bank feeds and the phone app are off in a copy".Translate(), false));

        NeedsLicence = !_hasLicence();
        Error = null;
        Password = string.Empty;
        RememberPassword = true;
        IsOpen = true;

        if (!NeedsLicence && await _recallPassword(path) is { Length: > 0 } remembered && _path == path)
            Password = remembered;
    }

    private static long SizeOf(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    private bool CanOpen() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenCopy()
    {
        if (_path is not { } path)
            return;
        if (string.IsNullOrEmpty(Password))
        {
            Error = "Enter the password {0} gave you for this copy.".TranslateFormat(_owner);
            return;
        }

        IsBusy = true;
        try
        {
            await _openCopy(path, Password);
            _keepPassword(path, RememberPassword ? Password : null);
            Password = string.Empty;
            IsOpen = false;
        }
        catch (AccountantFileException ex)
        {
            Error = AccountantCopyText.CopyError(ex.Error, _owner);
        }
        catch (OperationCanceledException)
        {
            // The owner chose to stay in the company that was open, so the window stays for another try.
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Join()
    {
        IsOpen = false;
        _join();
    }

    [RelayCommand]
    private void Close()
    {
        if (IsBusy)
            return;
        Password = string.Empty;
        IsOpen = false;
    }
}
