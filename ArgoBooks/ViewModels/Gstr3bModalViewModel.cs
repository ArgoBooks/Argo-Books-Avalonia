using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The GSTR-3B window (screen S20): each table as the portal lays it out with the records behind its lines, the payment in section 49's order, the upload file and a PDF.</summary>
public partial class Gstr3bModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private readonly SalesTaxRulesService _rules;
    private readonly Func<bool> _hasPremium;
    private readonly Func<Gstr1SaveRequest, Task<string?>> _pickFile;
    private readonly Action<string> _openUpgrade;
    private readonly Action<GstReturnEntry> _markFiled;
    private GstReturnEntry? _entry;

    public Gstr3bModalViewModel() : this(() => App.CompanyManager?.CompanyData, SalesTaxRulesService.Shared, () => App.HasPremiumFeatures)
    {
    }

    /// <param name="pickFile">Asks where to save a file and gives back its full path, or null when the owner cancels.</param>
    /// <param name="markFiled">Opens the window that records the filing and its payment.</param>
    public Gstr3bModalViewModel(Func<CompanyData?> data, SalesTaxRulesService rules, Func<bool>? hasPremium = null,
        Func<Gstr1SaveRequest, Task<string?>>? pickFile = null, Action<string>? openUpgrade = null, Action<GstReturnEntry>? markFiled = null)
    {
        _data = data;
        _rules = rules;
        _hasPremium = hasPremium ?? (() => true);
        _pickFile = pickFile ?? PickWithStorageAsync;
        _openUpgrade = openUpgrade ?? App.OpenUpgradeModal;
        _markFiled = markFiled ?? (entry => App.GstFileModalViewModel?.Open(entry));
    }

    /// <summary>The return as worked out when the window opened.</summary>
    public Gstr3bReturn? Return { get; private set; }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _subtitle = "";

    /// <summary>The return's tables, each a <see cref="GstFormCard"/>, then the payment as a <see cref="GstPaymentCard"/>.</summary>
    public ObservableCollection<object> Cards { get; } = [];

    [ObservableProperty]
    private string _resultLabel = "";

    [ObservableProperty]
    private string _resultAmount = "";

    [ObservableProperty]
    private string _resultDetail = "";

    public ObservableCollection<GstStep> Steps { get; } = [];

    [ObservableProperty]
    private bool _canDownloadFile;

    /// <summary>The upload file is Premium, so without it the button carries a lock and opens the upgrade window.</summary>
    [ObservableProperty]
    private bool _showsPremiumLock;

    [ObservableProperty]
    private bool _canMarkFiled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _message = "";

    [ObservableProperty]
    private bool _messageIsError;

    public bool HasMessage => Message.Length > 0;

    public void Open(GstReturnEntry entry)
    {
        if (_data() is not { } data)
            return;

        _entry = entry;
        Show(Gstr3b.Build(new GstReturnQuery(data, entry.Registration, entry.Return, _rules)), entry, data);
        Message = "";
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void MarkAsFiled()
    {
        if (_entry is not { CanMarkFiled: true } entry)
            return;
        IsOpen = false;
        _markFiled(entry);
    }

    private void Show(Gstr3bReturn ret, GstReturnEntry entry, CompanyData data)
    {
        Return = ret;
        var scheduled = entry.Return;
        string period = PeriodName(scheduled);
        string due = scheduled.Due.ToString("d MMMM yyyy", CultureInfo.CurrentCulture);
        Title = "GSTR-3B · {0}".TranslateFormat(period);
        Subtitle = (ret.IsQuarterly
                ? "Quarterly summary and payment. Amounts in ₹ from your books. Due {0}."
                : "Monthly summary and payment. Amounts in ₹ from your books. Due {0}.")
            .TranslateFormat(due);

        Cards.Clear();
        Cards.Add(SalesCard(ret));
        Cards.Add(PlacesCard(ret));
        Cards.Add(CreditCard(ret, scheduled));
        Cards.Add(PurchasesCard(ret, data));
        Cards.Add(InterestCard());
        Cards.Add(PaymentCard(ret));

        var cash = ret.Cash;
        ResultLabel = ret.ToPay > 0 ? "Pay in cash".Translate() : "Nothing to pay in cash".Translate();
        ResultAmount = CurrencyInfo.FormatAmount(ret.ToPay, "INR");
        ResultDetail = "IGST {0} · CGST {1} · SGST {2}".TranslateFormat(Amount(cash.Igst), Amount(cash.Cgst), Amount(cash.Sgst));
        if (ret.PaidAhead != 0)
            ResultDetail += " · " + "{0} already paid by PMT-06".TranslateFormat(Rupees(ret.PaidAhead));

        Steps.Clear();
        var steps = new List<string>();
        if (ret.ToPay > 0)
            steps.Add("Create a challan for these amounts: Services › Payments › Create Challan, and pay it.".Translate());
        steps.Add("Open GSTR-3B for {0}, choose Prepare Offline › Upload, and upload the file.".TranslateFormat(period));
        steps.Add("Check each table matches this window, then Make Payment / Post Credit to Ledger and file with EVC or DSC.".Translate());
        steps.Add(ret.ToPay > 0 ? "Click Mark as filed and enter the ARN and challan.".Translate() : "Click Mark as filed and paste the ARN.".Translate());
        for (int i = 0; i < steps.Count; i++)
            Steps.Add(new GstStep((i + 1).ToString(CultureInfo.CurrentCulture), steps[i]));

        ShowsPremiumLock = !_hasPremium();
        CanDownloadFile = !ret.Pending;
        CanMarkFiled = entry.CanMarkFiled;
    }

    private static string[] TaxHeadings => ["Taxable value".Translate(), "IGST", "CGST", "SGST", "Cess".Translate()];

    private static GstFormCard SalesCard(Gstr3bReturn ret)
    {
        string[] h = TaxHeadings;
        return new GstFormCard
        {
            Number = "3.1", Title = "Tax on sales and reverse-charge purchases".Translate(),
            H1 = h[0], H2 = h[1], H3 = h[2], H4 = h[3], H5 = h[4],
            Lines =
            [
                new GstFormLine
                {
                    Number = "(a)", Label = "Taxable sales".Translate(), IsLocked = true, A1 = Amount(ret.Outward.Taxable),
                    A2 = Amount(ret.Outward.Tax.Igst), A3 = Amount(ret.Outward.Tax.Cgst), A4 = Amount(ret.Outward.Tax.Sgst), A5 = Amount(ret.Outward.Cess)
                },
                new GstFormLine
                {
                    Number = "(b)", Label = "Exports and sales to SEZ units".Translate(), IsLocked = true, A1 = Amount(ret.ZeroRated.Taxable),
                    A2 = Amount(ret.ZeroRated.Tax.Igst), A5 = ret.ZeroRated.Cess != 0 ? Amount(ret.ZeroRated.Cess) : ""
                },
                new GstFormLine { Number = "(c)", Label = "Nil-rated and exempt sales".Translate(), IsLocked = true, A1 = Amount(ret.NilExempt.Taxable) },
                new GstFormLine
                {
                    Number = "(d)", Label = "Purchases where you pay the GST (reverse charge)".Translate(), A1 = Amount(ret.ReverseCharge.Taxable),
                    A2 = Amount(ret.ReverseCharge.Tax.Igst), A3 = Amount(ret.ReverseCharge.Tax.Cgst), A4 = Amount(ret.ReverseCharge.Tax.Sgst),
                    A5 = Amount(ret.ReverseCharge.Cess),
                    Sources = [.. ret.ReverseCharge.Sources.Select(s => new GstFormSource(TitleOf(s), s.Description, Amount(s.Taxable),
                        Cell(s.Tax.Igst), Cell(s.Tax.Cgst), Cell(s.Tax.Sgst), Cell(s.Cess)))]
                },
                new GstFormLine { Number = "(e)", Label = "Non-GST sales".Translate(), IsLocked = true, A1 = Amount(ret.NonGst.Taxable) },
            ],
            Note = "The portal fills these from your GSTR-1 and won't let you change them.".Translate(),
            NoteHasLock = true,
        };
    }

    private static GstFormCard PlacesCard(Gstr3bReturn ret)
    {
        var lines = ret.ToUnregistered.Select(r => new GstFormLine { Label = r.Place.PlaceOfSupply, A1 = Amount(r.Taxable), A2 = Amount(r.Igst) })
            .Concat(ret.ToComposition.Select(r => new GstFormLine
            {
                Label = "{0}, composition dealers".TranslateFormat(r.Place.PlaceOfSupply), A1 = Amount(r.Taxable), A2 = Amount(r.Igst)
            }))
            .ToList();
        if (lines.Count == 0)
            lines.Add(new GstFormLine { Label = "No sales to consumers in other states.".Translate() });

        string[] h = TaxHeadings;
        return new GstFormCard { Number = "3.2", Title = "Sales to consumers in other states (part of 3.1 a)".Translate(), H1 = h[0], H2 = h[1], Lines = lines };
    }

    private static GstFormCard CreditCard(Gstr3bReturn ret, ScheduledReturn scheduled)
    {
        string[] h = TaxHeadings;
        bool cess = ret.AvailableCess != 0 || ret.ReversedCess != 0;
        GstFormLine Line(string number, string label, Gstr3bRow row, bool sources = false, bool total = false) => new()
        {
            Number = number, Label = label, IsTotal = total,
            A2 = Amount(row.Tax.Igst), A3 = Amount(row.Tax.Cgst), A4 = Amount(row.Tax.Sgst), A5 = cess ? Amount(row.Cess) : "",
            Sources = sources ? [.. row.Sources.Select(CreditSource)] : []
        };

        var lines = new List<GstFormLine>();
        if (!ret.ImportGoods.IsEmpty)
            lines.Add(Line("A(1)", "Imported goods".Translate(), ret.ImportGoods, sources: true));
        if (!ret.ImportServices.IsEmpty)
            lines.Add(Line("A(2)", "Services from abroad (from 3.1 d)".Translate(), ret.ImportServices));
        lines.Add(Line("A(3)", "Reverse-charge purchases (from 3.1 d)".Translate(), ret.ReverseChargeCredit));
        if (!ret.FromIsd.IsEmpty)
            lines.Add(Line("A(4)", "From an input service distributor".Translate(), ret.FromIsd, sources: true));
        lines.Add(Line("A(5)", ret.CreditFrom == Gstr3bCreditSource.Gstr2b
            ? "All other credit (from GSTR-2B, matched)".Translate()
            : "All other credit (from your books)".Translate(), ret.OtherCredit, sources: true));

        var takenBack = new Gstr3bRow(0m, ret.Reversed, ret.ReversedCess, [.. ret.Blocked.Sources, .. ret.OtherReversed.Sources]);
        lines.Add(Line("B", "Credit taken back".Translate(), takenBack, sources: true));
        lines.Add(Line("C", "Net credit".Translate(), new Gstr3bRow(0m, ret.NetCredit, ret.NetCess, []), total: true));
        if (!ret.Reclaimed.IsEmpty)
            lines.Add(Line("D(1)", "Credit claimed again after paying the supplier".Translate(), ret.Reclaimed, sources: true));
        lines.Add(Line(ret.Reclaimed.IsEmpty ? "D" : "D(2)", "Credit you can't claim".Translate(), ret.Ineligible, sources: true));

        return new GstFormCard
        {
            Number = "4", Title = "Credit on purchases".Translate(), H2 = h[1], H3 = h[2], H4 = h[3], H5 = cess ? h[4] : "",
            Lines = lines,
            Note = CreditNote(ret, scheduled)
        };
    }

    /// <summary>Where 4A(5) comes from: what the matched GSTR-2B offers and what of it is left out, or that the books stand in for it.</summary>
    private static string CreditNote(Gstr3bReturn ret, ScheduledReturn scheduled)
    {
        if (ret.CreditFrom == Gstr3bCreditSource.Books)
        {
            return "GSTR-2B for {0} isn't imported, so this credit comes from your books. Import it on the purchase matching tab to claim what your suppliers filed."
                .TranslateFormat(PeriodName(scheduled));
        }

        var parts = new List<string>();
        if (ret.NotInBooks > 0)
            parts.Add(ret.NotInBooks == 1 ? "1 document not in your books".Translate() : "{0} documents not in your books".TranslateFormat(ret.NotInBooks));
        if (ret.Differences.Count == 1)
            parts.Add("{0} of difference on {1}".TranslateFormat(Rupees(ret.Differences[0].Amount), ret.Differences[0].Number));
        else if (ret.Differences.Count > 1)
            parts.Add("{0} of difference on {1} documents".TranslateFormat(Rupees(ret.Differences.Sum(d => d.Amount)), ret.Differences.Count));
        if (ret.ClaimedEarlier > 0)
            parts.Add(ret.ClaimedEarlier == 1 ? "1 document claimed in an earlier return".Translate() : "{0} documents claimed in an earlier return".TranslateFormat(ret.ClaimedEarlier));
        if (ret.Rejected > 0)
            parts.Add(ret.Rejected == 1 ? "1 document you're rejecting in IMS".Translate() : "{0} documents you're rejecting in IMS".TranslateFormat(ret.Rejected));

        string offered = Rupees(ret.Offered ?? 0m), claimed = Rupees(ret.CreditClaimed);
        string note = parts.Count switch
        {
            0 => "GSTR-2B offers {0}, and {1} is claimed.".TranslateFormat(offered, claimed),
            1 => "GSTR-2B offers {0}. {1} is claimed, leaving out {2}.".TranslateFormat(offered, claimed, parts[0]),
            _ => "GSTR-2B offers {0}. {1} is claimed: {2}, are left out.".TranslateFormat(offered, claimed,
                "{0}, and {1}".TranslateFormat(string.Join(", ", parts.Take(parts.Count - 1)), parts[^1]))
        };
        return ret.ClaimedLate > 0
            ? note + " " + "{0} of it is from earlier GSTR-2Bs, for purchases added to your books since.".TranslateFormat(Rupees(ret.ClaimedLate))
            : note;
    }

    private static GstFormCard PurchasesCard(Gstr3bReturn ret, CompanyData data)
    {
        string state = ReverseChargePurchases.HomeState(data)?.Name ?? "";
        GstFormLine Line(string label, decimal exempt, decimal nonGst) => new()
        {
            Label = label, A1 = Amount(exempt + nonGst),
            Detail = nonGst != 0 ? "Exempt and nil-rated {0} · non-GST {1}".TranslateFormat(Amount(exempt), Amount(nonGst)) : ""
        };

        return new GstFormCard
        {
            Number = "5", Title = "Exempt, nil-rated and non-GST purchases".Translate(), H1 = "Value".Translate(),
            Lines =
            [
                Line("From other states".Translate(), ret.ExemptInterState, ret.NonGstInterState),
                Line(state.Length > 0 ? "Within {0}".TranslateFormat(state) : "Within your state".Translate(), ret.ExemptIntraState, ret.NonGstIntraState),
            ],
        };
    }

    private static GstFormCard InterestCard()
    {
        var zero = Amount(0m);
        string[] h = TaxHeadings;
        return new GstFormCard
        {
            Number = "5.1", Title = "Interest and late fee".Translate(), H2 = h[1], H3 = h[2], H4 = h[3], H5 = h[4],
            Lines =
            [
                new GstFormLine { Label = "Interest".Translate(), A2 = zero, A3 = zero, A4 = zero, A5 = zero },
                new GstFormLine { Label = "Late fee".Translate(), A3 = zero, A4 = zero },
            ],
            Note = "The portal works these out if you file late.".Translate(),
        };
    }

    private static GstPaymentCard PaymentCard(Gstr3bReturn ret)
    {
        var owed = ret.Owed + ret.OwedOnCredit;
        var cash = ret.Settlement.Cash;
        var reverse = ret.ReverseCharge.Tax;
        string mustBeCash = "must be cash".Translate();
        var lines = new List<GstFormLine>
        {
            new() { Label = "IGST", A1 = Amount(owed.Igst), A2 = Amount(owed.Igst - cash.Igst), A3 = Amount(cash.Igst) },
            new() { Label = "CGST", A1 = Amount(owed.Cgst), A2 = Amount(owed.Cgst - cash.Cgst), A3 = Amount(cash.Cgst) },
            new() { Label = "SGST", A1 = Amount(owed.Sgst), A2 = Amount(owed.Sgst - cash.Sgst), A3 = Amount(cash.Sgst) },
        };
        foreach (var (label, amount) in new[]
                 {
                     ("IGST, reverse charge".Translate(), reverse.Igst), ("CGST, reverse charge".Translate(), reverse.Cgst),
                     ("SGST, reverse charge".Translate(), reverse.Sgst)
                 })
        {
            if (amount != 0)
                lines.Add(new GstFormLine { Label = label, A1 = Amount(amount), A2 = mustBeCash, A3 = Amount(amount) });
        }

        lines.Add(new GstFormLine { Label = "Total".Translate(), IsTotal = true, A1 = Amount(ret.TotalOwed.Total), A2 = Amount(ret.PaidWithCredit), A3 = Amount(ret.CashTotal) });
        if (ret.PaidAhead != 0)
        {
            lines.Add(new GstFormLine { Label = "Paid by PMT-06".Translate(), A3 = Amount(-ret.PaidAhead) });
            lines.Add(new GstFormLine { Label = "Left to pay in cash".Translate(), IsTotal = true, A3 = Amount(ret.ToPay) });
        }

        var note = new StringBuilder("IGST credit pays IGST first, then CGST and SGST. CGST and SGST credit pay their own tax first. Reverse-charge tax is always paid in cash.".Translate());
        if (ret.OpeningCredit.Total != 0)
            note.Append(' ').Append("The credit includes {0} left from earlier returns.".TranslateFormat(Rupees(ret.OpeningCredit.Total)));
        if (ret.Settlement.CreditLeft.Total != 0)
            note.Append(' ').Append("{0} of credit is left for later returns.".TranslateFormat(Rupees(ret.Settlement.CreditLeft.Total)));
        if (ret.Pending)
            note.Append(' ').Append("Some amounts are waiting for an exchange rate, so they count as 0 for now.".Translate());

        return new GstPaymentCard { Number = "6.1", Title = "Paying the tax".Translate(), Lines = lines, Note = note.ToString() };
    }

    private static string TitleOf(Gstr3bSource source) => source.Number.Length > 0 ? $"{source.Number} · {source.Party}" : source.Party;

    private static GstFormSource CreditSource(Gstr3bSource source)
    {
        string note = source.Note switch
        {
            Gstr3bSourceNote.BooksLower => "at your books' lower figure".Translate(),
            Gstr3bSourceNote.Blocked => "credit blocked by section 17(5)".Translate(),
            Gstr3bSourceNote.Unpaid180Days => "unpaid 180 days after the invoice".Translate(),
            Gstr3bSourceNote.PaidAfterReversal => "paid after its credit was taken back".Translate(),
            Gstr3bSourceNote.CreditNote => "credit note".Translate(),
            Gstr3bSourceNote.NotAvailable => "GSTR-2B gives no credit on it".Translate(),
            Gstr3bSourceNote.EarlierGstr2b => "from an earlier GSTR-2B, added to your books since".Translate(),
            _ => ""
        };
        string detail = string.Join(" · ", new[] { ShortDate(source.Date), source.Gstin ?? "", note }.Where(p => p.Length > 0));
        return new GstFormSource(TitleOf(source), detail, "", Cell(source.Tax.Igst), Cell(source.Tax.Cgst), Cell(source.Tax.Sgst), Cell(source.Cess));
    }

    /// <summary>The period as the title gives it: December 2026, or October to December 2026 for a quarter.</summary>
    private static string PeriodName(ScheduledReturn ret)
    {
        var culture = CultureInfo.CurrentCulture;
        return ret.PeriodStart.Month == ret.PeriodEnd.Month && ret.PeriodStart.Year == ret.PeriodEnd.Year
            ? ret.PeriodStart.ToString("MMMM yyyy", culture)
            : "{0} to {1}".TranslateFormat(ret.PeriodStart.ToString("MMMM", culture), ret.PeriodEnd.ToString("MMMM yyyy", culture));
    }

    private static string ShortDate(DateTime date) => date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private static string Amount(decimal amount) => MoneyFormat.Number(amount, "INR");

    private static string Rupees(decimal amount) => CurrencyInfo.FormatAmount(amount, "INR");

    private static string Cell(decimal amount) => amount == 0 ? "" : Amount(amount);

    [RelayCommand]
    private async Task DownloadFileAsync()
    {
        if (Return is not { } ret || !CanDownloadFile)
            return;
        if (!_hasPremium())
        {
            _openUpgrade(Gstr1ModalViewModel.UpgradeSource);
            return;
        }

        string json = Gstr3bFile.Build(ret);
        await SaveAsync(new Gstr1SaveRequest("Save the file for the GST portal".Translate(), Gstr3bFile.FileName(ret), "json", "JSON"),
            path => File.WriteAllTextAsync(path, json, new UTF8Encoding(false)),
            name => "Saved {0}. Upload it on the GST portal.".TranslateFormat(name));
    }

    [RelayCommand]
    private async Task DownloadPdfAsync()
    {
        if (Return is not { } ret || _data() is not { } data)
            return;

        var print = Print(data.Settings.Company.Name);
        await SaveAsync(new Gstr1SaveRequest("Save the return".Translate(), Path.ChangeExtension(Gstr3bFile.FileName(ret), ".pdf"), "pdf", "PDF"), async path =>
        {
            byte[] bytes = await Task.Run(() => SalesTaxFormPdfRenderer.Render(print));
            await File.WriteAllBytesAsync(path, bytes);
        }, saved => "Saved {0}.".TranslateFormat(saved));
    }

    private async Task SaveAsync(Gstr1SaveRequest request, Func<string, Task> write, Func<string, string> saved)
    {
        try
        {
            var path = await _pickFile(request);
            if (path == null)
                return;
            await write(path);
            MessageIsError = false;
            Message = saved(Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.Export, "India.Gstr3b." + request.Extension);
            MessageIsError = true;
            Message = "The file couldn't be saved. Try another folder.".Translate();
        }
    }

    /// <summary>The window as a PDF: each card a section with its columns, then the cash to pay and the notes.</summary>
    public SalesTaxFormPrint Print(string company)
    {
        var sections = new List<SalesTaxFormPrintSection>();
        var notes = new List<string>();
        foreach (var card in Cards)
        {
            if (card is GstFormCard form)
            {
                string[] headings = [form.H1, form.H2, form.H3, form.H4, form.H5];
                var used = Enumerable.Range(0, 5).Where(i => headings[i].Length > 0).ToList();
                IReadOnlyList<string> Pick(params string[] cells) => used.Select(i => cells[i]).ToList();
                sections.Add(new SalesTaxFormPrintSection($"{form.Number} {form.Title}", form.Lines.Select(l =>
                    new SalesTaxFormPrintLine(l.Number, l.Label, "", l.Detail, l.IsTotal,
                        l.Sources.Select(s => new SalesTaxFormPrintSource(s.HasDetail ? $"{s.Title} · {s.Detail}" : s.Title, "") { Columns = Pick(s.A1, s.A2, s.A3, s.A4, s.A5) }).ToList())
                    {
                        Columns = Pick(l.A1, l.A2, l.A3, l.A4, l.A5)
                    }).ToList())
                {
                    Headings = used.Select(i => headings[i]).ToList()
                });
                if (form.HasNote)
                    notes.Add(form.Note);
            }
            else if (card is GstPaymentCard payment)
            {
                sections.Add(new SalesTaxFormPrintSection($"{payment.Number} {payment.Title}", payment.Lines.Select(l =>
                    new SalesTaxFormPrintLine("", l.Label, "", "", l.IsTotal, []) { Columns = [l.A1, l.A2, l.A3] }).ToList())
                {
                    Headings = ["Owed".Translate(), "Paid with credit".Translate(), "Paid in cash".Translate()]
                });
                if (payment.HasNote)
                    notes.Add(payment.Note);
            }
        }

        return new SalesTaxFormPrint(Title, Subtitle, company, sections, ResultLabel, ResultAmount, [ResultDetail, .. notes],
            "Prepared from your books in Argo Books. Argo Books doesn't send this return.".Translate());
    }

    private static async Task<string?> PickWithStorageAsync(Gstr1SaveRequest request)
    {
        if (App.DesktopMainWindow?.StorageProvider is not { } storage)
            return null;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = request.Title,
            SuggestedFileName = request.SuggestedName,
            DefaultExtension = request.Extension,
            FileTypeChoices = [new FilePickerFileType(request.TypeName) { Patterns = ["*." + request.Extension] }],
        });
        return file?.Path.LocalPath;
    }
}
