# ArgoBooks.IePayrollRates

Builds the Irish payroll rate edition for one calendar year, the Irish tax year, from the source files under `Editions/{year}/`, such as `Editions/2027/`. A pay run uses the edition of its pay date's year.

- `edition.json` holds `editionId` (`IE-2027`), `revision`, `effectiveFrom` (1 January), `effectiveTo` (31 December), `checkedOn`, the day the figures were last compared with their sources, and the sources behind the edition as a whole, such as the year's Finance Act.
- `income-tax.json`: the standard and higher rates, the single person cut-off that emergency tax shares out, how many periods of each frequency get that share, and how yearly RPN figures become period figures (`Up` rounds to the cent above, as Revenue's Employers' Guide does).
- `usc.json`: the year's USC bands, the 13,000 exemption, the reduced rate's 60,000 limit and bands, and the 8% emergency rate. Pay runs use the RPN's bands; these are for checks, help text and week 53.
- `prsi.json`: the rate periods (a new period starts on the day a rate changes, and together they cover the year with no gap or overlap), and for weekly, fortnightly, four-weekly and monthly pay the Class A, J and S subclass bands, the PRSI credit and the employer step. Percents are written as on the forms: 4.35 means 4.35%.
- `myfuturefund.json`: the auto-enrolment rates, the 80,000 earnings cap, who NAERSA enrols and the 18:30 deadline on the pay date.
- `benefits.json`: the company car table by CO2 category and business kilometres, the year's reductions, the low kilometres relief, when benefits are taxable, the small benefit exemption, loan rates and the remote working allowance.
- `pensions.json`: the age-related limits on employee contributions, the earnings cap, income continuance and the employer PRSA limit.
- `wages.json`: the minimum wage by age (each youth rate is its share of the adult rate rounded to the cent), board and lodging, statutory sick pay and annual leave.
- `holidays.json`: the year's ten public holidays.
- `deadlines.json`: Revenue's statement, return and payment days, the quarterly limit, late interest, Enhanced Reporting and the pension providers' deadline.
- Every file has a `sources` list. Each source gives `covers` (the figures it gives, with the section or page), `url` and `checked`. Files are read strictly: an unknown field stops the tool.

Run from anywhere inside the repository:

```
dotnet run --project tools/ArgoBooks.IePayrollRates -- build {year} [--website <folder>]
dotnet run --project tools/ArgoBooks.IePayrollRates -- check {year}
```

`build` validates, then writes `ArgoBooks.Core/Resources/Payroll/Ie/{year}.json.gz`, which is built into the app, and with `--website <folder>` the same file at `<folder>/resources/downloads/payroll/ie/{year}.json.gz`, which the app downloads from. The website folder is the website's root, `C:\laragon\www\argo-books-website`. It refuses to replace a website file that has different figures at the same or a higher revision, so raise `revision` when figures change, and it refuses a revision that leaves out a PRSI rate period, frequency or subclass the website file has.

`check` prints the edition's rates, rate periods and counts and the validation result. It always exits 0, so read the output.

A new year is a copy of the last year's folder with `edition.json` renamed and the figures that changed replaced. [docs/IePayrollRateUpdates.md](../../docs/IePayrollRateUpdates.md) says where each year's figures come from and when.
