# ArgoBooks.SalesTaxRules

Builds each country's sales tax rules file from the sourced files under `Countries/{CC}/`. The full process for a rule change, including where the sources live, the revision and format version rules, the upload and the drop rule, is in [docs/SalesTaxRuleUpdates.md](../../docs/SalesTaxRuleUpdates.md).

- `Countries/{CC}/rules.json` holds the country's rules. `{ "implemented": false }` marks a stub and `{ "dropped": true, "reason": "..." }` a country taken off the list. A stub is skipped by `build`. A dropped country is left out of the build and the index, and `build` deletes its embedded and website files.
- `Countries/{CC}/regions/*.json` (optional) add `agencies`, `parts`, `codes`, `thresholds` and `sources` to the country's file, so several people can fill regions without touching one file. The US uses one per state.
- Files are read strictly: an unknown field stops the tool.
- The folder name must equal the `country` in `rules.json`.

Run from anywhere inside the repository:

```
dotnet run --project tools/ArgoBooks.SalesTaxRules -- build {CC|all} [--website <folder>]
dotnet run --project tools/ArgoBooks.SalesTaxRules -- check {CC|all}
```

`build` validates, then writes `ArgoBooks.Core/Resources/SalesTax/{CC}.json.gz` and, with `--website`, the same file there. It refuses to replace a website file that has different content at the same or a higher revision, so raise `revision` when the rules change. Only `build all --website` writes `index.json`, so use it even when one country changed. The website folder is `C:\laragon\www\argo-books-website\resources\downloads\sales-tax`.

`check` prints `ready`, `stub` or `dropped` for each country. A ready line holds the revision, `reviewBy` and the validation result, with each problem listed under it, then any warnings. It always exits 0, so read the output. `build` prints the same warnings but still writes the file.
