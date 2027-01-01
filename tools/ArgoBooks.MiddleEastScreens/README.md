# Saudi Arabia and UAE Sample Screens

Renders the Saudi and UAE design's screens from the real app, without a window. The app starts in a sandbox with its own settings, temp folder and a copy of the Arabic translation file, opens the sample company, turns Saudi and UAE e-invoicing on for this run only, and dresses the company as one of two businesses: Nasaem Al Diriyah Perfumes in Riyadh, which sells in its showroom and on Salla, and Marsa Byte IT Services in Dubai. Each screen is saved as a PNG at 1600×900, scale 1.5, in light and dark. The Saudi and Salla screens are also saved in Arabic, right to left. The printed invoices and the credit note are saved as a PDF from the app's own renderer, with a PNG of each page.

The design is `docs/superpowers/specs/2027-01-01-saudi-uae-design.md` in the main checkout. Screen names are its numbers.

## Commands

Run from the repository root.

```
dotnet build tools/ArgoBooks.MiddleEastScreens -m:2
dotnet run --project tools/ArgoBooks.MiddleEastScreens --no-build -- --list
dotnet run --project tools/ArgoBooks.MiddleEastScreens --no-build -- --screen 08*,12-tax-invoice
dotnet run --project tools/ArgoBooks.MiddleEastScreens --no-build -- --screen 2* --theme dark --out C:\somewhere
```

| Option | Meaning |
|---|---|
| `--list` | Prints every registered screen and document, then stops |
| `--screen` | Screen or document names, comma separated; a name ending in `*` matches every name starting with it |
| `--theme` | `light`, `dark` or `both` (the default) |
| `--out` | The output folder. The default is `Downloads\Argo Books new screens\11 Saudi Arabia and UAE` |

Screens are saved as `<out>\light\<name>.png` and `<out>\dark\<name>.png`. A screen that throws is saved as `<name>-failed.png` and the run ends with exit code 1. Documents are saved as `<name>.pdf` and `<name>.png` in each theme's folder.

## The samples

`SampleGulf.cs` builds both businesses. The Riyadh shop connected its counter computer to ZATCA on 12 January 2027 and is shown on Tuesday 26 January at 10:42: eleven invoices in one hash chain, tax invoices cleared and simplified ones reported, one rejected for a missing building number and two waiting to be reported. Its Salla store has fourteen orders and a refund waiting. The Dubai firm started sending through A-Cube on 4 January and is shown on Wednesday 27 January at 11:05.

## Registering a screen

In `GulfScreens.cs`:

```csharp
Both(list, "08-tax-invoice-cleared", "E-invoice details: tax invoice NSM-2027-0046, cleared by ZATCA",
    (context, _) => OpenDetailsAsync(context, SampleBusiness.Riyadh, ClearedInvoiceId));
```

- The name is the design's number, an optional letter, and a few words in lower case, joined by hyphens.
- `Both` adds the screen a second time with `-arabic` on its name, drawn with the app in Arabic.
- Each screen gets its business afresh; whatever it changes is put back before the next screen.
