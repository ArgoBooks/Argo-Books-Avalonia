# ArgoBooks.SalesTaxRules

Builds each country's sales tax rules file from the sourced files under `Countries/{CC}/`.

- `Countries/{CC}/rules.json` holds the country's rules. `{ "implemented": false }` marks a stub and `{ "dropped": true, "reason": "..." }` a country taken off the list. Both are skipped by `build`.
- `Countries/{CC}/regions/*.json` (optional) add `agencies`, `parts`, `codes`, `thresholds` and `sources` to the country's file, so several people can fill regions without touching one file.
- Files are read strictly: an unknown field stops the tool.

```
dotnet run --project tools/ArgoBooks.SalesTaxRules -- build {CC|all} [--website <folder>]
dotnet run --project tools/ArgoBooks.SalesTaxRules -- check {CC|all}
```

`build` validates, then writes `ArgoBooks.Core/Resources/SalesTax/{CC}.json.gz` and, with `--website`, the same file there. It refuses to replace a website file that has different content at the same or a higher revision, so raise `revision` when the rules change. `build all --website` also writes `index.json`.

`check` prints `ready`, `stub` or `dropped` for each country, with the revision, `reviewBy` and validation result, and always exits 0.
