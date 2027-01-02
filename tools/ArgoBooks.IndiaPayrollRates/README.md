# ArgoBooks.IndiaPayrollRates

Builds the Indian payroll rate edition for one tax year (1 April to 31 March) from the source files under `Editions/{fileId}/`, where `fileId` is the tax year, such as `2026-27`.

- `edition.json` holds `editionId` (`IN-2026-27`), `revision`, `effectiveFrom` and `effectiveTo`.
- `income-tax.json`, `provident-fund.json`, `esi.json` and `wages.json` hold the central figures. `wages.json` has the Labour Codes' half-of-pay limit and the overtime rate.
- The PF, ESI and wages files list their `sources`, each with what it `covers`, its `url` and `checked`. `checked` is true only for a figure read on a government page; the pay run asks the user to confirm the rest before paying.
- `professional-tax/{ST}.json` and `labour-welfare-fund/{ST}.json` hold one state's Professional Tax and one state's Labour Welfare Fund, named by the state's two-letter code such as `MH`. A file is a list of dated versions, or a single object when nothing changes. A state with no file has no such levy; a file with `"levied": false` records that it is known to have none. Every version names its sources and says whether its figures were read on an official page (`checked`); unchecked figures make the app ask the owner to confirm them before paying.
- Files are read strictly: an unknown field stops the tool.

Run from anywhere inside the repository:

```
dotnet run --project tools/ArgoBooks.IndiaPayrollRates -- build {fileId} [--website <folder>]
dotnet run --project tools/ArgoBooks.IndiaPayrollRates -- check {fileId}
```

`build` validates, then writes `ArgoBooks.Core/Resources/Payroll/India/{fileId}.json.gz`, which is built into the app, and with `--website` the same file there. It refuses to replace a website file that has different figures at the same or a higher revision, so raise `revision` when figures change. The website folder is `C:\laragon\www\argo-books-website\resources\downloads\payroll\india`, which the app downloads from.

`check` prints the revision, the states the edition holds and the validation result. It always exits 0, so read the output.

A test compares the built-in edition with what its source folder builds, so run `build` after changing any source file.
