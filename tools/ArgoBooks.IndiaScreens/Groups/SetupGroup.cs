using ArgoBooks.Controls;
using ArgoBooks.Localization;
using ArgoBooks.Modals;
using ArgoBooks.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace ArgoBooks.IndiaScreens;

/// <summary>S1 to S6 and S13: setup and records.</summary>
internal sealed class SetupGroup : IScreenGroup
{
    public void Register(ScreenList screens)
    {
        screens.Add("S1-edit-company-details", "Edit Company for India, with the financial year fixed at April", async context =>
        {
            var form = await OpenEditCompanyAsync(context);
            var year = (Visual)AppForm.Label(form.Body, "Financial year starts".Translate()).GetVisualParent()!;
            form.Override(year.GetVisualDescendants().OfType<ComboBox>().First(), InputElement.IsEnabledProperty, false);
            form.Override(year.GetVisualDescendants().OfType<TextBlock>().Last(), TextBlock.TextProperty, IndiaSampleViewModel.FinancialYearFixedHelp);
        });

        screens.Add("S1-edit-company-india", "Edit Company, the India section", async context =>
        {
            var form = await OpenEditCompanyAsync(context);
            // A little more space above the section pushes half a line of the registration below it out of view.
            await form.ScrollToAsync(form.Added[0], 20);
        });

        screens.Add("S1-edit-company-registrations", "Edit Company, the India section above the GST registration", async context =>
        {
            var form = await OpenEditCompanyAsync(context);
            await context.WaitAsync(200);
            form.ScrollToEnd();
        });

        screens.Add("S2-gst-registration", "GST registration, regular and monthly", async context =>
        {
            await OpenGstRegistrationAsync(context);
        });

        screens.Add("S2-gst-registration-quarterly", "GST registration, quarterly with the monthly payment choice", async context =>
        {
            context.Sample.ShowQuarterlyFiling();
            await OpenGstRegistrationAsync(context);
            var form = await OpenFormAsync<GstRegistrationModal>(context, "Scheme".Translate());
            await form.ScrollToAsync(form.Row("Scheme".Translate()));
        });

        screens.Add("S2-gst-registration-composition", "GST registration under composition", async context =>
        {
            context.Sample.ShowCompositionScheme();
            await OpenGstRegistrationAsync(context);
        });

        screens.Add("S3-product-goods", "Product window, Office chair with its HSN code and GST unit", async context =>
        {
            await OpenProductAsync(context, IndiaSampleViewModel.Products[1], "PRD-002", "Furniture".Translate(),
                "Mesh back, adjustable height and armrests".Translate());
        });

        screens.Add("S3-product-service", "Product window, Fitting and installation with its SAC code", async context =>
        {
            await OpenProductAsync(context, IndiaSampleViewModel.Products[5], "PRD-006", "Services".Translate(),
                "Delivery, assembly and fitting at the customer's site".Translate());
        });

        screens.Add("S4-customer-registered", "Customer window, Café Mocha as a registered business", async context =>
        {
            var customer = IndiaSampleViewModel.Customers[1];
            context.Sample.ShowSampleCustomer(customer);
            var vm = context.Shell.CustomerModalsViewModel;
            vm.OpenAddModal();
            vm.IsEditMode = true;
            vm.ModalId = "CUS-002";
            vm.ModalCompanyName = customer.Name;
            vm.ModalEmail = "accounts@cafemocha.in";
            vm.ModalStreetAddress = "14 Lane 5, Koregaon Park";
            vm.ModalCity = "Pune";
            vm.ModalPostalCode = "411001";
            vm.ModalCountry = "India";
            vm.ModalStateProvince = customer.State.Name;
            var form = await OpenFormAsync<CustomerModals>(context, "Tax number (VAT, GST or similar)".Translate());
            form.Phone(customer.Mobile!);
            form.Replace(form.Row("Tax number (VAT, GST or similar)".Translate()), new IndiaCustomerFields { DataContext = context.Sample });
            await form.ScrollToAsync(form.Row("Company".Translate()));
        });

        screens.Add("S4-customer-consumer", "Customer window, Ravi Menon as a consumer in Karnataka", async context =>
        {
            var customer = IndiaSampleViewModel.Customers[3];
            context.Sample.ShowSampleCustomer(customer);
            var vm = context.Shell.CustomerModalsViewModel;
            vm.OpenAddModal();
            vm.IsEditMode = true;
            vm.ModalId = "CUS-004";
            vm.ModalFirstName = "Ravi";
            vm.ModalLastName = "Menon";
            vm.ModalStreetAddress = "22, 4th Cross, Indiranagar";
            vm.ModalCity = "Bengaluru";
            vm.ModalPostalCode = "560038";
            vm.ModalCountry = "India";
            vm.ModalStateProvince = customer.State.Name;
            var form = await OpenFormAsync<CustomerModals>(context, "Tax number (VAT, GST or similar)".Translate());
            form.Phone("+91 98450 21734");
            var fields = new IndiaCustomerFields { DataContext = context.Sample };
            form.Replace(form.Row("Tax number (VAT, GST or similar)".Translate()), fields);
            await form.ScrollToAsync(fields);
        });

        screens.Add("S5-supplier-tds", "Supplier window, Shree Ganesh Interiors with TDS on contract work", async context =>
        {
            context.Sample.ShowSampleContractor();
            await OpenSupplierAsync(context, "SUP-006", "Shree Ganesh Interiors", "+91 98230 55412", "Shop 7, Sinhagad Road", "411051");
        });

        screens.Add("S5-supplier-reverse-charge", "Supplier window, the landlord with GST under reverse charge", async context =>
        {
            context.Sample.ShowSampleLandlord();
            await OpenSupplierAsync(context, "SUP-007", "Suresh Bhosale", "+91 98220 63190", "Bhosale House, 18 Prabhat Road, Erandwane", "411004");
        });

        screens.Add("S6-document-numbers", "Document numbers, one series for each kind of document", context =>
        {
            OpenDocumentNumbers(context);
        });

        screens.Add("S6-document-numbers-too-long", "Document numbers, a pattern longer than GST allows", context =>
        {
            OpenDocumentNumbers(context).Rows[0].Pattern = "INVOICE/{FY}/{0000}";
        });

        screens.Add("S6-document-numbers-used", "Document numbers, a next number already used this year", context =>
        {
            OpenDocumentNumbers(context).Rows[0].NextText = "INV/26-27/0461";
        });

        screens.Add("S13-record-payment-upi", "Record Payment, paid by UPI with its reference", async context =>
        {
            var vm = context.Shell.PaymentModalsViewModel;
            vm.OpenAddModal();
            var invoice = new InvoiceOption
            {
                Id = IndiaSampleViewModel.SampleInvoice,
                Display = $"{IndiaSampleViewModel.SampleInvoice} - {IndiaSampleViewModel.Customers[1].Name} ({"{0} due".TranslateFormat(IndiaSampleViewModel.Rupees(IndiaSampleViewModel.SampleInvoiceTotal))})",
                AmountDue = IndiaSampleViewModel.SampleInvoiceTotal,
            };
            vm.InvoiceOptions.Add(invoice);
            vm.SelectedInvoice = invoice;
            vm.ModalAmount = IndiaSampleViewModel.Amount(IndiaSampleViewModel.SampleInvoiceTotal);
            vm.ModalDate = new DateTimeOffset(IndiaSampleViewModel.UpiPaymentDate);
            var addedUpi = !vm.ModalPaymentMethodOptions.Contains("UPI");
            if (addedUpi)
                vm.ModalPaymentMethodOptions.Add("UPI");
            vm.ModalPaymentMethod = "UPI";
            context.OnDone(() =>
            {
                vm.InvoiceOptions.Remove(invoice);
                if (addedUpi)
                    vm.ModalPaymentMethodOptions.Remove("UPI");
            });
            var form = await OpenFormAsync<PaymentModals>(context, "Reference Number".Translate());
            form.Replace(form.Row("Reference Number".Translate()), new UpiReferenceField { DataContext = context.Sample });
        });
    }

