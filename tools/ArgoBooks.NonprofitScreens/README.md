# Nonprofit Pack Sample Screens

Renders the nonprofit pack's screens from the real app, without a window. The app starts in a sandbox with its own settings and temp folder, opens the sample company, turns the nonprofit pages on for this run only, and fills the company with one of two sample organizations. Each screen is saved as a PNG at 1600×900, scale 1.5, in light and dark. Receipts, acknowledgment letters, the grant report, the statements and the Gift Aid declaration are saved as a PDF from the app's own renderers, with a PNG of each page.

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
- The UK Gift Aid declaration is built in `PackScreens.cs` for Hollins Lane Community Garden in Sheffield.

Each sample's figures add up to the design's statement. The signature on receipts is the signatory's name in a script face, written beside the company file as an uploaded signature would be.

## Registering a screen

In `PackScreens.cs`:

```csharp
list.Add("03-grants-page", "Grants page", context => ShowPageAsync(context, PageNames.Grants));
```

- The name is the design's number, an optional letter, and a few words in lower case, joined by hyphens.
- A screen says which sample it shows; the company is refilled only when that changes.
