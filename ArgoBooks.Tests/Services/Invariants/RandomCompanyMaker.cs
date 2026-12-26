using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Mileage;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>A company the maker built from one seed, with the rates its reports are worked out with.</summary>
internal sealed class RandomCompany
{
    public required int Seed { get; init; }
    public required CompanyData Data { get; init; }
    public required ExchangeRateService Rates { get; init; }

    /// <summary>The sales tax rate, as a percentage, the company charges and pays.</summary>
    public required decimal TaxPercent { get; init; }

    public required string Summary { get; init; }
}

/// <summary>
/// Builds a company of about two years from a seed. Every record is made the way the app makes it: through the
/// view models the forms use, or the service the form calls, so the books hold what a person at the keyboard
/// would have produced. The same seed always gives the same company.
/// </summary>
internal static class RandomCompanyMaker
{
    public static readonly DateTime Start = new(2025, 1, 1);
    public static readonly DateTime End = new(2026, 11, 30);

    // Pay runs need a rate table, which exists from 2026 on.
    private static readonly DateTime PayrollStart = new(2026, 2, 1);

    private static readonly ConcurrentDictionary<int, Lazy<Task<RandomCompany>>> Cache = new();

    /// <summary>The company for the seed, built the first time it is asked for.</summary>
    public static Task<RandomCompany> Get(int seed) =>
        Cache.GetOrAdd(seed, s => new Lazy<Task<RandomCompany>>(() => Build(s))).Value;

    private static async Task<RandomCompany> Build(int seed)
    {
        var data = new CompanyData();
        var rates = ReportHelpers.NewRates();
        using var scope = CompanyScope.Enter(data, rates);
        var maker = new Maker(seed, data, rates);
        try
        {
            return await maker.Run();
        }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
        {
            throw new InvalidOperationException($"Seed {seed}: the maker could not build the company: {ex.Message}", ex);
        }
    }

    private sealed class Maker
    {
        private readonly int _seed;
        private readonly CompanyData _data;
        private readonly ExchangeRateService _rates;
        private readonly Random _random;
        private readonly decimal _taxPercent;
        private readonly List<Customer> _customers = [];
        private readonly List<Supplier> _suppliers = [];
        private readonly List<Product> _sellables = [];
        private readonly List<Product> _buyables = [];
        private readonly Dictionary<string, int> _counts = [];

        public Maker(int seed, CompanyData data, ExchangeRateService rates)
        {
            _seed = seed;
            _data = data;
            _rates = rates;
            _random = new Random(seed);
            _taxPercent = _random.Next(3) switch { 0 => 5m, 1 => 13m, _ => 15m };
        }

        private void Count(string what, int by = 1) => _counts[what] = _counts.GetValueOrDefault(what) + by;

        private Exception Refused(string what, string? why = null) =>
            new InvalidOperationException($"the app did not accept {what}{(string.IsNullOrEmpty(why) ? "" : $" ({why})")}, so the maker built something the app could not make");

        #region Random helpers

        private bool Chance(double p) => _random.NextDouble() < p;

        private T Pick<T>(IReadOnlyList<T> items) => items[_random.Next(items.Count)];

        private DateTime DateBetween(DateTime from, DateTime to) =>
            from.Date.AddDays(_random.Next(0, Math.Max(1, (to.Date - from.Date).Days + 1)));

        private decimal Money(int min, int max) =>
            Math.Round(_random.Next(min * 100, max * 100) / 100m, 2);

        private static DateTimeOffset At(DateTime date) => new(date.Date, TimeSpan.Zero);

