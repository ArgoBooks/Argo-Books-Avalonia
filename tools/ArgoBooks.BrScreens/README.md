# Brazil Sample Screens

Renders the Brazil design's screens from the real app, without a window. The app starts in a sandbox with its own settings and temp folder, opens the sample company as a marketing agency in São Paulo, fills in its books from November 2025 to 14 April 2027, and saves each screen as a PNG at 1600×900, scale 1.5, in light and dark. Each printed DANFSe is saved as a PDF from the app's own invoice HTML, with a PNG of each page.

The design is `docs/superpowers/specs/2027-01-01-brazil-design.md` in the main checkout. Screen names follow its numbers.

## Commands

Run from the repository root.

```
dotnet build tools/ArgoBooks.BrScreens -m:2
dotnet run --project tools/ArgoBooks.BrScreens --no-build -- --list
dotnet run --project tools/ArgoBooks.BrScreens --no-build -- --screen 06*,09-simples-nacional
dotnet run --project tools/ArgoBooks.BrScreens --no-build -- --screen 12* --theme dark --out C:\somewhere
```

| Option | Meaning |
|---|---|
| `--list` | Prints every registered screen and document, then stops |
| `--screen` | Screen or document names, comma separated; a name ending in `*` matches every name starting with it |
| `--theme` | `light`, `dark` or `both` (the default) |
| `--out` | The output folder. The default is `Downloads\Argo Books new screens\09 Brazil` |

Screens are saved as `<out>\light\<name>.png` and `<out>\dark\<name>.png`. Documents are saved as `<name>.pdf` and `<name>.png` in each theme's folder.

## The sample

`SampleBrazil.cs` builds Lume Comunicação Ltda., a marketing agency under the Simples Nacional:

- Three monthly retainers in São Paulo and a project a month for a brewery in Curitiba, a farm machinery dealer in Campinas or an optician in São Paulo.
- NFS-e through the national system from 1 November 2026. In February 2027 one NFS-e was cancelled; in March the Campinas customer withheld ISS on a fair stand; in April one DPS was refused with rule E0015.
- Pró-labore, salaries and FGTS as payroll categories, so the Fator R keeps the agency in Anexo III.
- The DAS for November 2026 to February 2027 marked as paid, and the contador's Domínio codes filled in.

The machine's clock is months before the sample's 14 April 2027, so the screens give the windows and the Simples Nacional page that day themselves.

## Registering a screen

In `BrazilScreens.cs`:

```csharp
list.Add("10-das-march", "DAS for March 2027, how it is worked out", context => OpenDasAsync(context, toEnd: false));
```

The name is the design's number, an optional letter, and a few words in lower case, joined by hyphens.
