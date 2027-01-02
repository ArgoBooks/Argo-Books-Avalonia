# Spain Sample Screens

Renders the Spain design's screens from the real app, without a window. The app starts in a sandbox with its own settings and temp folder, opens the sample company as one of two Spanish businesses, fills in its 2026 books, and saves each screen as a PNG at 1600×900, scale 1.5, in light and dark. The printed facturas are saved as a PDF from the app's own invoice HTML, with a PNG of each page.

The design is `docs/superpowers/specs/2027-01-01-spain-design.md` in the main checkout. Screen names follow its numbers.

## Commands

Run from the repository root.

```
dotnet build tools/ArgoBooks.EsScreens -m:2
dotnet run --project tools/ArgoBooks.EsScreens --no-build -- --list
dotnet run --project tools/ArgoBooks.EsScreens --no-build -- --screen 14*,23-norma-43-bank-matching
dotnet run --project tools/ArgoBooks.EsScreens --no-build -- --screen 10* --theme dark --out C:\somewhere
```

| Option | Meaning |
|---|---|
| `--list` | Prints every registered screen and document, then stops |
| `--screen` | Screen or document names, comma separated; a name ending in `*` matches every name starting with it |
| `--theme` | `light`, `dark` or `both` (the default) |
| `--out` | The output folder. The default is `Downloads\Argo Books new screens\03 Spain` |

Screens are saved as `<out>\light\<name>.png` and `<out>\dark\<name>.png`. Documents are saved as `<name>.pdf` and `<name>.png` in each theme's folder.

## The sample

`SampleSpain.cs` builds both businesses and their 2026:

- Lucía Ferrer Puig, a graphic designer in València in her second year as an autónoma. Her business customers withhold IRPF at 7%, VERI*FACTU is on from 1 September 2026, one record was accepted with errors, and one invoice was corrected by a factura rectificativa.
- Tostadores del Rastro S.L., a coffee roaster's shop in Madrid. It sells coffee at 10%, rents its premises, pays a gestoría and a photographer with IRPF withheld, and imports December's bank statement as a Norma 43 file written by `Norma43Sample.cs`.

Every figure on the returns comes from these books through the app's own services.

## Registering a screen

In `SpanishScreens.cs`:

```csharp
list.Add("14-modelo-303-designer", "Modelo 303, fourth quarter 2026, designer", context => OpenReturnAsync(context, SpanishBusiness.Designer, "303", 4));
```

- The name is the design's number, an optional letter, and a few words in lower case, joined by hyphens.
- Each screen gets its business afresh.
