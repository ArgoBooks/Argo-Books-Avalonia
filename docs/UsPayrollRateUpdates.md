# US payroll rate updates

The US rates are data, not code, so an update is a file rather than a release. This is the US counterpart of [PayrollRateUpdates.md](PayrollRateUpdates.md), which covers Canada.

Unlike Canada, where CRA publishes one set of tables, the US has the IRS, 50 states, DC and a long tail of local taxes, each with its own guide and its own calendar. An update is therefore a sweep: copy the last edition forward, then bring each jurisdiction up to date from its own source.

## Editions

Rates come in half-year **editions** named by the month they start: `2026-07` runs July 1 to December 31, `2027-01` runs January 1 to June 30. Inside the files the edition id carries a prefix, `US-2027-01`.

| Edition | Takes effect | Do the work |
|---|---|---|
| `YYYY-01` | January 1 | December |
| `YYYY-07` | July 1 | June |

Most states publish new withholding guides for January in November and December, and the IRS publishes Publication 15-T for the new year in December. Some states publish late, which is why an edition can go out with a few states carried forward (below).

The app refuses to run a pay run on a date no edition covers. It never falls back to the previous edition, so nothing incorrect is calculated, but payroll stops until the file is there.

## Where things live

| | Where | Who it serves |
|---|---|---|
| **Source data** | `tools/ArgoBooks.UsPayrollRates/Editions/{edition}/` in this repo | You. This is what you edit. |
| **Embedded copy** | `ArgoBooks.Core/Resources/Payroll/Us/{edition}.json.gz` in this repo | A fresh or offline install, which calculates from this until it can reach the server. |
| **Upload** | `resources/downloads/payroll/us/{edition}.json.gz` in the website repo (`C:\laragon\www\argo-books-website`) | Everyone already running the app. A rate fix reaches them without an app release. |

Do both of the last two. Uploading alone leaves a new install without the edition until it syncs. Committing alone means nobody gets it until they update the app.

The source folder for an edition holds:

- `edition.json`: the edition id, `revision`, and the effective dates
- `federal.json`: income tax, Social Security, Medicare, FUTA and the other federal figures, with the `year` they are for
- `deductions.json`: the `year` its limits are for, the yearly limits, and how each deduction kind (401k, HSA and so on) is taxed
- `states/{ST}.json`: one file per state and DC, 51 in all. A file can hold an array of dated versions, each with its own `effectiveFrom`, for a state that changes its rates mid-edition. Ohio's 2026-07 file has two. The KY and SC files, and Ohio's 2027-01 file, are arrays holding a single entry.
- `local/{ST}.json`: local areas, collectors, ZIP and Census lookups, for the states that have local taxes. AL, CO, DE, IN, KY, MD, MI, MO, NY, OH, OR, PA and WV today.

The `.json.gz` is built from these. Never edit it by hand.

### File format version

`build` writes `formatVersion` into every edition: the number of the file layout, `UsPayrollRateTable.CurrentFormatVersion` in the app. An app refuses a downloaded or cached edition whose `formatVersion` is higher than the one it was built with, and keeps the copy built into it instead, because a newer layout may hold rules it would read wrongly.

The app reads an edition leniently: a field it doesn't know is ignored, so an older app can read a file that a later release added an optional field to. Raise `CurrentFormatVersion` by one only for a change an older app would misread: a field renamed or removed, a field whose meaning or units change, or a new field the new figures depend on, which an older app would ignore and so calculate wrongly. A new optional field, a new state or local area, and changed figures do not need a raise. Give a new optional property `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]`, so a file that doesn't use it doesn't carry it. After a raise, installed apps keep their built-in editions until they update, so upload a raised file only once the release that reads it is out.

The rate tool is strict where the app is lenient. `build` and `check` read every source file, refusing any field the model doesn't have, and try each state's formula, refusing any field the state's code doesn't read, so a misspelt field stops the build instead of reading as zero.

## How the app picks an edition

