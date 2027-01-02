# ArgoBooks.SgPayrollRates

Builds the Singapore payroll rate edition for one calendar year from the source files under `Editions/{year}/`, such as `Editions/2026/`. A pay run uses the edition of its wage month's year.

- `edition.json` holds `editionId` (`SG-2026`), `revision`, `effectiveFrom` (1 January), `effectiveTo` (31 December) and `checkedOn`, the day the figures were last compared with their sources.
- `cpf.json`: the OW ceiling, the annual salary ceiling the AW ceiling is worked out from, the wage limits (no CPF up to 50, the employee share from 500, the full rate from 750), CPF's Tables 1 to 5 with a band per age group, late payment interest and the due day. Employer and employee rates are percents, and so is `phaseIn`, the employee's share of wages above 500 while the rate phases in: 60 for CPF's 0.6 (TW - 500).
- `funds.json`: the CDAC, ECF, MBMF and SINDA tables by total wages, each band's `upTo` rising and the last one open, MBMF's two parts, the CPF payment code of each fund, and the wages at or below which no fund is taken.
- `sdl.json`: the Skills Development Levy rate, wage cap, minimum and maximum, and the PayNow UEN for a month when nobody has CPF.
- `employment-act.json`: the Part 4 salary limits, overtime rules, payment deadlines, deduction limits and annual leave days by year of service.
- `holidays.json`: the year's public holidays on the days MOM gives them, before any move off a rest day.
- `ir8a.json`: IRAS's import template address and the text of its cell A1, the 44 headers of its row 5 exactly as IRAS wrote them (spaces included), the banks of its dropdown with IRAS's bank codes, the Auto-Inclusion Scheme threshold, the due date and the records allowed in one file.
- `ir21.json`: the tax clearance limits and deadlines.
- Every file except `edition.json` has a `sources` list of web addresses, which the edition keeps in its own `sources`. Files are read strictly: an unknown field stops the tool.

Run from anywhere inside the repository:

```
dotnet run --project tools/ArgoBooks.SgPayrollRates -- build {year} [--website <folder>]
dotnet run --project tools/ArgoBooks.SgPayrollRates -- check {year}
```

`build` validates, then writes `ArgoBooks.Core/Resources/Payroll/Sg/{year}.json.gz`, which is built into the app, and with `--website <folder>` the same file at `<folder>/resources/downloads/payroll/sg/{year}.json.gz`, which the app downloads from. The website folder is the website's root, `C:\laragon\www\argo-books-website`. It refuses to replace a website file that has different figures at the same or a higher revision, so raise `revision` when figures change, and it refuses a revision that leaves out a CPF table, a band or a fund the website file has.

`check` prints the edition's tables, funds and counts and the validation result. It always exits 0, so read the output.

A new year is a copy of the last year's folder with `edition.json` renamed and the figures that changed replaced: CPF's new rate tables (published as a PDF on cpf.gov.sg each year), MOM's public holidays for the year, and anything else the sources say has changed. Then run `build {year}`.
