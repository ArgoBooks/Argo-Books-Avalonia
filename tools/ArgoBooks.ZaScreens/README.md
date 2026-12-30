# South African Payroll Sample Screens

Renders the South African payroll design's screens from the real app, without a window. The app starts in a sandbox with its own settings and temp folder, opens the sample company as Fynbos Bakery (Pty) Ltd in Cape Town, fills in the bakery's 2026/27 tax year through the real payroll service, and saves each screen as a PNG at 1600×900, scale 1.5, in light and dark. Payslips, the IRP5, the COIDA figures, the UI-19 and the certificate of service are saved as a PDF from the app's own renderer, with a PNG of each page.

The design is `docs/superpowers/specs/2026-12-30-za-payroll-design.md` in the main checkout. Screen names are its numbers, Z1 to Z17.

## Commands

Run from the repository root.

```
dotnet build tools/ArgoBooks.ZaScreens
dotnet run --project tools/ArgoBooks.ZaScreens --no-build -- --list
dotnet run --project tools/ArgoBooks.ZaScreens --no-build -- --group Filings
dotnet run --project tools/ArgoBooks.ZaScreens --no-build -- --screen Z3*,Z6-run-review
dotnet run --project tools/ArgoBooks.ZaScreens --no-build -- --screen Z10* --theme dark --out C:\somewhere
```

| Option | Meaning |
|---|---|
| `--list` | Prints every registered screen and document, then stops |
| `--group` | One or more of PagesAndSetup, PayRun, Filings, Leaving, comma separated |
| `--screen` | Screen or document names, comma separated; a name ending in `*` matches every name starting with it |
| `--theme` | `light`, `dark` or `both` (the default) |
| `--out` | The output folder. The default is `docs\superpowers\plans\za-sg-payroll\screens\za` in the main checkout |

Screens are saved as `{name}-light.png` and `{name}-dark.png`. A screen that throws is saved as `{name}-{theme}-failed.png` and the run ends with exit code 1. Documents are saved as `{name}.pdf`, `{name}.png` and `{name}-page2.png` onwards.

## The sample

`SamplePayroll.cs` builds the bakery as the tests' `ZaSampleStaff` and `ZaSampleYear` do: six staff, every monthly run from March, Lerato's weekly runs from July, each month's EMP201 and payments on the 4th of the next month, the interim EMP501 on 20 October 2026 and Ayesha's final pay on 29 January 2027. It also marks the March to November UIF declarations sent, as design Z10 shows. A screen asks for the bakery as it stood on a day, so the same code gives December's run before approval and the year after it.

Most screens are shown on Monday 4 January 2027. December's run is opened on 24 December after that day's weekly run, Record payments on 5 January 2027, and Ayesha's final pay on 29 January 2027.

## Registering a screen

In a group file under `Groups/`:

```csharp
screens.Add("Z9-emp201", "EMP201 figures for December 2026", async context =>
{
    await ShowPayRunsAsync(context, Today);
    var window = new ZaEmp201ModalViewModel(null, () => Today, EditionFor, null);
    context.AddModals(new ZaEmp201Modal { DataContext = window });
    window.Open(new DateTime(2026, 12, 1));
});
```

- The name is the design's number, an optional letter, and a few words in lower case, joined by hyphens. Anything else is refused when the tool starts.
- Each screen gets the bakery afresh; whatever it changes is put back before the next screen.
- Windows are built by the tool with the day they are shown on, so they don't depend on the app's own wiring.
