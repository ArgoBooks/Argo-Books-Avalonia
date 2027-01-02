# ArgoBooks.ZaPayrollRates

Builds the South African payroll rate edition for one tax year (1 March to the end of February) from the source files under `Editions/{year}/`, where `year` is the year the tax year ends: `2027` is 1 March 2026 to 28 February 2027, and its edition is `ZA-2027`.

Each folder holds:

- `edition.json`: `editionId`, `revision`, `effectiveFrom`, `effectiveTo` and `carriedForward` (true while the edition repeats last year's figures because SARS hasn't published the new tables).
- One file per section: `income-tax.json`, `allowances.json`, `fringe-benefits.json`, `uif.json`, `sdl.json`, `eti.json`, `minimum-wage.json`, `bcea.json`, `coida.json`, `holidays.json` and `due.json`.
- Every section file lists its `sources`, each with what it `covers` and its `url`. A figure nobody could confirm on an official page is left out, and the app refuses to work that figure out for the dates it would cover.
- Figures that change during a year (the official rate of interest, the UIF ceiling, the minimum wage, the ETI tables and floor, the BCEA earnings threshold) are lists of `from` dates and values. The entry in force on a date is the last one starting on or before it, so an entry from an earlier year stays in the list for as long as it applies.
- `holidays.json` lists every public holiday in the tax year. A holiday on a Sunday is listed with the Monday after it, which is also a holiday.
- Files are read strictly: an unknown field stops the tool.

Run from anywhere inside the repository:

```
dotnet run --project tools/ArgoBooks.ZaPayrollRates -- build {year} [--website <website folder>]
dotnet run --project tools/ArgoBooks.ZaPayrollRates -- check {year}
dotnet run --project tools/ArgoBooks.ZaPayrollRates -- roll {from year} {to year}
```

`build` validates, then writes `ArgoBooks.Core/Resources/Payroll/Za/{year}.json.gz`, which is built into the app, and with `--website` the same file at `resources/downloads/payroll/za/{year}.json.gz` under the website folder, `C:\laragon\www\argo-books-website`, which the app downloads from. It refuses to replace a website file that has different figures at the same or a higher revision, so raise `revision` when figures change.

`check` validates without writing anything. It exits 0 when the edition passes and 1 with each problem listed when it doesn't.

`roll` copies one year's folder into a new one as a carried-forward edition: revision 0, `carriedForward` true and the new tax year's dates. Every figure stays as it was. Holidays and due dates are copied unchanged, so `check` fails until you edit `holidays.json` and `due.json` for the new year.

A test compares each built-in edition with what its source folder builds, so run `build` after changing any source file.

## The February 2027 update

The app ships `ZA-2028` (1 March 2027 to 29 February 2028) carried forward from 2027, so March 2027 pay runs work before the new tables are in. Once the Budget is out and SARS publishes the 2028 tables:

1. Edit the files in `Editions/2028/` with the new figures, and add each page you read to that file's `sources`:
   - `income-tax.json`: the brackets, rebates, thresholds, medical credits and retirement cap (SARS "Rates of tax for individuals" and the 2028 employees' tax guide). The validator checks that each bracket's base follows from the brackets below it and that each threshold is where bracket tax meets the rebates, so a mistyped figure is caught.
   - `allowances.json`: the kilometre rate and subsistence amounts (the 2028 allowances guide and SARS's "Rates per kilometre" schedule).
   - `fringe-benefits.json`: add an `officialRates` entry for any repo rate change since the last one (SARS Interest Rates Table 3).
   - `minimum-wage.json`: add the national minimum wage and the public works rate from 1 March 2027 once they are gazetted.
   - `uif.json`, `sdl.json`, `eti.json`, `bcea.json`, `coida.json`: add a dated entry or change a figure only where the Budget or a notice changed it. COIDA's maximum earnings for 2027/28 come from the Compensation Fund's notice, usually in April.
   - `due.json`: set `interimOpens` once SARS announces the interim EMP501 window, and correct any other date SARS or the Compensation Fund announces.
2. In `edition.json`, set `revision` to 1 and `carriedForward` to false.
3. Run `check 2028` until it passes, then `build 2028 --website C:\laragon\www\argo-books-website`.
4. Run the South African rate tests (`dotnet test ArgoBooks.Tests --filter "FullyQualifiedName~Payroll.Za.Rates"`). `ZaEditionValuesTests`, `ZaPayrollRateServiceTests` and `ZaPayrollRateUpdateServiceTests` expect the built-in 2028 edition to be carried forward at revision 0, so change those checks to the new revision in the same commit.
5. Commit the edition files and the rebuilt `2028.json.gz` in this repository, and commit and deploy the website file. Apps already installed download revision 1 the next time payroll opens and correct the tax on March's pays in the next pay run.

Roll the next year the same way after the 2028 update: `roll 2028 2029`, then edit `holidays.json` and `due.json` for 1 March 2028 to 28 February 2029 and build it.