        private static decimal Round2(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

        private static string Text(decimal amount) => amount.ToString("F2", CultureInfo.CurrentCulture);

        #endregion

        public async Task<RandomCompany> Run()
        {
            SetUpCompany();
            await HoldEveryRate();
            await MakeSales();
            await MakeExpenses();
            await MakeImportedRecords();
            await MakeInvoices();
            await MakeGroupedPayments();
            await MakeReturns();
            await MakeMileage();
            await WarmRates();

            Assert.True(_data.PendingConversions.Count == 0,
                $"Seed {_seed}: {_data.PendingConversions.Count} records are still waiting for an exchange rate, so their reports would read zero.");

            return new RandomCompany
            {
                Seed = _seed,
                Data = _data,
                Rates = _rates,
                TaxPercent = _taxPercent,
                Summary = string.Join(", ", _counts.OrderBy(c => c.Key).Select(c => $"{c.Value} {c.Key}"))
            };
        }

        #region Setup

        private void SetUpCompany()
        {
            var province = _taxPercent switch { 13m => "ON", 15m => "NS", _ => "AB" };
            _data.Settings.Company = new CompanyInfo
            {
                Name = $"Invariant Company {_seed}",
                BusinessType = CompanyInfo.SoleProprietorship,
                Industry = "Technology",
                Email = "owner@example.com",
                Phone = "+1 5551000000",
                Country = "Canada",
                ProvinceState = province,
                SalesTaxFrequency = SalesTaxFrequency.Quarterly
            };
            _data.Settings.AppVersion = AppInfo.VersionNumber;
            _data.Settings.Localization = new LocalizationSettings
            {
                Language = "English",
                Currency = "CAD",
                DateFormat = DateFormats.Default
            };

            var sellCategories = new[] { "Services", "Hardware", "Subscriptions" }
                .Select(n => QuickCreate.EnsureCategory(_data, CategoryType.Revenue, n)!).ToList();
            var buyCategories = new[] { "Supplies", "Rent", "Software", "Travel" }
                .Select(n => QuickCreate.EnsureCategory(_data, CategoryType.Expense, n)!).ToList();

            for (var i = 0; i < _random.Next(4, 9); i++)
                _customers.Add(QuickCreate.EnsureCustomer(_data, $"Customer {i + 1} Ltd")!);
            for (var i = 0; i < _random.Next(3, 6); i++)
                _suppliers.Add(QuickCreate.EnsureSupplier(_data, $"Supplier {i + 1} Inc")!);

            var ids = new IdGenerator(_data);
            for (var i = 0; i < _random.Next(4, 8); i++)
            {
                var product = new Product
                {
                    Id = ids.NextProductId(),
                    Name = $"Sellable {i + 1}",
                    Type = CategoryType.Revenue,
                    ItemType = Chance(0.5) ? "Service" : "Product",
                    CategoryId = Pick(sellCategories).Id,
                    UnitPrice = Money(8, 900),
                    TaxRate = _taxPercent
                };
                _data.Products.Add(product);
                _sellables.Add(product);
            }
            for (var i = 0; i < _random.Next(3, 7); i++)
            {
                var product = new Product
                {
                    Id = ids.NextProductId(),
                    Name = $"Buyable {i + 1}",
                    Type = CategoryType.Expense,
                    ItemType = "Product",
                    CategoryId = Pick(buyCategories).Id,
                    CostPrice = Money(5, 600),
                    UnitPrice = Money(5, 600),
                    SupplierId = Pick(_suppliers).Id,
                    TaxRate = _taxPercent
                };
                _data.Products.Add(product);
                _buyables.Add(product);
            }

            CompanyScope.Undo.Clear();
        }

        #endregion

        #region Sales and expenses

        // A person fills the same form for either: customer or supplier, some lines, the tax, and whether it is paid.
        private void FillLines<TD, TL>(TransactionModalsViewModelBase<TD, TL> vm, IReadOnlyList<Product> products, bool useCost, int lines)
            where TD : class
            where TL : TransactionLineItemBase, new()
        {
            for (var i = 0; i < lines; i++)
            {
                if (i > 0)
                    vm.AddLineItemCommand.Execute(null);
                var product = Pick(products);
                var line = vm.LineItems[i];
                line.SelectedProduct = vm.ProductOptions.First(p => p.Id == product.Id);
                line.Quantity = _random.Next(1, 6);
                line.UnitPrice = Round2((useCost ? product.CostPrice : product.UnitPrice) * (decimal)(0.8 + _random.NextDouble() * 0.5));
            }
        }

        private void FillAmountsAround<TD, TL>(TransactionModalsViewModelBase<TD, TL> vm, bool taxed)
            where TD : class
            where TL : TransactionLineItemBase, new()
        {
            if (Chance(0.2))
                vm.ModalDiscount = Round2(vm.Subtotal * (decimal)(_random.NextDouble() * 0.15));
            if (Chance(0.15))
                vm.ModalShipping = Money(3, 40);
            if (Chance(0.08))
                vm.ModalFee = Money(1, 20);
            vm.ModalTaxAmount = taxed
                ? Round2((vm.Subtotal - vm.ModalDiscount + vm.ModalShipping + vm.ModalFee) * _taxPercent / 100m)
                : 0m;
        }

        private async Task MakeSales()
        {
            var count = _random.Next(22, 36);
            for (var i = 0; i < count; i++)
            {
                var vm = new RevenueModalsViewModel();
                vm.OpenAddModal();
                var date = DateBetween(Start, End);
                vm.ModalDate = At(date);
                var customer = Pick(_customers);
                vm.SelectedCounterparty = vm.CounterpartyOptions.First(o => o.Id == customer.Id);
                vm.ModalPaid = Chance(0.8);
                FillLines(vm, _sellables, useCost: false, _random.Next(1, 4));
                FillAmountsAround(vm, taxed: Chance(0.9));

                var before = _data.Revenues.Count;
                await vm.SaveTransactionCommand.ExecuteAsync(null);
                if (_data.Revenues.Count != before + 1)
                    throw Refused("a sale", vm.ValidationMessage);
                Count("sales");
            }
        }

        private async Task MakeExpenses()
        {
            var count = _random.Next(22, 36);
            for (var i = 0; i < count; i++)
            {
                var vm = new ExpenseModalsViewModel();
                vm.OpenAddModal();
                var date = DateBetween(Start, End);
                vm.ModalDate = At(date);
                var supplier = Pick(_suppliers);
                vm.SelectedCounterparty = vm.CounterpartyOptions.First(o => o.Id == supplier.Id);
                vm.ModalBillPaid = Chance(0.8);
                FillLines(vm, _buyables, useCost: true, _random.Next(1, 4));
                FillAmountsAround(vm, taxed: Chance(0.9));

                var before = _data.Expenses.Count;
                await vm.SaveTransactionCommand.ExecuteAsync(null);
                if (_data.Expenses.Count != before + 1)
                    throw Refused("an expense", vm.ValidationMessage);
                Count("expenses");
            }
        }

        // The forms enter amounts in the company's currency, so US dollar sales and purchases arrive the way an import brings them.
        private async Task MakeImportedRecords()
        {
            for (var i = 0; i < _random.Next(4, 9); i++)
            {
                var date = DateBetween(Start, End);
                var pretax = Money(20, 1500);
                var tax = Round2(pretax * _taxPercent / 100m);
                var rate = await UsdConversion.FetchRateAsync("USD", date) ?? throw Refused("a US dollar rate");

                if (Chance(0.5))
                {
                    var product = Pick(_sellables);
                    var sale = TransactionFactory.CreateRevenue(_data, new TransactionDraft(
                        date, product.Name, pretax + tax, Pick(_customers).Id, "Imported", "USD", product.Id));
                    sale.Amount = sale.Subtotal = sale.UnitPrice = pretax;
                    sale.TaxAmount = tax;
                    sale.TaxRate = _taxPercent;
                    sale.LineItems[0].UnitPrice = pretax;
                    UsdConversion.Apply(_data, sale, rate);
                    _data.Revenues.Add(sale);
                    Count("US dollar sales");
                }
                else
                {
                    var product = Pick(_buyables);
                    var purchase = TransactionFactory.CreateExpense(_data, new TransactionDraft(
                        date, product.Name, pretax + tax, Pick(_suppliers).Id, "Imported", "USD", product.Id));
                    purchase.Amount = purchase.UnitPrice = pretax;
                    purchase.TaxAmount = tax;
                    purchase.TaxRate = _taxPercent;
                    purchase.LineItems[0].UnitPrice = pretax;
                    UsdConversion.Apply(_data, purchase, rate);
                    _data.Expenses.Add(purchase);
                    Count("US dollar expenses");
                }
            }
        }

        #endregion

        #region Invoices

        private async Task MakeInvoices()
        {
            var count = _random.Next(16, 28);
            for (var i = 0; i < count; i++)
            {
                var invoice = await CreateInvoice(DateBetween(Start, End.AddMonths(-1)));
                if (invoice.Status == InvoiceStatus.Draft)
                    continue;

                var fate = _random.Next(100);
                if (fate < 22)
                    continue;
                if (fate < 48)
                    await Pay(invoice, Round2(invoice.Total), invoice.IssueDate.AddDays(_random.Next(0, 40)));
                else if (fate < 62)
                {
                    var first = Round2(invoice.Total * (decimal)(0.2 + _random.NextDouble() * 0.5));
                    await Pay(invoice, first, invoice.IssueDate.AddDays(_random.Next(0, 20)));
                    await Pay(invoice, Round2(invoice.Total) - first, invoice.IssueDate.AddDays(_random.Next(21, 60)));
                }
                else if (fate < 80)
                    await Pay(invoice, Round2(invoice.Total * (decimal)(0.15 + _random.NextDouble() * 0.7)), invoice.IssueDate.AddDays(_random.Next(0, 40)));
                else if (fate < 90)
                    await WriteOff(invoice, partlyPaid: false);
                else
                    await WriteOff(invoice, partlyPaid: true);
            }
        }

        private async Task<Invoice> CreateInvoice(DateTime issued)
        {
            var vm = new InvoiceModalsViewModel();
            vm.OpenCreateModal();

            var customer = Pick(_customers);
            vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == customer.Id);
            var inUsd = Chance(0.25);
            vm.SelectedCurrency = vm.AvailableCurrencies.First(c => c.StartsWith(inUsd ? "USD" : "CAD", StringComparison.Ordinal));
            vm.ModalIssueDate = At(issued);
            vm.ModalDueDate = At(issued.AddDays(30));
            vm.TaxRate = Chance(0.9) ? _taxPercent : 0m;

            var lines = _random.Next(1, 5);
            for (var i = 0; i < lines; i++)
            {
                if (i > 0)
                    vm.AddLineItemCommand.Execute(null);
                var product = Pick(_sellables);
                var line = vm.LineItems[i];
                line.SelectedProduct = vm.ProductOptions.First(p => p.Id == product.Id);
                line.Quantity = _random.Next(1, 6);
                line.UnitPrice = Round2(product.UnitPrice * (decimal)(0.8 + _random.NextDouble() * 0.5));
            }

            if (Chance(0.3))
            {
                vm.DiscountIsPercent = Chance(0.6);
                vm.DiscountAmount = vm.DiscountIsPercent ? _random.Next(2, 20) : Money(2, 40);
            }
            if (Chance(0.2))
                vm.ShippingAmount = Money(5, 50);
            if (Chance(0.15))
            {
                vm.CustomFeeLabel = "Handling";
                vm.CustomFeeIsPercent = Chance(0.5);
                vm.CustomFeeAmount = vm.CustomFeeIsPercent ? _random.Next(1, 6) : Money(2, 20);
            }

            var before = _data.Invoices.Count;
            await vm.SaveAsDraftCommand.ExecuteAsync(null);
            if (_data.Invoices.Count != before + 1)
                throw Refused("an invoice", vm.ValidationMessage);
            Count("invoices");
            var invoice = _data.Invoices[^1];
            if (inUsd)
                Count("US dollar invoices");

            // Most are sent, which is what makes the sale. The send itself emails the customer through the payment portal, so only what it books is done here.
            if (Chance(0.92))
            {
                invoice.Status = InvoiceStatus.Sent;
                invoice.History.Add(new Core.Models.Common.InvoiceHistoryEntry { Action = "Sent", Details = "Invoice sent", Timestamp = DateTime.UtcNow });
                InvoiceSendService.CreateRevenueFromInvoice(invoice, _data);
            }
            else
                Count("draft invoices");
            return invoice;
        }

