# Pakistan Sample Screens

Renders the Pakistan design's screens from the real app, without a window. The app starts in a sandbox with its own settings and temp folder, opens the sample company as a cloth wholesaler in Lahore, fills in its books from October 2026 to 8 February 2027, and saves each screen as a PNG at 1600×900, scale 1.5, in light and dark. Each printed invoice and debit note is saved as a PDF from the app's own HTML, with a PNG of each page.

The design is `docs/superpowers/specs/2027-01-01-pakistan-design.md` in the main checkout. Screen names follow its numbers.

## Commands

Run from the repository root.

```
dotnet build tools/ArgoBooks.PkScreens -m:2
dotnet run --project tools/ArgoBooks.PkScreens --no-build -- --list
dotnet run --project tools/ArgoBooks.PkScreens --no-build -- --screen 05*,09-str7-january
dotnet run --project tools/ArgoBooks.PkScreens --no-build -- --screen 07* --theme dark --out C:\somewhere
```

| Option | Meaning |
|---|---|
| `--list` | Prints every registered screen and document, then stops |
| `--screen` | Screen or document names, comma separated; a name ending in `*` matches every name starting with it |
| `--theme` | `light`, `dark` or `both` (the default) |
| `--out` | The output folder. The default is `Downloads\Argo Books new screens\12 Pakistan` |

Screens are saved as `<out>\light\<name>.png` and `<out>\dark\<name>.png`. Documents are saved as `<name>.pdf` and `<name>.png` in each theme's folder.

## The sample

`SamplePakistan.cs` builds Zarnigar Textiles, a partnership in Azam Cloth Market registered for sales tax as a wholesaler:

- Five cloth qualities sold by the metre to two garment makers (one in Karachi), a tailor, a bridal studio and a cloth house, with 4% further tax on sales to the unregistered buyers.
- Every invoice posted to FBR through PRAL since 1 October 2026. One December invoice was cancelled in IRIS and replaced; in February one invoice was refused with error 0106, and debit note DN-2027-0001 took returned sheeting off a January invoice.
- Cloth bought from two Faisalabad mills, electricity from LESCO and packing from an unregistered shop, so the return fills rows 1 and 2.
- The returns for October to December 2026 filed and paid by CPR; January 2027 is due on 15 February.

The machine's clock is before the sample's 8 February 2027, so the screens give the windows and the Sales Tax page that day themselves.

## Registering a screen

In `PakistanScreens.cs`:

```csharp
list.Add("09-str7-january", "Sales tax return (STR-7) for January 2027", context => OpenReturnAsync(context, toEnd: false));
```

The name is the design's number, an optional letter, and a few words in lower case, joined by hyphens.
