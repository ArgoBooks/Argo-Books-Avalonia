# Made with Argo Books Line Screens

Renders the screens of the design for the "Made with Argo Books" line the free plan prints on the documents a business sends, without a window. The app starts in a sandbox with its own settings and temp folder, opens the sample company as Wren & Finch Print Studio in Peterborough, Ontario, and adds two invoices, a sales receipt, a quote and a purchase order built the way the app's windows build them.

Invoices, the quote and the receipt are rendered by the app's invoice renderer and printed to PDF the way the app prints them: a second copy of the tool opens a web view in a window off the screen, runs the app's print scripts and prints with the app's own print code, so the pages have the app's real margins. The email is pictured by Edge without a window. The purchase order is the app's own PDF. Each document is saved as a PDF with a PNG of each page. The customer's invoice email is saved as a picture, and the upgrade window as a screen at 1600×900, scale 1.5, in light and dark.

The design is `docs/superpowers/specs/2027-01-01-made-with-argo-books-line-design.md` in the main checkout.

## Commands

Run from the repository root.

```
dotnet build tools/ArgoBooks.MadeWithScreens
dotnet run --project tools/ArgoBooks.MadeWithScreens --no-build -- --list
dotnet run --project tools/ArgoBooks.MadeWithScreens --no-build -- --screen 01*,08-upgrade-window-premium-benefits
dotnet run --project tools/ArgoBooks.MadeWithScreens --no-build -- --screen 03* --theme light --out C:\somewhere
```

| Option | Meaning |
|---|---|
| `--list` | Prints every registered screen and document, then stops |
| `--screen` | Screen or document names, comma separated; a name ending in `*` matches every name starting with it |
| `--theme` | `light`, `dark` or `both` (the default) |
| `--out` | The output folder. The default is `Downloads\Argo Books new screens\01 Made with Argo Books line` |

Screens are saved as `<out>\light\<name>.png` and `<out>\dark\<name>.png`. Documents are saved as `<name>.pdf` and `<name>.png` in each theme's folder.

## Registering a screen

In `MadeWithScreens.cs`:

```csharp
list.AddDocument("04-free-plan-quote-with-the-line", "Quote on the free plan, printed to PDF", document => document.SavePrintedPageAsync(html));
list.Add("08-upgrade-window-premium-benefits", "Upgrade window on the free plan", OpenUpgrade);
```

The name is the design's number, an optional letter, and a few words in lower case, joined by hyphens.