        private async Task MakeGroupedPayments()
        {
            var owing = _data.Invoices
                .Where(i => i.Status is not (InvoiceStatus.Draft or InvoiceStatus.Pending or InvoiceStatus.Paid or InvoiceStatus.WrittenOff or InvoiceStatus.Cancelled) && i.Balance > 0)
                .GroupBy(i => (i.CustomerId, Currency: i.OriginalCurrency.ToUpperInvariant()))
                .Where(g => g.Count() >= 2)
                .ToList();

            foreach (var group in owing)
            {
                if (!Chance(0.3))
                    continue;

                var oldest = group.OrderBy(i => i.IssueDate).First();
                var vm = new PaymentModalsViewModel { ModalInvoiceId = oldest.Id };
                if (vm.AllocationRows.Count < 2)
                    continue;

                var rows = vm.AllocationRows.ToList();
                var amount = Chance(0.5)
                    ? rows.Sum(r => r.Owes)
                    : Round2(rows[0].Owes + rows[1].Owes * (decimal)(0.1 + _random.NextDouble() * 0.8));
                if (amount <= rows[0].Owes || amount > rows.Sum(r => r.Owes))
                    continue;

                var date = rows.Max(r => r.IssueDate).AddDays(_random.Next(0, 30));
                vm.ModalAmount = Text(amount);
                vm.ModalPaymentMethod = Pick(PaymentMethodExtensions.GetCommonOptions().ToList());
                vm.ModalDate = At(date > End ? End : date);

                var before = _data.Payments.Count;
                await vm.SaveNewPayment();
                var added = _data.Payments.Skip(before).ToList();
                if (added.Count < 2 || added.Any(p => p.GroupId == null))
                    throw Refused("a grouped payment", vm.ModalAllocationError ?? vm.ModalAmountError);
                Count("payments", added.Count);
                Count("grouped payments");
            }
        }

