# India Sample Screens

Renders the India design's sample screens from the real app, without a window. The app starts in a sandbox and opens the sample company as Deshmukh Home Furnishings, an Indian business in Maharashtra, and each screen is shown and saved as a PNG at 1600×900, scale 1.5, in light and dark. Invoices, credit notes, self-invoices and payslips are saved as a PDF from the app's own renderer, with a PNG of each page.

The design is `docs/superpowers/specs/2026-12-28-india-design.md` in the main checkout. Screen names are its numbers.

## Commands

Run from the repository root.

```
dotnet build tools/ArgoBooks.IndiaScreens
dotnet run --project tools/ArgoBooks.IndiaScreens --no-build -- --list
dotnet run --project tools/ArgoBooks.IndiaScreens --no-build -- --group GstReturns
dotnet run --project tools/ArgoBooks.IndiaScreens --no-build -- --screen S15*,S16-gstr1-check
dotnet run --project tools/ArgoBooks.IndiaScreens --no-build -- --screen S23* --theme dark --out C:\somewhere
```

| Option | Meaning |
|---|---|
| `--list` | Prints every registered screen and document, then stops |
| `--group` | One or more of Setup, Invoices, GstReturns, PayrollRuns, PayrollFilingsAndTax, comma separated |
| `--screen` | Screen or document names, comma separated; a name ending in `*` matches every name starting with it |
| `--theme` | `light`, `dark` or `both` (the default) |
| `--out` | The output folder. The default is the session scratchpad's `india-screens` folder |

Screens are saved as `{name}-light.png` and `{name}-dark.png`. A screen that throws is saved as `{name}-{theme}-failed.png` and the run ends with exit code 1. Documents are saved as `{name}.pdf`, `{name}.png` and `{name}-page2.png` onwards.

Two builds in the same worktree at once fight over the same `obj` folders. Each builder works in their own worktree.

## Where your files are

Each group has two files of its own. Nobody else edits them.

| Group | Screens | Registration | Sample data |
|---|---|---|---|
| Setup | S1 to S6, S13 | `Groups/SetupGroup.cs` | `ArgoBooks/ViewModels/IndiaSampleViewModel.Setup.cs` |
| Invoices | S7 to S12 | `Groups/InvoicesGroup.cs` | `ArgoBooks/ViewModels/IndiaSampleViewModel.Invoices.cs` |
| GstReturns | S14 to S24 | `Groups/GstReturnsGroup.cs` | `ArgoBooks/ViewModels/IndiaSampleViewModel.GstReturns.cs` |
| PayrollRuns | P1 to P6 | `Groups/PayrollRunsGroup.cs` | `ArgoBooks/ViewModels/IndiaSampleViewModel.PayrollRuns.cs` |
| PayrollFilingsAndTax | P7 to P11, T1 to T3, I1, I2 | `Groups/PayrollFilingsAndTaxGroup.cs` | `ArgoBooks/ViewModels/IndiaSampleViewModel.PayrollFilingsAndTax.cs` |

New pages, modals and controls go in the app where they would live for real (`ArgoBooks/Views`, `ArgoBooks/Modals`, `ArgoBooks/Controls`), each in its own new file. `ArgoBooks/Modals/DueDatesModal.axaml` with S23 in `GstReturnsGroup.cs` is a finished example.

The figures from section 3 of the design (the company, products, customers, December sales, GST return, employees, December pay run, dues, contractor bills and income tax) are in `IndiaSampleViewModel.cs`. Use them rather than typing a figure again, so every screen agrees. If a figure you need is missing, add it to your own partial file.

## Registering a screen

In your group file:

```csharp
screens.Add("S15-gstr1-tables", "GSTR-1, the tables", context =>
{
    context.ShowPage(new GstReturnsPage { DataContext = context.Sample }, "SalesTax");
});
```

- The name is the design's number and a few words in lower case, joined by hyphens. Anything else is refused when the tool starts.
- Each screen gets a fresh `context.Sample`, so a screen can change it freely.
- `ShowPage(page, sidebarPage, sidebarText)` shows your page and highlights an existing sidebar item, renamed if you give a label. The sidebar itself is never changed.
- `AddModals(control)` puts your modal view above the page. Open it by setting your open flag on `context.Sample`.
- `ShowAppPage("Invoices")` goes to one of the app's own pages. The app's own windows open through `context.Shell`; close them again in `context.OnDone(...)`.
- `Click("text")`, `ScrollTo("text")`, `ScrollToEnd()` and `WaitAsync(ms)` are there for screens that need a click or a scroll. Use the `async` overload of `Add` for those.

A document:

```csharp
screens.AddDocument("S10-invoice-pdf", "Tax invoice INV/26-27/0438", async context =>
{
    await context.SaveHtmlAsync(html);   // invoice HTML, printed the way the app prints it
    // or: await context.SavePdfAsync(bytes);   for a PDF the app makes itself, such as a payslip
});
```

Documents run after the screens, with the sample company still open, so `App.CompanyManager.CompanyData` is there for a renderer that needs one. HTML documents are printed by Microsoft Edge without a window, with the invoice preview's own print styles, because the app prints through its web view and that is not available here. Edge has to be installed.

## Rules

- Don't add pages to the navigation or windows to the app's modal list. The tool shows them on its own.
- Don't edit the 53 translation override files in this step.
- Don't edit another group's files.
- If a shared component needs a change, keep it small and say so in the commit message.
- Interface text goes through `{loc:Loc ...}` in AXAML and `.Translate()` in code, as everywhere else.
- Rupee amounts use the helpers: `IndiaSampleViewModel.Rupees` (₹1,27,742.00), `RupeesWhole` (₹1,27,742), `Amount` (1,27,742.00, for table columns), `InWords` (Rupees Forty-Two Thousand Four Hundred and Eighty Only), `DocumentDate` (15-01-2027) and `ShortDate` (15 Jan 2027). `MoneyFormat.Number`, `IndianNumbers.Short` (₹2.5L) and `GstStates` are the real app's own, for code outside the sample files.
- Status pills take their colour from an `IndiaTone` (Neutral, Info, Warning, Danger, Good) through `StatusConverters.IndiaToneBackground` and `IndiaToneForeground`. Don't colour by the status text.
- The company is set up as the design's shop before the first screen: India, Maharashtra, rupees, dates as DD/MM/YYYY, and a monthly GST registration with GSTIN 27AKXPD4821M1Z6. The app's own pages show ₹ with lakh grouping, and the sidebar's Sales Tax item reads "GST Returns" on every screen.
- The app's own pages still hold the Canadian sample's customers, products and transactions, converted to rupees, so their figures are not the design's. Figures that must match section 3 come from `context.Sample`.
- Chart titles on the app's own pages draw ₹ as a wrong character. This is a LiveCharts bug, so keep a chart title with a rupee amount out of a screen where it would show.
- The translation tool skips the six `IndiaSampleViewModel` files, because they are sample data. Anything said only there is not collected for translation.
