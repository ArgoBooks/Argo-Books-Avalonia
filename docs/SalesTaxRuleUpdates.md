# Sales tax rule updates

Each country's sales tax rules are data, not code, so a change is a file rather than a release. This is the sales tax counterpart of [PayrollRateUpdates.md](PayrollRateUpdates.md) and [UsPayrollRateUpdates.md](UsPayrollRateUpdates.md).

A country's file holds its agencies, tax parts with dated rates, tax codes, filing frequencies and due date rules, registration thresholds and sources. The app reads it to offer tax codes, to work out what a sale or purchase owes, to suggest registrations and to date returns. A figure that is wrong in the file is wrong in every install, so every figure carries a source.

## Where things live

| | Where | Who it serves |
|---|---|---|
| **Source data** | `tools/ArgoBooks.SalesTaxRules/Countries/{CC}/rules.json` in this repo, plus `regions/*.json` for a country that has them (the US, one file per state) | You. This is what you edit. |
| **Embedded copy** | `ArgoBooks.Core/Resources/SalesTax/{CC}.json.gz` in this repo, which `build` copies to and the project embeds | A fresh or offline install, which calculates from this until it can reach the server. |
| **Upload** | `resources/downloads/sales-tax/{CC}.json.gz` and `index.json` in the website repo (`C:\laragon\www\argo-books-website`) | Everyone already running the app, so a rate fix reaches them without an app release. The website page reads `index.json` to list the countries. |
| **Sources** | `C:\Users\evand\Desktop\Tax sources\Sales tax sources\{CC}\`, not in git; the manifests are copied to `docs/sources/sales-tax/` in this repo | You, when you look for the newer edition of a document. |

Do both of the last two. Uploading alone leaves a new install on the old rules until it syncs. Committing alone means nobody gets the change until they update the app.

`{CC}` is the two letter country code in capitals. The EU bloc file is `EU`, and Puerto Rico is `PR`.

### The source folder

A country folder holds:

- `rules.json`: the country's rules. `{ "implemented": false }` marks a stub and `{ "dropped": true, "reason": "..." }` a country taken off the list. A stub or a dropped country is not built into a file (see the drop rule below).
- `regions/*.json` (optional): extra `agencies`, `parts`, `codes`, `thresholds` and `sources`, appended to the country's file in file name order. No other key is allowed in them. The US uses it for the 50 states and DC, and `Countries/US/regions/README.md` describes their shape.

The `.json.gz` is built from these. Never edit it by hand.

The folder name must equal the `country` in `rules.json`, or the tool refuses it. Both tool commands read every field strictly: a field the model does not have stops the tool, so a misspelt field is caught here rather than read as nothing.

The fields you touch on every update:

- `revision`: raised by one whenever the rules change (below)
- `checkedOn`: the day you checked the sources
- `reviewBy`: the day the reminder starts nagging. Set it to the earlier of a year after `checkedOn` and the next announced rate change. It must be later than `checkedOn`, or validation fails.
- `sources`: the title, edition, URL and saved file name of each document the figures came from

### File format version

`build` writes `formatVersion` into each file: the number of the file layout, `SalesTaxRules.CurrentFormatVersion` in `ArgoBooks.Core/Models/SalesTax/SalesTaxRules.cs`. A `rules.json` that leaves it out is built at the current version. An app refuses a downloaded or cached file whose `formatVersion` is higher than the one it was built with, and keeps the copy built into it instead, because a newer layout may hold rules it would read wrongly.

The app reads a file leniently, ignoring a field it doesn't know, so an older app can read a file that a later release added an optional field to. Raise `CurrentFormatVersion` by one only for a change an older app would misread: a field renamed or removed, a field whose meaning or units change, or a new field the new figures depend on, which an older app would ignore and so calculate wrongly. A new optional field, a new tax code, a new country and changed figures do not need a raise. Give a new optional property `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]`, so a file that doesn't use it doesn't carry it. After a raise, installed apps keep their built-in files until they update, so upload a raised file only once the release that reads it is out.

## How the app picks a file

`SalesTaxRulesService` (in `ArgoBooks.Core/Services/SalesTax`) loads two places: the files embedded in the app, then a cache folder the app downloaded into. For each country it uses a cached copy only when its **`revision` is higher** than the built-in copy's. On a tie or lower, the built-in copy is used and the cached file is passed over without being checked, so a file left over from before an app update costs nothing.

A cached file newer than the built-in copy is validated when it is first read in a run of the app, and again only if it changes, because an older or newer app may have written it. One that fails is skipped and the built-in copy is used. A built-in file is trusted and not validated at run time, which is why `build` validates before it writes.

**Amending a country means raising its `revision` by one**, in its `rules.json`, before you build. A corrected file uploaded with the same revision reaches only installs that never had the country, and `build` refuses to replace a website file that has different content at the same or a higher revision. A new country starts at revision 1 in the files so far.

### The download

`SalesTaxRulesUpdateService.CheckForUpdates` runs in the background when a company opens and when the Sales Tax page opens. It checks the company's country, the country of each tax registration, and the bloc (such as `EU`) any of those belongs to. For each it downloads `{server}/resources/downloads/sales-tax/{CC}.json.gz`, so the file name has to be exactly the country code.

**It refuses far more than it accepts, and every refusal leaves the cache alone.** A download is written only if it:

- is a valid gzip of JSON that names a country
- names the same country as the file that was asked for
- has a `revision` higher than the copy the app already holds, which is checked first, since most checks find the revision already held
- passes `SalesTaxRulesValidator` (below), which includes the `formatVersion` limit

A 404, an offline machine or a captive portal is ignored. **A rejected file is invisible to the customer**, so check before uploading, not after. `build` runs the same validator and refuses to write a file that fails.

The validator checks the structure: the format version, the country and currency codes, `reviewBy` later than `checkedOn`, at least one source, a `none` code, that every part, agency, code and threshold refers to ones that exist, rates listed oldest first and between 0 and 100, and that due date rules and filing methods are well formed. It does **not** check the numbers against the tax authority. A file can pass every check and still carry last year's rates.

## The reminder

`cron/payroll_rate_reminder.php` in the website repo emails the admin about sales tax from the 10th of each month, at most once a month. It reads `resources/downloads/sales-tax/index.json` on the server and lists a country when:

- its `{CC}.json.gz` is not on the server
- its file will not open
- its `reviewBy` date, from the index entry or else from the file, is today, past or within the next 30 days

It stays quiet while `index.json` does not exist. A country that is dropped is not in the index, so the reminder never lists it. The reminder goes silent for a country once you upload a file with a later `reviewBy`.

## Sources

Every `rules.json` has a `sources` list: the title, edition, URL and saved file of each document the figures came from. **That list is where you start.** To update a country, open its file, open the documents it names, and look for the newer edition of each.

The official documents are kept on disk at `C:\Users\evand\Desktop\Tax sources\Sales tax sources\{CC}\`. The manifest `_manifest-{CC}.md` in that folder lists each saved file with its edition or revision date, the URL it was downloaded from and the date it was saved, so the manifest tells you where to fetch the newer one. The US keeps one manifest per state, `US\_manifest-US-{ST}.md`, as well as `US\_manifest-US.md` for the shared file. The documents are not in git, but copies of the manifests are kept in `docs/sources/sales-tax/`, so the list of URLs survives if the folder is lost. Copy a manifest there again when you change it.

When you save a new document, add it to the manifest, and list it in the file's `sources` with its edition. Look for these for every country:

- every rate in force, every change dated in the last two years and every announced change
- registration, filing frequency and due date guidance
- input tax (claim back) restrictions by purchase kind
- reverse charge and place of supply guidance
- every simplified scheme or small business regime, with its rates and conditions, and whether cash basis is allowed
- registration thresholds for residents and non residents
- whether consumer prices are normally shown including tax

**Read the document's own revision stamp.** A page can be amended after you save it. Note its edition in the `sources` entry, and if you find a later one, update the file and raise `revision`.

## Steps for a rate change

Run every command from the repo root.

**1. Update the source.** Save the official document to the sources folder and add it to the manifest. Edit the country's `rules.json` (or the region file, such as `Countries/US/regions/{ST}.json`). **Add a dated rate rather than editing the old one**: in the part's `rates`, keep the old entry and add the new one after it, oldest first, such as `{ "from": "2027-07-01", "percent": 5.5 }`. The app picks the rate that is in force on each transaction's date, so a sale made before the change still gets the old rate. Update `sources`, set `checkedOn` to today and move `reviewBy` forward.

**2. Raise `revision` by one** in `rules.json`.

**3. Check.**

```powershell
dotnet run --project tools/ArgoBooks.SalesTaxRules -- check CA
```

`check` prints one line per country: `ready`, `stub` or `dropped`. A ready line holds the revision, `reviewBy` and `validation: passed` or the number of problems, with each problem listed under it. It exits 0 even when it finds problems, so read the output rather than relying on the exit code. `check all` covers every country.

A `warning:` line under a country is a doubt that doesn't fail validation (`SalesTaxRulesValidator.Warnings`). It names a default sales code whose part has no rate before 1 January two years before `checkedOn`, such as a first rate dated the day the source was read. A sale dated before a part's first rate gets no tax from that part, so date the first rate from the day it started, from the law or the tax authority's notice, and save that source. `build` prints the same warnings and still writes the file.

**4. Update the tests, then run them.** `ArgoBooks.Tests/Services/SalesTax/Countries/{Cc}RulesTests.cs` holds the country's tests, where `{Cc}` is the class form such as `Gb` or `Ca`. The US is split into `UsRulesTests.cs` and `UsStates{A to E}RulesTests.cs`. Every expected value comes from the source document, never from running the code. Add a case dated the day before the change and one on the day of it. Run the country's tests:

```powershell
dotnet test ArgoBooks.Tests --filter "FullyQualifiedName~Countries.Ca"
```

For the US, `Countries.Us` matches all six US test classes.

**5. Build.**

```powershell
dotnet run --project tools/ArgoBooks.SalesTaxRules -- build all --website "C:\laragon\www\argo-books-website\resources\downloads\sales-tax"
```

Use `build all` even when one country changed, because only `build all --website` writes `index.json`, and the website page and the reminder read it. `build CA --website ...` builds one country and leaves the index alone.

`build` validates each country and stops with a nonzero exit code and a list of problems if one fails. It also refuses to replace a website file that has different content at the same or a higher revision: raise the revision and build again. Otherwise it writes `{CC}.json.gz` into `ArgoBooks.Core/Resources/SalesTax/` and, with `--website`, into that folder as well. A stub is skipped and a dropped country has its files removed (below). The embedded copy is always written. `--website` is optional, but without it you have to copy the file yourself.

Rebuilding a country whose content has not changed writes an identical file, so building all is safe.

**6. Upload** the changed `{CC}.json.gz` files and `index.json` from the website folder: commit and deploy them from the website repo as usual. Confirm `https://argorobots.com/resources/downloads/sales-tax/{CC}.json.gz` downloads.

**7. Commit** the source folder and the embedded `.json.gz` files in this repo.

## Optional fields for special cases

Each of these is left out of a file that doesn't need it, and each is checked by the validator.

- `supply` on a code: `goods` or `services`, for a default that applies to one of them only. British Columbia's `gst-bc-services` is the default for services, because most services there carry no PST, while `gst-pst-bc` stays the default for goods. A region may hold one general default, one `goods` default and one `services` default; two defaults for the same supply fail validation. The chooser takes the default matching the sale or purchase first, then the general one. A product kind code still wins over both, which is how software and telecommunication services in BC keep PST through `gst-pst-bc-digital`.
- `members` in a bloc file's `bloc` section: the two-letter codes of every member country, including members with no file of their own, such as Belgium in the EU. A sale to a listed member counts toward the bloc's distance selling threshold and is taxed as a sale inside the bloc, so under the threshold it takes the home country's tax and over it the sale shows on the "may need to register" list.
- `foreignSellers` in a bloc file: the rule for sellers in other member countries, written as in a country file. A member's own `foreignSellers` is for sellers outside the bloc, and every member file must have one, because a downloaded file is checked on its own.
- `placeOfSupply.businessGoodsInBlocCode` in a member's file: the code for goods sold to a business with a tax number in another member country, such as Germany's `eu-supply`. Give that code an `invoiceNote` citing the exemption, because the invoice must name it. Only a file with `memberOf` may have it.
- `placeOfSupply.exceptions` with `"productKind": "digitalServices", "place": "customer"`: digital services to a consumer abroad are taxed where the consumer is. Inside the bloc the distance selling threshold still decides, and a business customer still gets the reverse charge.
- `placeOfSupply.coveredAreas`: places in other countries that this country's tax treats as its own, each a `country` and, for part of one, its `postalCodes`. Switzerland lists Liechtenstein and Büsingen am Hochrhein (German postal code 78266), so a customer there is taxed as one in Switzerland, by a Swiss seller and by any other.
- `numberFormats` on an agency: how invoices print the business's number, such as `"Org.nr. {number} MVA"`, the first entry whose `businessTypes` match the company's (none listed matches every business). Without it, the agency's name comes before the number.
- `numberPattern` on an agency: a regular expression a well-formed number matches once spaces are removed and letters capitalised. A number that fails it gets a warning in the registration window and still saves.
- `keepsLocalTax` on a US product kind code: the owner's local rate at the place still applies on top of the code's state parts, as Tennessee's local tax does on food taxed at the 4% state rate. The sale takes a code joined to the owner's combined code, `US:tn-groceries+custom:{id}`, whose parts are the kind code's plus the owner's parts above the state's general rate. A code that holds a uniform statewide local rate itself, such as North Carolina's 2% on food, leaves the flag out.
- `localExemptOption` on a `keepsLocalTax` code: the id of a registration option (below) that a business ticks when its locality charges no local tax on the kind either. With it ticked the sale takes the kind code alone. New York's clothing codes name `clothing-exempt-locally`, for New York City and the ten counties in Part 1 of Publication 718-C.
- `priceUnder` on a product kind code: the code applies only to an item whose price is under the amount, as New York's clothing exemption under \$110. The line's own price is read, or the product's list price when the line has none, and an item with no price takes the general code.
- `exemptPerItem` on a product kind code: the first that much of each item's price is untaxed and the code's parts apply to the rest, as Massachusetts clothing over \$175. Invoices, sales and recurring schedules work it out from each line's quantity and unit price.
- `registrationOptions` on an agency: yes-or-no facts about the business, each an `id`, a `name` for the tick box and an optional `text` under it, which the registration window asks and the registration saves. China offers `small-low-profit` for small low-profit enterprises, and New York `clothing-exempt-locally`.
- `steps` on a threshold: later amounts by start date, oldest first, such as `{ "from": "2027-01-01", "amount": 26000 }`. `amount` holds the figure before the first step, so an app that doesn't read `steps` shows the older, lower figure. The may-need-to-register list shows the amount in force at the end of the year it covers.
- `cashBasisOnly` on a filing method: the law allows only cash basis, as in Mexico. It needs `cashBasisAllowed`. Every registration on that method counts tax when it is paid, including one saved before the rule was added, and the registration window keeps the box ticked.
- `weekend` on an agency: `after` moves a due date that falls on a Saturday or Sunday to the Monday after, as in Australia, New Zealand, Korea, Taiwan and China, and `before` to the Friday before, as in South Africa. Public holidays are not moved by it.
- `dueDateMoves` on an agency: `{ "from": "2026-10-15", "to": "2026-10-26" }` entries for dates the agency itself moves, such as China's yearly filing calendar around public holidays. An exact match wins over `weekend`. Add the next year's moves once the agency publishes them, and set `reviewBy` to the start of that year so the reminder asks for them.
- `regions` on a due exception: the province or state codes the exception applies to, matched against the business's own region. India's quarterly GSTR-3B is due the 22nd in one group of States and the 24th in the other.
- `monthlyPayments` on a due rule: `{ "day": 25, "lastMonthWithReturn": true, "filingMethods": ["regular"] }` when each month's tax is paid ahead of the return, by that day of the next month. `lastMonthWithReturn` leaves out the period's last month, which is paid with the return, as under India's quarterly returns; Sri Lanka pays every month by the 20th and files at the end of the next month. `filingMethods` limits it to those methods. The sales tax page shows "Paid monthly" under the due date and puts the next payment in the next-due card.
- `surcharges` on an agency: taxes charged as a percentage of the tax owed, such as China's city construction tax and education surcharges. Each has an `id`, a `name`, `rates` (`from`, `percent`, and an optional `option` with a `name` when the rate depends on where the business is, which the registration window offers as "Surcharge rate") and `reliefs` (`from`, `to`, `share`, and the `filingMethods` or `businessTypes` that get it). A relief may also list `options`, registration options that get it when ticked, such as China's small low-profit enterprises. A surcharge is worked out on what the period owes, at the rate in force on its last day, and nothing is charged when the period owes nothing.
- `"base": "turnover"` on a `PercentOfSales` filing method: a levy on turnover, such as Sri Lanka's SSCL, worked out on every sale in the country before tax, less refunds, whatever its tax code. It is filed through its own agency and registration, takes no tax parts, and has no cash basis.
- `lossReversal` on an agency: `{ "from": "2017-07-01", "reasons": ["Damaged", "Lost", "Stolen", "Expired", "Other"] }` when the agency takes back the tax claimed on bought goods later lost, as India does. `reasons` are the app's loss reasons the law covers, each once, and `from` the day the rule starts, compared with the day the loss was found. Leave it out where the claim is kept, as in Canada and most of the EU. The losses table in [Calculations.md](Calculations.md) §10 lists the countries that have it and their law.

- `returns` on an agency: every return, payment and statement with its own due date, as India lists GSTR-1, IFF, GSTR-2B, GSTR-3B, PMT-06, CMP-08, GSTR-4, GSTR-9 and GSTR-9C. Each has an `id` (repeated for the same form at another frequency), the form's `name`, a `kind` (`return`, `payment` or `statement`), the `filingMethods` and registration `frequencies` that file it, and a `due` rule whose frequency is the period the form covers. `monthsOfPeriod` limits it to some months of the registration's period, such as `[1, 2]` for the IFF; `turnoverAbove` lists it only above a turnover; `from` and `to` bound the period ends a due date applies to; `dueDateMoves` holds the agency's extensions, shown as Extended with the rules' date struck through; `checked` is true only when every figure was confirmed on an official page. `SalesTaxReturnSchedule` reads them. The `due` list stays as it is, since the Sales Tax page reads it.
- `invoiceTitle` with `documentTitles` on an agency: headings by kind (`billOfSupply`, `creditNote`, `debitNote`, `selfInvoice`, `paymentVoucher`). A code's `documentKind` makes an invoice whose coded lines all share it that kind of document, and a filing method whose `defaultSalesCode` has one makes every sale that kind, as an Indian composition dealer issues only bills of supply.
- `frequencyLimits` on an agency: the most turnover that allows a frequency, as India's quarterly returns up to ₹5 crore. `turnoverLimits` on a filing method: the most turnover for the method, the first entry matching the business's option and region, so list the narrow ones first.
- `exportUndertaking` on an agency: the yearly undertaking that lets the export code go out without tax, with its form and printed reference, as India's LUT on RFD-11.
- `ewayBill` in a country file: the consignment value needing an e-way bill, the distance a day of validity covers, and `withinState` limits a state sets for goods moving inside it, each with `checked` and a `source`.

`returns`, `documentTitles`, `documentKind`, `frequencyLimits`, `turnoverLimits`, `exportUndertaking` and `ewayBill` came in with `formatVersion` 3, because an app built for version 2 would print a tax invoice where the law asks for a bill of supply. The validator refuses an older version file that uses them.

`dueDateMoves`, `regions`, `monthlyPayments`, `surcharges`, the turnover base, `keepsLocalTax`, `localExemptOption`, `priceUnder` and `exemptPerItem` came in with `formatVersion` 2. A file that uses any of them needs `"formatVersion": 2`, because an app built for version 1 would ignore them and work out a wrong amount or date, and the validator refuses a version 1 file that uses them. Upload such a file only once the app version that reads it is released. `lossReversal` needs no raise: an app that ignores it keeps the claim on lost goods, as it did before the field existed.

## The drop rule

A country comes off the checked list when:

- an amount it owes depends on something the shared shapes can't express and the decision is not to extend them (Brazil's ICMS, PIS/COFINS and ISS with invoice e-filing is the expected case)
- official sources for its current rates or due dates can't be obtained
- its review still finds a wrong figure or rule after one fix round

To drop a country, replace its `rules.json` with:

```json
{ "country": "BR", "name": "Brazil", "dropped": true, "reason": "...", "sources": [] }
```

with the reason given in plain words and the sources that show why, and add a test that `SalesTaxRulesAssembler.Status` returns `dropped`. `check` then prints `dropped` with the reason. `build` leaves the country out, **deletes its `{CC}.json.gz` from `ArgoBooks.Core/Resources/SalesTax/` and from the `--website` folder**, and lists it under `dropped` in `index.json` (with `build all --website`), so the app shows its note and the website page does not list it. Upload the index and remove the file from the server. An install that downloaded the old file deletes it from its cache at its next check, once it runs an app version without the country and the server answers that the file is gone, so a drop takes full effect when the app next updates.

**To bring a dropped country back**, replace the dropped `rules.json` with a full file (no `dropped` or `reason`), with every member, `sources`, `checkedOn` and `reviewBy`. Set `revision` higher than any revision of that country ever uploaded, which you can read from its older commits, because an install that still has the old file in its cache ignores a revision that is not higher. Then follow the steps above, with the new tests.

## Things not covered here

The bloc file for the EU (`Countries/EU/rules.json`) is built the same way, and each member country's file points to it with `memberOf`. A change to the One Stop Shop return, its due dates or the 10,000 EUR distance selling threshold goes in the EU file, with its own `revision`.