        private async Task Pay(Invoice invoice, decimal amount, DateTime date)
        {
            date = date > End ? End : date;
            if (amount <= 0)
                return;
            var vm = new PaymentModalsViewModel
            {
                ModalInvoiceId = invoice.Id,
                ModalAmount = Text(amount),
                ModalPaymentMethod = Pick(PaymentMethodExtensions.GetCommonOptions().ToList()),
                ModalDate = At(date)
            };
            var before = _data.Payments.Count;
            await vm.SaveNewPayment();
            if (_data.Payments.Count != before + 1)
                throw Refused("a payment");
            Count("payments");
        }

        private async Task WriteOff(Invoice invoice, bool partlyPaid)
        {
            if (partlyPaid)
                await Pay(invoice, Round2(invoice.Total * (decimal)(0.2 + _random.NextDouble() * 0.5)), invoice.IssueDate.AddDays(_random.Next(0, 30)));
            if (!BadDebts.CanWriteOff(invoice))
                return;

            var vm = new InvoiceModalsViewModel();
            vm.OpenWriteOffModal(new InvoiceDisplayItem { Id = invoice.Id }, null);
            vm.WriteOffDate = At(Min(invoice.DueDate.AddDays(_random.Next(20, 120)), End));
            var before = _data.Payments.Count;
            await vm.ConfirmWriteOffCommand.ExecuteAsync(null);
            if (_data.Payments.Count != before + 1)
                throw Refused("a write-off", vm.WriteOffDateError);
            Count("write-offs");
        }

