# Irish Payroll Sample Screens

Renders the Irish payroll design's screens from the real app, without a window. The app starts in a sandbox with its own settings and temp folder, opens the sample company as Corrib Bakehouse Limited in Galway, turns Irish payroll on for this run only, fills in the bakery's January 2027 through the real payroll service and filing records, and saves each screen as a PNG at 1600×900, scale 1.5, in light and dark. The week 5 payslip and the Register of Employees are saved as a PDF from the app's own renderer, with a PNG of each page.

The design is `docs/superpowers/specs/2026-12-31-ie-payroll-design.md` in the main checkout. Screen names are its numbers, IE1 to IE13, with 14 for the Register of Employees.

## Commands

Run from the repository root.

```
dotnet build tools/ArgoBooks.IeScreens
dotnet run --project tools/ArgoBooks.IeScreens --no-build -- --list
dotnet run --project tools/ArgoBooks.IeScreens --no-build -- --screen 08*,10-submissions
dotnet run --project tools/ArgoBooks.IeScreens --no-build -- --screen 06* --theme dark --out C:\somewhere
```

| Option | Meaning |
|---|---|
| `--list` | Prints every registered screen and document, then stops |
| `--screen` | Screen or document names, comma separated; a name ending in `*` matches every name starting with it |
| `--theme` | `light`, `dark` or `both` (the default) |
| `--out` | The output folder. The default is `docs\superpowers\plans\ie-payroll\screens` in the main checkout |

Screens are saved as `<out>\light\<name>.png` and `<out>\dark\<name>.png`. A screen that throws is saved as `<name>-failed.png` and the run ends with exit code 1. Documents are saved as `<name>.pdf` and `<name>.png` in each theme's folder.

## The sample

`SampleIePayroll.cs` builds the bakery from the tests' `IeSampleCompany`, which the project compiles as linked files: six staff, weeks 1 to 5 and January's monthly run. Weeks 1 to 4 are sent to Revenue and accepted, and their MyFutureFund files uploaded and paid. The tool adds what the design shows and the tests leave out: home addresses, Siobhán Walsh's contact and bank details, and the RPNs that the 08:40 import on 29 January replaced.

Every screen is shown on Friday 29 January 2027, at one of four stages of the day: before week 5 is run (the RPNs and Tomás Byrne's leaving), before January's run (Run payroll), with both approved and not sent (the pages and filing windows), and with both accepted (the monthly statement).

## Registering a screen

In `IrishScreens.cs`:

```csharp
list.Add("06-rpns", "IE6 Revenue Payroll Notifications", context => OpenRpnsAsync(context));
```

- The name is the design's number, an optional letter, and a few words in lower case, joined by hyphens.
- Each screen gets the bakery afresh; whatever it changes is put back before the next screen.
- Windows are built by the tool with the day they are shown on, so they don't depend on the app's own wiring.