    /// <summary>The real Document numbers window on the shop's numbered documents, as it stands on 15 January 2027.</summary>
    private static DocumentNumbersEditor OpenDocumentNumbers(ScreenContext context)
    {
        var numbers = new DocumentNumbersModalViewModel(() => IndiaSampleViewModel.Today);
        context.AddModals(new DocumentNumbersModal { DataContext = numbers });
        numbers.Open(SampleDocumentNumbers.Company());
        return numbers.Editor!;
    }

    /// <summary>The app's own Edit Company window for the shop, with the India section between the opening balance and Sales Tax.</summary>
    private static async Task<AppForm> OpenEditCompanyAsync(ScreenContext context)
    {
        App.OpenEditCompanyModal();
        var company = context.Shell.EditCompanyModalViewModel;
        // The session saves the shop's state as MH, and the state list only recognises an Indian state saved by its name.
        company.ProvinceState = IndiaSampleViewModel.State.Name;
        // The logo on file belongs to the sample company the session starts from, not to the Indian shop.
        company.LogoSource = null;
        company.HasLogo = false;
        var form = await OpenFormAsync<EditCompanyModal>(context, "Sales Tax".Translate());
        form.InsertBefore(form.Row("Sales Tax".Translate()), new IndiaCompanyFields { DataContext = context.Sample });
        await context.WaitAsync(300);
        return form;
    }