        private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;

        #endregion

        #region Returns

        // Sales come back through the Record return form, which gives a credit note for what the customer still owed and a refund for what they paid.
        private Task MakeReturns()
        {
            var candidates = _data.Revenues
                .Where(r => r.LineItems.Count > 0 && r.Total > 0)
                .OrderBy(r => r.Id, StringComparer.Ordinal)
                .ToList();
            var wanted = _random.Next(3, 8);
            for (var i = 0; i < wanted && candidates.Count > 0; i++)
            {
                var sale = Pick(candidates);
                candidates.Remove(sale);

                var invoice = string.IsNullOrEmpty(sale.InvoiceId) ? null : _data.Invoices.FirstOrDefault(v => v.Id == sale.InvoiceId);
                var latest = new[] { sale.Date }
                    .Concat(_data.Payments.Where(p => invoice != null && p.InvoiceId == invoice.Id).Select(p => p.Date))
                    .Max();
                var date = Min(latest.AddDays(_random.Next(1, 30)), End);

                var vm = new ReturnsModalsViewModel();
                vm.OpenRecordReturnModal(sale, ["Defective"]);
                foreach (var row in vm.ReturnLines)
                    row.Quantity = Chance(0.6) ? row.Line.Remaining : Math.Floor(row.Line.Remaining * (decimal)_random.NextDouble());
                if (vm.ReturnLines.All(r => r.ChosenQuantity <= 0))
                    vm.ReturnLines[0].Quantity = vm.ReturnLines[0].Line.Remaining;
                vm.SelectedRecordReturnReason = "Defective";
                vm.RecordReturnDate = At(date);

                var before = _data.Returns.Count;
                vm.RecordReturnCommand.Execute(null);
                if (_data.Returns.Count != before + 1)
                    throw Refused("a return");
                Count("returns");
            }

            CompanyScope.Undo.Clear();
            return Task.CompletedTask;
        }