`UsPayrollRateService` (in `ArgoBooks.Core/Services/Payroll/Us/Rates`) loads two places: the editions embedded in the app, then a cache folder the app downloaded into. For each edition id it uses a cached copy only when its **`revision` is higher** than the built-in copy's. On a tie or lower, the built-in copy is used and the cached file is passed over without being checked, so a file left over from before an app update costs nothing. A pay date is matched to the edition whose effective dates cover it.

A cached file newer than the built-in copy is checked again when it is first loaded in a run of the app, and again only if it changes, the same way as a download (below), because an older or newer app may have written it. A file downloaded in the same run was checked before it was written, so it isn't checked again. Downloads are checked off the screen's thread. A cached file that fails, or can't be checked at all, is ignored and the built-in copy is used. If a pay run still trips over a downloaded or cached edition, it is worked out again on the built-in copy, and if that works the app keeps the built-in copy of that edition until it restarts. If the built-in copy fails too, the downloaded copy stays in use, and its own error goes to the error log, since the screen shows the built-in copy's.

**Amending an edition means raising its `revision` by one**, in `edition.json`, before you build. A corrected file uploaded with the same revision reaches only installs that never had the edition, and `build` refuses to replace a website file with different figures at the same revision. A new edition starts at revision 0.

`UsPayrollRateUpdateService` downloads `{server}/resources/downloads/payroll/us/{edition}.json.gz`. It checks once per run of the app for today's edition, the first time the Employees or Pay Runs page opens; once per edition per run when a pay run opens on that edition, to pick up a correction; and when a pay run meets a date no loaded edition covers. The file name comes from the pay date (`2027-01` for January to June, `2027-07` after), so it has to be exact.

**It refuses far more than it accepts, and every refusal leaves the cache alone.** A download is written only if it:

- is a valid gzip of the right JSON, with an edition id matching the file name that was asked for
- passes `UsPayrollRateValidator` (below)
- keeps every state and local area the built-in copy of that edition has
- has a `revision` higher than the copy the app already holds, which is checked first, since most checks find the revision already held

**Retire a local area, never delete it.** An employee saved with an area the new revision lacks could no longer be paid, so a revision that drops one is refused. Set `"retired": true` on an area that no longer levies its tax: the app stops offering it, and an employee saved with it is asked to pick their local tax again.

A 404, an offline machine or a captive portal is ignored. **A rejected file is invisible to the customer**, so check before uploading, not after. `build` runs the same validator and refuses to write a file that fails.

The validator checks the structure: the format version, federal figures above zero, federal and deduction `year` equal to the edition's year, the effective dates matching the half-year the id names, state keys of two letters, each state entry naming its own state, local areas with unique ids pointing at collectors that exist, five digit ZIP keys, ZIP and Census lookups that point at local areas that exist, ascending federal bracket rows starting at 0, and known due-date rules.

It then works out a sample pay with every state's withholding and every local area that isn't retired, at each pay frequency, for a resident and a nonresident. A formula that throws or a negative result refuses the file. `build` and `check` also refuse a formula field the state's code doesn't read; the app ignores one. A state with no entries passes, and the reminder then treats it as missing. It does **not** check the numbers against the IRS or a state. A file can pass every check and still carry last year's figures.

## The reminder

`cron/payroll_rate_reminder.php` in the website repo emails the admin. The US part looks at `resources/downloads/payroll/us/{edition}.json.gz` on the server.

- **10th to 20th of December and June:** a "prepare" email for the coming edition, once.
- **29th to 31st of December, and 28th to 30th of June:** a "final" email for the coming edition, once.
- **The 10th of every month:** a "still carried forward" email for the edition in force, once a month.

The coming-edition emails are sent only if its US file is not complete. It counts as incomplete when the file is not on the server, names another edition inside, has no federal section, has federal figures or deduction limits for another year, is missing any of the 50 states and DC, or still holds a state or local file marked `"carriedForward": true`. The monthly email is sent while the edition in force still holds carried-forward states or local files. Each email names the missing states, the carried-forward states and the carried-forward local files, and the reminder goes silent once the file is complete.

## Carried forward and stubs

Two kinds of file are not fully up to date, and `check` reports both.