    private static async Task OpenGstRegistrationAsync(ScreenContext context)
    {
        var form = await OpenEditCompanyAsync(context);
        await form.ScrollToAsync(form.Row("Sales Tax".Translate()));
        context.AddModals(new GstRegistrationModal { DataContext = context.Sample });
        context.Sample.IsGstRegistrationOpen = true;
    }

    private static async Task OpenProductAsync(ScreenContext context, IndiaSampleProduct product, string id, string category, string description)
    {
        context.Sample.ShowSampleProduct(product);
        var vm = context.Shell.ProductModalsViewModel;
        vm.OpenAddModal(isExpensesTab: false);
        vm.IsEditMode = true;
        vm.ModalId = id;
        vm.ModalProductName = product.Name;
        vm.ModalDescription = description;
        vm.ModalItemType = product.IsService ? "Service" : "Product";
        var categoryItem = new CategoryItem { Id = "IN-" + id, Name = category };
        vm.CategoryItems.Add(categoryItem);
        vm.ModalCategoryId = categoryItem.Id;
        context.OnDone(() => vm.CategoryItems.Remove(categoryItem));
        vm.ModalUnitPrice = product.Price > 0 ? IndiaSampleViewModel.Amount(product.Price) : "";
        var form = await OpenFormAsync<ProductModals>(context, "Tax type".Translate());
        form.Replace(form.Row("Tax type".Translate()), new IndiaProductFields { DataContext = context.Sample });
        // Each window stops between two rows at both edges, not partway through one.
        if (product.IsService)
            await form.ScrollToAsync(form.Row("Description".Translate()), 8);
        else
            await form.ScrollToAsync(form.Row("Item Type".Translate()), 15);
    }

    private static async Task OpenSupplierAsync(ScreenContext context, string id, string name, string phone, string street, string postalCode)
    {
        var vm = context.Shell.SupplierModalsViewModel;
        vm.OpenAddModal();
        vm.IsEditMode = true;
        vm.ModalId = id;
        vm.ModalSupplierName = name;
        vm.ModalStreetAddress = street;
        vm.ModalCity = IndiaSampleViewModel.City;
        vm.ModalPostalCode = postalCode;
        vm.ModalCountry = "India";
        vm.ModalStateProvince = IndiaSampleViewModel.State.Name;
        var form = await OpenFormAsync<SupplierModals>(context, "Notes".Translate());
        form.Phone(phone);
        var address = form.Body.Children.OfType<AddressFields>().First();
        var supplierFields = new IndiaSupplierFields { DataContext = context.Sample };
        form.InsertBefore(form.Body.Children[form.Body.Children.IndexOf(address) + 1], supplierFields);
        await context.WaitAsync(300);
        await form.ScrollToAsync(supplierFields);
    }

