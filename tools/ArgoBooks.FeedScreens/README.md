# Square, Wise and Qonto Sample Screens

Renders the Square sales sync, Wise statement import and Qonto bank feed screens from the real app, without a window. The app starts in a sandbox with its own settings and temp folder, opens the sample company, dresses it as one of three businesses, and saves each screen as a PNG at 1600×900, scale 1.5, in light and dark.

The design is `docs/superpowers/specs/2027-01-01-square-wise-qonto-design.md` in the main checkout. Screen names follow its numbers.

## Commands

Run from the repository root.

```
dotnet build tools/ArgoBooks.FeedScreens -m:2
dotnet run --project tools/ArgoBooks.FeedScreens --no-build -- --list
dotnet run --project tools/ArgoBooks.FeedScreens --no-build -- --screen 04*,16-qonto-bank-matching-with-receipts
dotnet run --project tools/ArgoBooks.FeedScreens --no-build -- --screen 12* --theme dark --out C:\somewhere
```

| Option | Meaning |
|---|---|
| `--list` | Prints every registered screen, then stops |
| `--screen` | Screen names, comma separated; a name ending in `*` matches every name starting with it |
| `--theme` | `light`, `dark` or `both` (the default) |
| `--out` | The output folder. The default is `Downloads\Argo Books new screens\02 Square Wise and Qonto` |

Screens are saved as `<out>\light\<name>.png` and `<out>\dark\<name>.png`. A screen that throws is saved as `<name>-failed.png` and the run ends with exit code 1.

## The sample

`SampleFeeds.cs` holds the three businesses, each at a few stages:

- Kettle & Crumb Café in Victoria, BC, on Square: not connected, with six days of sales and four payouts waiting on 4 January 2027, synced, and removed in the Square Dashboard on 8 January. Its sales since October are in the books as one sale a day to the customer Square, and its RBC statement is imported to 31 December.
- Lumen Row Studio Ltd in Bristol, on Wise Business with GBP, EUR and USD balances: not connected, connected on 4 January 2027, and waiting for Wise's 90-day approval on 4 March.
- Maison Corbel in Lyon, on Qonto with a main account and a VAT reserve: not connected, connected on 4 January 2027 with receipts on four lines, and ended after 90 days without a sync.

The figures add up: the café's six days come to its four payouts, and each connected account's lines run from its opening balance to the balance on its Settings tab.

## Registering a screen

In `FeedScreens.cs`:

```csharp
list.Add("05-square-sync-status", "Square tab: sync status", c =>
    SettingsAsync(c, Cafe(SquareStage.Synced), CafeNow, "Square", s => s.SquareFeed, scrollTo: "Sync status"));
```

- The name is the design's number, an optional letter, and a few words in lower case, joined by hyphens.
- Each screen gets its business afresh; whatever it changes is put back before the next screen.