        #endregion

        #region Mileage and pay runs

        private async Task MakeMileage()
        {
            CompanyScope.Undo.Clear();
            var ids = new IdGenerator(_data);
            var people = new List<Employee>();
            for (var i = 0; i < _random.Next(1, 3); i++)
            {
                var employee = new Employee
                {
                    Id = ids.NextEmployeeId(),
                    Name = $"Employee {i + 1}",
                    Province = "AB",
                    PayType = PayType.Salary,
                    PayRate = _random.Next(38, 75) * 1000m,
                    PayFrequency = PayFrequency.Biweekly,
                    StartDate = Start
                };
                _data.Employees.Add(employee);
                people.Add(employee);
            }

            var cars = new List<Car>();
            foreach (var person in people)
                cars.Add(new Car { Id = ids.NextCarId(), Name = $"{person.Name}'s car", Kind = CarKind.Personal, OwnerEmployeeId = person.Id, OwnerName = person.Name });
            cars.Add(new Car { Id = ids.NextCarId(), Name = "Pat's car", Kind = CarKind.Personal, OwnerName = "Pat Outsider" });
            cars.Add(new Car { Id = ids.NextCarId(), Name = "Company van", Kind = CarKind.Business });
            foreach (var car in cars)
                _data.Cars.Add(car);

            var date = PayrollStart.AddDays(_random.Next(0, 10));
            var trips = new MileageModalsViewModel();
            var steps = _random.Next(14, 26);
            for (var step = 0; step < steps && date < End; step++)
            {
                switch (_random.Next(100))
                {
                    case < 28:
                        for (var k = _random.Next(1, 5); k > 0; k--)
                            AddTrip(trips, Pick(cars), DateBetween(date.AddDays(-25), date));
                        break;
                    case < 44:
                        PayBackByExpense(date);
                        break;
                    case < 62:
                        RunPayroll(date);
                        date = date.AddDays(14);
                        break;
                    case < 70:
                        await VoidARun();
                        break;
                    case < 76:
                        DeleteAPayBack();
                        break;
                    case < 80:
                        await DeleteATrip(trips);
                        break;
                    case < 90:
                        UndoSome();
                        break;
                    default:
                        for (var k = _random.Next(1, 3); k > 0 && CompanyScope.Undo.CanRedo; k--)
                            CompanyScope.Undo.Redo();
                        break;
                }
                date = date.AddDays(_random.Next(2, 18));
            }

            Count("trips", _data.Trips.Count);
            Count("pay runs", _data.PayRuns.Count);
            CompanyScope.Undo.Clear();
        }

        private void UndoSome()
        {
            for (var k = _random.Next(1, 3); k > 0 && CompanyScope.Undo.CanUndo; k--)
                CompanyScope.Undo.Undo();
        }

        private void AddTrip(MileageModalsViewModel vm, Car car, DateTime date)
        {
            vm.OpenAddModal();
            vm.FormCar = vm.CarOptions.First(o => o.Id == car.Id);
            vm.FormDate = At(date);
            vm.FormWhereTo = $"Client {_random.Next(1, 30)}";
            vm.FormPurpose = "Meeting";
            vm.FormDistanceText = _random.Next(5, 400).ToString(CultureInfo.CurrentCulture);
            var before = _data.Trips.Count;
            vm.SaveFormCommand.Execute(null);
            if (_data.Trips.Count != before + 1)
                throw Refused("a trip", vm.FormDistanceError ?? vm.FormWhereToError);
        }