    /// <summary>Waits for one of the app's own windows to open, then finds the scrolling form that holds <paramref name="anchor"/>.</summary>
    private static async Task<AppForm> OpenFormAsync<T>(ScreenContext context, string anchor) where T : Control
    {
        await context.WaitAsync(500);
        var window = context.All<T>().First();
        var label = AppForm.Label(window, anchor);
        var scroller = label.FindAncestorOfType<ScrollViewer>() ?? throw new InvalidOperationException($"\"{anchor}\" is not in a scrolling form.");
        return new AppForm(context, scroller);
    }

    /// <summary>The scrolling body of one of the app's own windows, with India rows added for one screen and taken out again after it.</summary>
    private sealed class AppForm
    {
        private readonly ScreenContext _context;
        private readonly ScrollViewer _scroller;

        public AppForm(ScreenContext context, ScrollViewer scroller)
        {
            _context = context;
            _scroller = scroller;
            context.OnDone(() =>
            {
                foreach (var control in Added)
                    Body.Children.Remove(control);
                _scroller.Offset = default;
            });
        }

        public StackPanel Body => (StackPanel)_scroller.Content!;

        public List<Control> Added { get; } = [];

        /// <summary>The visible label in <paramref name="within"/> that reads <paramref name="text"/>, with or without a required star.</summary>
        public static TextBlock Label(Visual within, string text) =>
            within.GetVisualDescendants().OfType<TextBlock>()
                .FirstOrDefault(t => t.IsEffectivelyVisible && ScreenContext.TextOf(t) is var shown && (shown == text || shown == text + " *"))
            ?? throw new InvalidOperationException($"Nothing in the window says \"{text}\".");

        /// <summary>The row of the form, a direct child of its body, that holds the label reading <paramref name="text"/>.</summary>
        public Control Row(string text)
        {
            Visual row = Label(Body, text);
            while (row.GetVisualParent() is { } parent && parent != Body)
                row = parent;
            return (Control)row;
        }

        /// <summary>Types an Indian number into the window's phone box, which reads a number set from outside only when it first loads.</summary>
        public void Phone(string number)
        {
            var phone = Body.GetVisualDescendants().OfType<PhoneInput>().First();
            Override(phone, PhoneInput.SelectedCountryProperty, PhoneInput.AllDialCodes.First(c => c.Code == "IN"));
            Override(phone, PhoneInput.PhoneNumberProperty, number.Replace("+91", "").Replace(" ", ""));
        }

        public void InsertBefore(Control row, Control control)
        {
            Body.Children.Insert(Body.Children.IndexOf(row), control);
            Added.Add(control);
        }

        /// <summary>Hides an app row and puts an India control where it was.</summary>
        public void Replace(Control row, Control control)
        {
            InsertBefore(row, control);
            Override(row, Visual.IsVisibleProperty, false);
        }

        /// <summary>Sets a value above the window's own bindings, undone once the picture is taken.</summary>
        public void Override(AvaloniaObject target, AvaloniaProperty property, object? value)
        {
            var undo = target.SetValue(property, value, BindingPriority.Animation);
            _context.OnDone(() => undo?.Dispose());
        }

        /// <summary>Scrolls the form until <paramref name="row"/> sits at the top, less <paramref name="above"/> pixels of what comes before it.</summary>
        public async Task ScrollToAsync(Visual row, double above = 12)
        {
            await _context.WaitAsync(200);
            var top = (row.TranslatePoint(default, _scroller)?.Y ?? 0) + _scroller.Offset.Y;
            var most = Math.Max(0, _scroller.Extent.Height - _scroller.Viewport.Height);
            _scroller.Offset = new Vector(0, Math.Clamp(top - above, 0, most));
        }

        public void ScrollToEnd() =>
            _scroller.Offset = new Vector(0, Math.Max(0, _scroller.Extent.Height - _scroller.Viewport.Height));
    }
}
