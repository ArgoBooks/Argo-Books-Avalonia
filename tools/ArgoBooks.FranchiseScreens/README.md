# Franchise Pack Sample Screens

Renders the franchise pack's screens from the real app, without a window. The app starts in a sandbox with its own settings and temp folder, opens the sample company, turns the franchise pages on for this run only, and fills the company with one side of a sample franchise system: head office, or one of its locations. Each screen is saved as a PNG at 1600×900, scale 1.5, in light and dark. The royalty statement and the roll-up are saved as a PDF from the app's own renderers, with a PNG of each page.

The design is `docs/superpowers/specs/2027-01-01-franchise-pack-design.md` in the main checkout.

## Commands

Run from the repository root.

```
dotnet build tools/ArgoBooks.FranchiseScreens -m:2
dotnet run --project tools/ArgoBooks.FranchiseScreens --no-build -- --list
dotnet run --project tools/ArgoBooks.FranchiseScreens --no-build -- --screen 06*,14-royalties-page
dotnet run --project tools/ArgoBooks.FranchiseScreens --no-build -- --screen 17* --theme light --out C:\somewhere
```

| Option | Meaning |
|---|---|
| `--list` | Prints every registered screen and document, then stops |
| `--screen` | Screen or document names, comma separated; a name ending in `*` matches every name starting with it |
| `--theme` | `light`, `dark` or `both` (the default) |
| `--out` | The output folder. The default is `Downloads\Argo Books new screens\07 Franchises` |

Screens are saved as `<out>\light\<name>.png` and `<out>\dark\<name>.png`. A screen that throws is saved as `<name>-failed.png` and the run ends with exit code 1. Documents are saved as `<name>.pdf` and `<name>.png` in each theme's folder.

## The samples

The system is Kestrel Smoothie Bar: 14 locations in Ontario and Alberta, head office in Toronto.

- `SampleTemplate.cs`: the company template (27 accounts, 13 menu items, 3 tax codes, a 10-line report and 3 fees) and the 14 locations with their franchisees and agreements. Queen West has an older agreement at a 5% royalty.
- `SampleHeadOffice.cs`: Kestrel Franchising Inc. on Friday 12 February 2027. Every location reported December; twelve have reported January, for $506,887.15 of gross sales and $46,144.99 of fees with tax. Waterloo was reminded on 8 February and Downtown Edmonton has not reported. Liberty Village's debit came back.
- `SampleKensington.cs`: 2287416 Alberta Ltd., the Kensington location in Calgary, on Wednesday 3 February 2027. Its books were started from the template on 14 December 2026 and hold December and January in full. January's gross sales of $47,986.30 give fees of $3,988.91 plus $199.45 of GST. Head office's copy of Kensington's reports is built from these books, so both sides show the same figures.

Each screen sets the day it is shown on, since the franchise pages read today's date for what is due and late.

## Registering a screen

In `PackScreens.cs`:

```csharp
list.Add("04-franchisees-page", "Franchisees page", context => ShowHeadOfficePageAsync(context, PageNames.Franchisees));
```

- The name is the design's number, an optional letter, and a few words in lower case, joined by hyphens.
- A screen says which sample it shows; the company is refilled only when that changes.