**Carried forward.** `roll` marks every state file and every local file `"carriedForward": true`, since each is a copy of the last half-year until someone checks it. When you update a state, remove the flag, which is how it drops off the reminder's list. When a state has not published its new rules by the time you build, leave the flag on and put a `sources` entry saying so, as the Alabama file does: "No 2027 Alabama booklet or A4 is published yet; the 2026 rules and unemployment figures are repeated". For a file that holds an array (KY, OH, SC), the flag goes in the first entry, because that is the only one `check` and the reminder read.

A local file loses the flag when its builder writes it afresh (step 4), except New York's, whose builder keeps the hand-entered tables and the flag: remove it by hand once the tables are updated.

**Stubs.** A state file reading `{ "state": "AZ", "name": "Arizona", "hasIncomeTax": true, "implemented": false }` is not built yet. The assembler leaves it out of the edition entirely, so it counts as missing. No state is a stub in either edition today.

## Sources

Every state file has a `sources` list: the title, edition and URL of each document the figures came from. **That list is where you start.** To update a state, open its file, open the documents it names, and look for the newer edition of each.

The official documents are kept on disk at `C:\Users\evand\Desktop\Tax sources\US payroll sources`, in `federal/`, `states/{ST}/`, `local/{ST}/`, `programs/` and `census/`. The `_manifest-*.md` files at the top list each file with the URL it was downloaded from, so a manifest tells you where to fetch the newer one. `_manifest-sweep-2027.md` is the most recent sweep. The documents stay out of git, but copies of the manifests are kept in `docs/sources/us-payroll/`, so the list of URLs survives if the folder is lost. Copy a manifest there again when you change it.

**The main source for each kind of figure**

