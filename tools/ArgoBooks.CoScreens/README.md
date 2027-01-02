# Colombian Sample Screens

Renders the Colombia design's screens from the real app, without a window. The app starts in a sandbox with its own settings and temp folder, opens the sample company as Panadería Horno de Laureles S.A.S. in Medellín, turns DIAN invoicing and Colombian payroll on for this run only, fills in the bakery's January 2027 through the real invoicing and payroll services, and saves each screen as a PNG at 1600x900, scale 1.5, in light and dark. The printed factura, notes, documento soporte and payslip are saved as a PDF printed the way the app prints them, with a PNG of each page.

The design is `docs/superpowers/specs/2027-01-01-colombia-design.md` in the main checkout. Screen names are its numbers, 01 to 23.

## Commands

Run from the repository root.

```
dotnet build tools/ArgoBooks.CoScreens
dotnet run --project tools/ArgoBooks.CoScreens --no-build -- --list
dotnet run --project tools/ArgoBooks.CoScreens --no-build -- --screen 08*,19-payslip
dotnet run --project tools/ArgoBooks.CoScreens --no-build -- --screen 18* --theme dark --out C:\somewhere
```

| Option | Meaning |
|---|---|
| `--list` | Prints every registered screen and document, then stops |
| `--screen` | Screen or document names, comma separated; a name ending in `*` matches every name starting with it |
| `--theme` | `light`, `dark` or `both` (the default) |
| `--out` | The output folder. The default is `Downloads\Argo Books new screens\08 Colombia` |

Screens are saved as `<out>\light\<name>.png` and `<out>\dark\<name>.png`. A screen that throws is saved as `<name>-failed.png` and the run ends with exit code 1. Documents are saved as `<name>.pdf` and `<name>.png`, with `<name>-page2.png` and on for later pages.

## The sample

`SampleColombia.cs` builds the bakery: its DIAN settings and two numbering resolutions, three customers, fourteen January invoices with their CUFEs (one rejected), a nota crédito and a nota débito, purchases with one documento soporte issued and one waiting, and six staff. Every screen is shown on 4 February 2027 in Bogotá time, at one of three stages: before January's payroll is run, with January's nómina electrónica accepted, and after the nota de ajuste that replaced one of them.

## Registering a screen

In `ColombianScreens.cs`:

```csharp
list.Add("07-nota-credito-window", "Making a nota crédito for one cake returned from FEHL1284", context => OpenCorrectionAsync(context, CorrectionKind.CreditPart));
```

- The name is the design's number, an optional letter, and a few words in lower case, joined by hyphens.
- Each screen gets the bakery afresh; whatever it changes is put back before the next screen.
