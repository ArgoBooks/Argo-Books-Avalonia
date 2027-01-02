# Irish payroll rate updates

The Irish rates are data, not code, so an update is a file rather than a release. This is the Irish counterpart of [PayrollRateUpdates.md](PayrollRateUpdates.md), which covers Canada, and [UsPayrollRateUpdates.md](UsPayrollRateUpdates.md), which covers the US.

Most of what an Irish payslip needs never goes in the file at all. Each employee's tax credits, standard rate cut-off, USC bands and LPT arrive in their Revenue Payroll Notification (RPN), which the app imports before every pay run. The edition holds what the RPN doesn't: PRSI, the emergency tax cut-off, the USC limits used for checks, MyFutureFund, benefit in kind, pension limits, the minimum wage, sick pay, public holidays and Revenue's deadlines.

## Editions

One edition covers one calendar year, because the Irish tax year is the calendar year. The source folder is `2027` and the edition id inside the files is `IE-2027`. There is no 2026 edition, so a pay date before 2027 can't be run.

The app refuses a pay run whose pay date no edition covers. It never falls back to the year before, so nothing is worked out on last year's rates, but payroll stops until the file is there.

## Where things live

| | Where | Who it serves |
|---|---|---|
| **Source data** | `tools/ArgoBooks.IePayrollRates/Editions/{year}/` in this repo | You. This is what you edit. |
| **Built-in copy** | `ArgoBooks.Core/Resources/Payroll/Ie/{year}.json.gz` in this repo | A fresh or offline install, which works from this until it can reach the server. |
| **Upload** | `resources/downloads/payroll/ie/{year}.json.gz` in the website repo (`C:\laragon\www\argo-books-website`) | Everyone already running the app. A new year or a corrected figure reaches them without an app release. |

Do both of the last two. Uploading alone leaves a new install without the edition until it syncs. Committing alone means nobody gets it until they update the app. The tool's [README](../tools/ArgoBooks.IePayrollRates/README.md) lists the ten source files and what each holds. Never edit the `.json.gz` by hand.

## The yearly calendar

The new year's figures come out in three steps, and the edition has to be on the server before the first December pay run with a January pay date, because Revenue says that run must already use the new year's RPN.

| When | What happens | What to do |
|---|---|---|
| Early October | The Budget announces the next year's changes: tax bands and credits, USC bands, PRSI rates and thresholds, the car benefit reductions. The minimum wage order for 1 January is usually made the same month (in 2026, on 15 October). | Copy last year's folder to the new year, rename the id in `edition.json`, and change the figures the Budget, the Social Welfare Bill and the minimum wage order give. Add the year's ten public holidays. |
| November to December | The Finance Bill and the Social Welfare Bill pass the Dáil, and the President signs them, usually in December. | Check every changed figure against the Bills as passed. Point the sources at the passed text. |
| From 7 December | Revenue makes the new year's RPNs available and publishes its Employer Notice for the year (in 2026, on 15 December). | Build and upload by 7 December. Then read the Employer Notice: it restates the PRSI, USC and benefit changes and any change to week 53, emergency tax or Enhanced Reporting. If anything differs from the edition, fix it and raise `revision`. |
| January | The Department of Social Protection publishes the new SW14, its PRSI rates and user guide. | Check the PRSI bands and credits against it. If anything differs, fix it and raise `revision`. |

A rate that changes during the year, as PRSI did on 1 October 2026 and does again on 1 October 2027, is a second PRSI rate period in the same edition, from that day to 31 December. The periods must cover the year with no gap or overlap, and the tool refuses a folder whose periods don't.

## Where each figure comes from

| File | Figures | Source to check each year |
|---|---|---|
| `income-tax.json` | Standard and higher rate, the single person cut-off, emergency tax periods, period rounding | The Finance Act (section 15 of the Taxes Consolidation Act), Revenue's Employers' Guide to PAYE, Tax and Duty Manual Part 42-04-35A, sections 9.3.1 and 9.5.2 |
| `usc.json` | Bands, the 13,000 exemption, the reduced rate limit, emergency rate | The Finance Act (section 531AN), Tax and Duty Manual Part 18D-00-01, the Employer Notice |
| `prsi.json` | Rate periods, Class A, J and S bands, credits, employer step | The Social Welfare Act, the DSP's Class A rates page, SW14, the Employer Notice |
| `myfuturefund.json` | Contribution rates, earnings cap, ages, deadline | gov.ie's auto-enrolment pages for employers. The rates step up in 2029, 2032 and 2035. |
| `benefits.json` | Car table, reductions, low kilometres relief, small benefits, loans, remote working | Revenue's benefit in kind pages. The category reduction falls to 2,500 in 2028. The electric car reduction covers cars made available up to the end of 2027, so check whether a later Finance Act extends it. |
| `pensions.json` | Age-related limits, earnings cap, income continuance | Employers' Guide section 3.2 |
| `wages.json` | Minimum wage and youth rates, board and lodging, sick pay, annual leave | The National Minimum Wage Order on the Irish Statute Book, Citizens Information |
| `holidays.json` | The ten public holidays | Citizens Information's public holidays page |
| `deadlines.json` | Statement, return and payment days, quarterly limit, interest, Enhanced Reporting, pension providers | Employers' Guide chapters 14 and 18, Revenue's return and payment due dates page, the Pensions Authority |

Every figure's file lists its sources with what each covers, its web address and the day it was checked. When you change a figure, update the source that covers it and its `checked` date, and save a text copy of any new official source in `C:\Users\evand\Desktop\Tax sources\Payroll sources\IE\`, not in git. Add a row for it to `docs/sources/ie-payroll/_manifest.md`, then copy the manifest into that folder again.

Some figures are worked out rather than printed, and the source entry says so: every four-weekly PRSI figure is four times the weekly one, the fortnightly, four-weekly and monthly PRSI credits taper from the start of AX to nothing at its top, and the youth minimum wages are their share of the adult rate rounded to the cent. The tool checks the credit and youth rate arithmetic, so a mistyped figure stops the build.

## Building and uploading

```
dotnet run --project tools/ArgoBooks.IePayrollRates -- check {year}
dotnet run --project tools/ArgoBooks.IePayrollRates -- build {year} --website C:\laragon\www\argo-books-website
```

`check` prints the edition's figures and every problem the validator finds. `build` refuses an edition with any problem, then writes the built-in copy and the website copy. Commit both, and deploy the website.

**Amending an edition means raising its `revision` by one** in `edition.json` before you build. An app replaces an edition it already holds only with a higher revision, and `build` refuses to replace a website file with different figures at the same revision. A revision may not drop a PRSI rate period, frequency or subclass that the published copy has, because pay in it would be charged at no rate; the tool and the app both refuse such a file.

## How the app picks an edition

`IePayrollRateService` loads the editions built into the app and the ones in its cache folder, `PayrollIe`, and uses a cached copy only when its revision is higher than the built-in one's. A cached copy is checked by the validator before it is used. `FallBackToEmbedded` lets a pay run that trips over a downloaded edition switch to the built-in copy until the app restarts.

`IePayrollRateUpdateService` downloads `{server}/resources/downloads/payroll/ie/{year}.json.gz`. `CheckForUpdateOnce` asks for the current year's file once per run of the app, when a payroll page first calls it, and `TryUpdateForDateAsync` asks for a pay date's year. It writes the file to the cache only if it is a valid edition, its id matches the year asked for, its revision is higher than the one held, the validator finds no problem and it drops nothing. Every refusal leaves the cache as it was.