| Figure | Where it comes from |
|---|---|
| Federal income tax withholding | IRS [Publication 15-T](https://www.irs.gov/pub/irs-pdf/p15t.pdf), Federal Income Tax Withholding Methods. The new year's edition appears in December. |
| Social Security and Medicare rates, wage base, FUTA, deposit rules | IRS [Publication 15](https://www.irs.gov/pub/irs-pdf/p15.pdf) (Circular E). The Social Security wage base also comes from the SSA announcement in the autumn. |
| Retirement and HSA limits | The IRS notice for next year's retirement amounts (Notice 2026-66 for 2027) and the HSA revenue procedure, plus Publication 15-B. |
| W-2 and W-3 | The IRS form instructions, and the SSA EFW2 and EFW2C specifications for the e-file format. |
| State income tax withholding | The state revenue department's employer withholding guide, formula or tax tables. A state with a formula (CA, NY, NJ, PA, OH, IL) is read from its formula document, not from a wage-bracket table. |
| State unemployment (SUI) wage base and new-employer rate | The state's unemployment agency, usually a rate notice or the employer rates page. The agency for each state is named in its file under `unemploymentAgency`. |
| Cross-check on every state's SUI figures | The Department of Labor's [Significant Provisions of State Unemployment Insurance Laws](https://oui.doleta.gov/unemploy/content/sigpros/2020-2029/July2026.pdf), published for January and July. |
| State programs (paid family leave, SDI and similar) | The program's own agency. The files are in `programs/` in the sources folder. |
| New-hire reporting | The state's new hire center, named in `newHire.url`. |
| Local income and head taxes | The agency that runs the tax. PA's DCED register, Ohio's Department of Taxation school district and municipal lists, the Michigan, Maryland, Oregon, Kentucky, Indiana, Missouri, West Virginia, Delaware, Colorado and New York local pages. Each `Local/{ST}LocalBuilder.cs` names the exact files it reads. |

**Local files are generated.** Each state's builder in `tools/ArgoBooks.UsPayrollRates/Local` writes `local/{ST}.json` from the downloaded sources, the figures it holds in its own code, and the Census files:

```powershell
dotnet run --project tools/ArgoBooks.UsPayrollRates -- local PA --sources "C:\Users\evand\Desktop\Tax sources\US payroll sources" --edition 2027-01
```

Only New York's file is partly edited by hand: its New York City and Yonkers tables. Its builder keeps them and rewrites only the ZIP and Census maps. Every other local file is rewritten whole, so a hand edit to it is lost on the next run. Many builders hold figures or file names for specific editions in their code, so check them before running `local` for a new edition (step 4 lists them).

**ZIP suggestions.** The builders match each area to ZIP codes through the Census 2020 ZIP code relationship files, by the land the two share. A pair is kept when the area holds at least 1% of the ZIP's land, or the ZIP holds at least 5% of the area's land, so a sliver of a big ZIP doesn't suggest a town miles away while a small town inside one big ZIP keeps it. New York City is suggested only for ZIPs mostly inside the city. Each file also lists under `zipMajority` the areas that hold more than half of a ZIP's land, which is when the employee window ticks a lone suggestion for the user.

**Read the document's own revision stamp.** A guide can be amended after it is published, so a figure read in December may differ from the one in force in March. When you save a state's document, note its edition in the `sources` entry, and if you find a later revision, raise the edition's `revision` and rebuild.

## Steps for a new edition

Run every command from the repo root.

**1. Copy the previous edition forward.**

```powershell
dotnet run --project tools/ArgoBooks.UsPayrollRates -- roll 2027-01 2027-07
```

This copies the whole folder to `Editions/2027-07/`, rewrites `edition.json` with the new id, the effective dates, and `revision` 0, and marks every state file and local file `"carriedForward": true`. It refuses an existing folder, and the edition must end in `-01` or `-07`. Every file is now a copy of the last edition, so none of them is up to date yet.

**2. Update the federal file** from Publication 15-T, Publication 15 and the other IRS documents in `federal.json`'s `sources`. Update the `sources` editions as you go. For a January edition, set its `year` to the new year, and the `year` at the top of `deductions.json` too, with the new limits: the validator refuses an edition whose federal figures or deduction limits are for another year, so `build` stops until both are done.

**3. Update each state from its source.** Work through `states/{ST}.json`: withholding formula or brackets, standard deduction and exemptions, supplemental rate, the SUI wage base and new-employer rate, programs, and the `sources` entries. When a state is up to date, remove its `"carriedForward": true`. For a state whose guide is not out yet, leave the flag on. Add the SUI changes from the DOL summary for every state.

**4. Regenerate the local files** for the states that have builders, using the `local` command above with the new edition, for example `--edition 2027-07`. Use the edition you rolled to: running it with an older id overwrites the shipped local files of that edition. A rewritten file loses its `carriedForward` flag, so update a builder's own figures before you run it.

Before you run it, update what the builders hold in their code. None of this is read from the sources folder, and the builders do not warn you when it is stale:

- **Alabama** (`ALLocalBuilder.cs`): each city's rate and filing frequency, in `Cities`.
- **Colorado** (`COLocalBuilder.cs`): each city's employee and employer occupational privilege tax and wage threshold, in `Cities`.
- **Delaware** (`DELocalBuilder.cs`): Wilmington's earned income tax rate.
- **Indiana** (`INLocalBuilder.cs`): the `StateRates` dictionary holds the state rate for `2026-07` and `2027-01` only. Any other edition stops with the exception "Indiana has no Departmental Notice #1 entered for edition ...". Add the new edition's state rate. The county rate table (the `County` records with `Rate2026` and `Rate2027`) is also fixed: every edition except `2026-07` uses the `Rate2027` column, so a July 2027 edition needs new county figures in the table from the new Departmental Notice #1.
- **Kentucky** (`KYLocalBuilder.cs`): the county and city occupational tax rates, in `Counties` and `Cities`, and the wage caps in `WageCaps`.
- **Maryland** (`MDLocalBuilder.cs`): the county rates in `FlatRates`, the Anne Arundel, Frederick and Montgomery brackets, and the year test in `Build`. An edition from 2027 on uses the 2027 rates; add the next year's figures and a test for it when the Comptroller publishes them.
- **Missouri** (`MOLocalBuilder.cs`): the Kansas City and St. Louis earnings tax rates and St. Louis' payroll expense tax.
- **New York** (`local/NY.json`): the New York City and Yonkers withholding tables are entered by hand in the file, from the NYS-50-T-NYC and NYS-50-T-Y tables. Remove the file's `carriedForward` flag yourself once they are updated, because the builder keeps it.
- **Oregon** (`ORLocalBuilder.cs`): the statewide transit tax rate, the Metro SHS and Multnomah PFA rates and thresholds, and the TriMet and Lane Transit District employer rates (`employerRate`, from DOR 150-211-503 and trimet.org/taxinfo). Both districts are areas the employee window reaches only from the full list, like Portland Metro.
- **West Virginia** (`WVLocalBuilder.cs`): each city's weekly service fee, in `Cities`.
- **Pennsylvania** (`PALocalBuilder.cs`): the register is chosen by the edition's year. A `2027` edition reads `PA-DCED-EIT-LST-official-register-2027.csv` and every other edition reads `PA-DCED-EIT-LST-register-realtime.csv`. So `2027-07` reuses January's register unless you save a newer file and change the file name constant or the year test in `Build`. Pennsylvania's lookups also read the Census county subdivisions file (below).
- **Michigan** (`MILocalBuilder.cs`): the Flint year test, and the place codes in `Places` for a city that joins the list.
- **Census gazetteer file names** are hard-coded to 2026: `2026_Gaz_{name}_national.txt` or `Gaz-2026-{name}.zip` in `Census/CensusFiles.cs` (`OpenGazetteer`), and `2026_Gaz_cousubs_national.txt` or `Gaz-2026-cousubs.zip` in `PALocalBuilder.ReadGazetteer`. When Census publishes a newer gazetteer, download it into `census/` in the sources folder and change the year in those names. A missing file stops the build with "The gazetteer is missing".

Ohio's and Michigan's rates, and Pennsylvania's, come from the files in the sources folder, so for those a renamed or newer agency file is the thing to look for there.

**5. Check.**

```powershell
dotnet run --project tools/ArgoBooks.UsPayrollRates -- check 2027-07
```

`check` assembles the edition and prints:

- the edition id and `revision`
- whether the federal figures are filled
- **missing jurisdictions**: any of the 50 states and DC with no entry, which includes the stubs
- **carried forward**: the states flagged `carriedForward`
- **carried forward local files**: the local files flagged `carriedForward`
- the number of local areas
- **areas only the full list reaches**: areas with no ZIP or Census key, which a user can find only by picking from the state's full list in the employee window. Ohio's JEDDs and Portland Metro are expected here; anything else usually means a builder failed to match an area to the Census.
- **validation**: passed, or the list of problems

It exits 0 even when it finds problems, so read the output rather than relying on the exit code. Missing and carried forward states and local files do not fail validation. They are the reminder's list, and you should know exactly which ones remain.

**6. Build.**

```powershell
dotnet run --project tools/ArgoBooks.UsPayrollRates -- build 2027-07 --website "C:\laragon\www\argo-books-website\resources\downloads\payroll\us"
```

`build` runs the same validator and stops with a nonzero exit code and a list of problems if it fails. It also stops when `edition.json` names another half-year than its folder, and when the file already in the `--website` folder has different figures at the same or a higher revision: raise the revision and build again. Otherwise it writes `{edition}.json.gz` into `ArgoBooks.Core/Resources/Payroll/Us/` and, with `--website`, into that folder as well, then prints the revision, the number of states and local areas, the size, and the path of each file it wrote. The embedded copy is always written. `--website` is optional, but without it you have to copy the file yourself.

**7. Run the tests.** The calculator fixtures need the new edition built first, because they read only the editions embedded in the app. See below for what to change in them. Run the calculator check alone first:

```powershell
dotnet test ArgoBooks.Tests --filter "FullyQualifiedName~UsPayrollAgainstCalculatorTests"
```

Then run the whole US payroll suite once after the whole update. This filter matches every test under that namespace, not only the calculator ones:

```powershell
dotnet test ArgoBooks.Tests --filter "FullyQualifiedName~ArgoBooks.Tests.Services.Payroll.Us"
```

**8. Upload** the `.json.gz` that `build` put in the website folder: commit and deploy it from the website repo as usual. Confirm `https://argorobots.com/resources/downloads/payroll/us/2027-07.json.gz` downloads.

**9. Commit** the source folder and the embedded `.json.gz` in this repo.

**To amend an edition**, raise `revision` in its `edition.json`, build, run the tests, upload and commit again.

## Checks against a calculator

The validator proves the file is well formed. The calculator fixtures prove it agrees with an outside calculator, which is the only check that catches a transcription error.

`ArgoBooks.Tests/Fixtures/UsPayroll/{ST}.json` holds cases captured from the PaycheckCity free paycheck calculators, one file per state: CA, NY, NJ, PA, OH, IL and MA are run by `UsPayrollAgainstCalculatorTests`. Each case holds the pay date, frequency, gross, W-4 and state form answers, deductions, and the `expected` figures the calculator printed: federal, Social Security, Medicare, state, programs and local taxes. The test pays the same employee through the app on the editions embedded in it and compares **every figure to the cent**.

These are the states whose guides give a formula, so they have to match exactly. A wage-bracket state is not worth fixturing this way.

**The `guide` override.** PaycheckCity is not the government. Where its figure differs from the state's or the IRS's own published method, a case adds a `guide` block for that line, giving the `amount` the official document produces, a one sentence `why`, and the `source` document and page:

```json
"guide": {
  "state": {
    "amount": 64.85,
    "why": "PaycheckCity annualizes the wages; the DE 44 method uses the weekly table.",
    "source": "DE 44 Method B schedules for 2027 (27methb.pdf), weekly table"
  }
}
```

When a guide figure is present the app must match the guide, not the calculator. A guide entry missing its amount, why or source fails the test, and a misspelled line name stops the file loading, so an override cannot be skipped quietly. Assume the engine is wrong before assuming the calculator is, and never edit an expected value to make a test pass: that turns a check against an outside source into a check against nothing. Add a `guide` only after reading the official document and finding the calculator is the one that differs.

**The pay date must fall in the edition being checked.** The test finds the edition by pay date among the embedded editions and fails with "No built-in edition covers ..." otherwise. Every case is dated `2027-01-01` today, so it checks `2027-01`. When you do the July edition, recapture the cases with pay dates in July or later, using the calculator's July settings, and update the `payDate` and `expected` figures together. A case still dated January keeps checking the January edition, which is useful, but it is not a check on the new one.

Keep the spread the fixtures have now: weekly, biweekly and semimonthly pay (no case is monthly), hourly cases, a deduction case in each state except IL, and a bonus case in CA only. The test pays a single line with no year-to-date figures, so no case can cross a wage base, and a changed Social Security wage base is not exercised by these fixtures.

## Tips

Every state taxes reported tips as wages unless its file says otherwise. Three optional fields carry the state differences:

| Field | Where | What it does | Set on |
|---|---|---|---|
| `cashTipsNotWithheld` | a state file | Cash tips are left out of state income tax withholding, though they stay in wages. | MS, PA |
| `excludesTips` | a program in a state file | The program's premiums are worked out on wages without tips. | WA Paid Leave and WA Cares |
| `quarterlyTipTotals` | a state file | The state's quarterly return asks for cash tip totals and the number of tipped employees. | GA, from 2027-01 |

These are not confirmed from an official source and are treated as wages, the federal rule. Check them at the next update:

- New Mexico unemployment
- New York disability (DBL) and Paid Family Leave (PFL)
- Louisville occupational tax
- Portland Metro and Multnomah thresholds

Check this one too, where official sources disagree:

- PA withholding on reported cash tips (61 Pa. Code 113.2 vs PIT guide)

## Things not covered here

The year-end forms (W-2, W-3, W-2c, EFW2) follow the IRS and SSA specifications, which are year-stamped and have their own revisions. Read the new year's General Instructions for W-2 and W-3 and the EFW2 specification when you do the January edition, and update the writer's version comment.

The mileage rate has its own data file and document: [MileageRateUpdates.md](MileageRateUpdates.md).

The 1099-NEC reporting threshold rises with inflation each year from 2027 (26 U.S.C. 6041(h)), and the IRS announces it in the yearly inflation revenue procedure (Rev. Proc. 2026-35 section 3.52 set \$2,100 for payments made in 2027). Add the new year to `Thresholds` in `Form1099NecService` when you do the January edition; a year after the last one listed keeps the last amount.