        private void PayBackByExpense(DateTime date)
        {
            var vm = new MileagePayBackViewModel();
            vm.Open();
            vm.PaymentDate = At(date);
            if (vm.People.Count == 0)
            {
                vm.CloseCommand.Execute(null);
                return;
            }
            var person = Pick(vm.People);
            vm.ChoosePersonCommand.Execute(person);
            var before = _data.Expenses.Count;
            vm.RecordPaymentCommand.Execute(null);
            if (_data.Expenses.Count == before + 1)
                Count("mileage pay backs");
        }

        private void RunPayroll(DateTime date)
        {
            var vm = new PayRunModalsViewModel();
            vm.OpenRunModal();
            vm.PayDate = At(date);
            vm.PeriodStart = At(date.AddDays(-13));
            vm.PeriodEnd = At(date);
            vm.NextCommand.Execute(null);
            if (vm.Step != 2)
            {
                vm.CloseRunModalCommand.Execute(null);
                return;
            }
            foreach (var row in vm.AmountRows.Where(r => r.MileageText.Length > 0 && Chance(0.25)))
                row.IncludeMileage = false;
            vm.NextCommand.Execute(null);
            var before = _data.PayRuns.Count;
            vm.NextCommand.Execute(null);
            if (_data.PayRuns.Count != before + 1)
                throw Refused("a pay run");
            Count("approved pay runs");
        }

        private async Task VoidARun()
        {
            var runs = _data.PayRuns.Where(r => r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId)).ToList();
            if (runs.Count == 0)
                return;
            var run = Pick(runs);
            var page = new PayRunsPageViewModel();
            try
            {
                var item = page.PayRuns.FirstOrDefault(r => r.Id == run.Id);
                if (item is not { CanVoid: true })
                    return;
                await page.VoidRunCommand.ExecuteAsync(item);
                if (run.Status == PayRunStatus.Void)
                    Count("voided pay runs");
            }
            finally
            {
                page.Cleanup();
            }
        }

        private void DeleteAPayBack()
        {
            var paid = _data.Trips.Select(t => t.PaidByExpenseId).Where(id => !string.IsNullOrEmpty(id)).Distinct()
                .Where(id => _data.Expenses.Any(e => e.Id == id)).ToList();
            if (paid.Count == 0)
                return;
            new ExpenseModalsViewModel().DeleteExpense(Pick(paid)!);
            Count("deleted pay backs");
        }

        private async Task DeleteATrip(MileageModalsViewModel vm)
        {
            var owed = _data.Trips.Where(t => !Core.Services.Mileage.MileagePayback.IsPaid(_data, t)).ToList();
            if (owed.Count == 0)
                return;
            await TripDeleter.Delete(vm, Pick(owed));
        }

        #endregion

        // The app holds the rate of every recent day before a person types, so records the forms and services convert from what is held never wait.
        private async Task HoldEveryRate()
        {
            for (var date = Start; date <= End; date = date.AddDays(1))
                await UsdConversion.FetchRateAsync("CAD", date);
        }

        // Reports show every amount in the company's currency, so each date they read needs its rate held first.
        private async Task WarmRates()
        {
            var dates = DisplayCurrency.ReportDates(_data, null)
                .Concat(_data.Inventory.Select(i => i.LastUpdated))
                .Concat(_data.Assets.Select(a => a.PurchaseDate))
                .Append(DateTime.Today)
                .Select(d => d.Date)
                .Distinct();
            foreach (var date in dates)
                await _rates.GetExchangeRateAsync("USD", "CAD", date);
        }
    }
}

/// <summary>Deleting a trip asks for confirmation in a dialog, which is answered here as the user would.</summary>
internal static class TripDeleter
{
    private static readonly PropertyInfo ConfirmationDialogProperty =
        typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;

    public static Task Delete(MileageModalsViewModel modals, Trip trip)
    {
        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            _ = modals.DeleteTrip(trip);
            if (dialog.IsOpen)
                dialog.PrimaryActionCommand.Execute(null);
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }
        return Task.CompletedTask;
    }
}
