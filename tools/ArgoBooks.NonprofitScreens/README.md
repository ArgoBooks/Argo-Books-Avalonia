# Nonprofit Pack Sample Screens

Renders the nonprofit pack's screens from the real app, without a window. The app starts in a sandbox with its own settings and temp folder, opens the sample company, turns the nonprofit pages and Premium on for this run only, and fills the company with one of the sample organizations. Receipt emails are answered inside the run by `SampleEmail.cs`, so a batch can be issued and sent on screen while nothing leaves the machine. Each screen is saved as a PNG at 1600×900, scale 1.5, in light and dark. Receipts, acknowledgment letters, the grant report, the statements and the Gift Aid declaration are saved as a PDF from the app's own renderers, with a PNG of each page.

The design is `docs/superpowers/specs/2027-01-01-nonprofit-pack-design.md` in the main checkout.

## Commands

Run from the repository root.

```
dotnet build tools/ArgoBooks.NonprofitScreens -m:2
dotnet run --project tools/ArgoBooks.NonprofitScreens --no-build -- --list
dotnet run --project tools/ArgoBooks.NonprofitScreens --no-build -- --screen 05*,10-donation-receipts-page
dotnet run --project tools/ArgoBooks.NonprofitScreens --no-build -- --screen 16* --theme light --out C:\somewhere
```

| Option | Meaning |
|---|---|
| `--list` | Prints every registered screen and document, then stops |
| `--screen` | Screen or document names, comma separated; a name ending in `*` matches every name starting with it |
| `--theme` | `light`, `dark` or `both` (the default) |
| `--out` | The output folder. The default is `Downloads\Argo Books new screens\04 Nonprofits` |

Screens are saved as `<out>\light\<name>.png` and `<out>\dark\<name>.png`. A screen that throws is saved as `<name>-failed.png` and the run ends with exit code 1. Documents are saved as `<name>.pdf` and `<name>.png` in each theme's folder.

## The samples

Every screen is shown on Friday 15 January 2027, with the 2026 books closed.

- `SampleFoodBank.cs`: Lakeview Harvest Food Bank in Regina, a registered charity. Five funds, five grants (the Prairie Lights snack program grant is the one the grant screens open), about 330 donors, a gala whose 140 receipts went out in October, a bequest to the endowment receipted in December, and the rest of 2026's receipts ready to issue from 2026-0142.
- `SampleLeague.cs`: Cedar Valley Youth Sports League in Cedar Rapids, a 501(c)(3), for the US acknowledgments and the Statement of Activities.
- `SampleMontreal.cs`: Les Ateliers de musique Villeray in Montréal, a registered charity in Quebec with four donors, for receipts in French and in both languages.
- `SampleAmsterdam.cs`: Stichting Buurtkeuken De Pijp in Amsterdam, a small ANBI in euros on the general rules, for the plain receipt and the statement by fund.
- `SampleSheffield.cs`: Hollins Lane Community Garden in Sheffield, a registered charity in pounds, for the Gift Aid page, a claim, the confirmation letter and the Statement of Financial Activities. Its printed Gift Aid declaration for a donor to sign is built in `PackScreens.cs`.

Each sample's figures add up to the design's statement. The signature on receipts is the signatory's name in a script face, written beside the company file as an uploaded signature would be.

## Registering a screen

Every class in the tool with a static `Register(ScreenList list)` method adds its screens, so each country keeps its screens in a file of its own, such as `QuebecScreens.cs`:

```csharp
list.Add("26-quebec-donation-receipts-page", "Quebec: Donation receipts page",
    context => PackScreens.ShowPageAsync(context, PageNames.DonationReceipts, SampleMontreal.Organization));
list.AddDocument("28-netherlands-plain-receipt", "Netherlands: plain donation receipt",
    d => PackScreens.SaveReceiptAsync(d, SampleAmsterdam.Organization, r => r.Donor.Id == SampleAmsterdam.MonthlyDonor.Id));
```

`PackScreens` holds the steps they share: `ShowPageAsync`, `OpenSetupAsync`, `OpenIssueAsync`, `ShowStatementAsync`, `ShowReportAsync`, `SaveReceiptAsync`, `SaveStatementAsync`, `SaveReportAsync`, `IssueAll` and `Hub` for the nonprofit windows. `PackActionScreens.cs` and `UkScreens.cs` show the pack at work: moving money, editing a grant, issuing, cancelling and replacing, the upgrade prompt, Gift Aid and the UK and US statements.

- The name is the design's number, an optional letter, and a few words in lower case, joined by hyphens.
- A screen says which sample it shows; the company is refilled only when that changes, or after a screen that changed it calls `context.OnDone(context.ForgetSample)`.
