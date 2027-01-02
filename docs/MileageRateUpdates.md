# Mileage rate updates

The mileage log prices a trip at the rate for its date: CRA's automobile allowance for a Canadian company, the IRS standard mileage rate for a US one, and the rate the tax authority publishes in the United Kingdom, Australia, New Zealand, Germany, Austria, Spain, Sweden, Finland, Denmark, the Netherlands, Belgium, Luxembourg, Portugal, Switzerland, Norway, Malta, Cyprus, Estonia, Croatia, Slovenia, South Africa, Thailand, Puerto Rico, Ireland, France and Poland. A company anywhere else types its own rate on the Pay back window. Like the payroll tables and the CCA rates, none of those figures are in code. They are one data file, so a change is a file upload rather than a release.

The file lives in two places.

| | Where | Who it serves |
|---|---|---|
| **Upload** | `resources/downloads/mileage/mileage.json` on the website | Everyone already running the app. Each run checks it once, in the background. |
| **Commit** | `ArgoBooks.Core/Resources/Mileage/mileage.json` in this repo | A fresh or offline install, which uses the built-in copy until it can reach the server. |

The app only replaces its copy with a download whose `revision` is higher, so **raise `revision` by one every time the file changes**, and commit the same file you upload. A download that does not parse or fails `MileageRateValidator` is ignored, and nothing tells the customer, so check it before uploading.

## When to look

- **Late December, for every country.** The IRS announces the next year's rate in December, and the Department of Finance announces CRA's new rates around the same time. Skatteverket, Verohallinto and Skattestyrelsen publish the next calendar year's rates in November or December. Germany, Austria and Spain set theirs in law with no end date, so their periods run to the end of next year and are carried on a year at a time. Setting `reviewedOn` and raising `revision` is the whole job when nothing changed.
- **March, for the United Kingdom.** HMRC's approved mileage allowance payments follow the tax year, which starts on 6 April. The 2026 to 2027 period ends on 5 April 2027.
- **June, for Australia and New Zealand.** The ATO registers the next income year's cents per kilometre rate in June, before the year starts on 1 July. Inland Revenue publishes the kilometre rates for the income year just ended (1 April to 31 March) around June, and says employers keep using the latest ones until then, so the latest rates are carried into the current income year and replaced when the new ones come out.
- **Each quarter, for Belgium.** The rate changes every quarter (and was set month by month from April to June 2026). The Belgian Official Gazette publishes the next quarter's figure about two weeks before it starts; the 2027 Q1 period ends on 31 March 2027.
- **February, for South Africa.** SARS's rate per kilometre follows the tax year that starts on 1 March.
- **When Portugal publishes its rise.** A rise to about 0.42 EUR a km was announced on 13 November 2026 but is not in law yet. Add a period from the date the law gives.
- **When Ireland publishes its review.** The civil service motor travel rates of Circular 16/2022 were fixed for three years from September 2022, and the Department has said the next ones may be a single rate for every car. Revenue still listed the 2022 rates in 2026. The period runs to the end of next year and is carried on a year at a time.
- **When Poland passes its new rates.** A government bill (UD18) would set rates by engine power, with rates for hybrids and electric cars, but it has not reached the Sejm. The 2023 rates run to the end of next year and are carried on a year at a time.
- **April, for France.** The barème kilométrique for a year's income comes out the following spring (the one for 2025 income was published on 9 April 2026, unchanged since 2023). The period runs to the end of next year and is split when a new scale differs.
- **Whenever the IRS announces a mid-year change**, as Announcement 2026-11 did from July 1, 2026. Add a period for the new dates and end the old one the day before.

Add new periods and leave the past ones alone, because trips and summaries for earlier years still read them. A trip on a day no period covers has no rate, and the app says so rather than pricing it wrongly.

## Sources

- Department of Finance Canada, the yearly announcement of the automobile deduction limits and expense benefit rates
- [Automobile and motor vehicle allowances](https://www.canada.ca/en/revenue-agency/services/tax/businesses/topics/payroll/benefits-allowances/automobile/automobile-motor-vehicle-allowances.html), CRA's page with the tax-free rates
- The IRS standard mileage rate notices, announced each December on irs.gov
- [HMRC, rules for tax on business travel mileage](https://www.gov.uk/expenses-and-benefits-business-travel-mileage/rules-for-tax): cars and vans, per mile, with the lower rate after 10,000 business miles in a tax year
- The ATO's cents per kilometre method, set each year by the Cents per Kilometre Deduction Rate for Car Expenses Determination on legislation.gov.au. ato.gov.au refuses plain requests, so read it in Chrome or check the determination and a firm's summary, such as CPA Australia's tax news
- Inland Revenue's operational statement OS 19/04 for the year's [kilometre rates](https://www.taxtechnical.ird.govt.nz/overviews/km-rates), by fuel: petrol, diesel, petrol hybrid and electric
- Germany: [BRKG section 5](https://www.gesetze-im-internet.de/brkg_2005/__5.html), which EStG section 9 points to for business trips in an employee's own car
- Austria: the Kilometergeld on oesterreich.gv.at and in BGBl. II Nr. 289/2024, tax free for up to 30,000 km in a calendar year
- Spain: the exempt amount for gastos de locomoción in the IRPF regulation, article 9, set by Orden HFP/792/2023
- Sweden: Skatteverket's Belopp och procent page for the year, skattefri bilersättning for egen bil, in kronor per mil (10 km)
- Finland: [Verohallinto's Kilometrikorvaus ja päiväraha](https://vero.fi/henkiloasiakkaat/vahennykset/kilometrikorvaus-ja-paivaraha/), the basic amount for a car
- Denmark: Skattestyrelsen's skema til kørselsafregning for the year, with the rate up to 20,000 km and the rate after
- Netherlands: Belastingdienst, the onbelaste kilometervergoeding, 0.25 EUR a km from 2026
- Belgium: the quarterly kilometre allowance on socialsecurity.be (DmfA instructions), capped at 24,000 km a year
- Luxembourg: the frais de route allowance of 0.30 EUR a km
- Portugal: the IRS exemption for own-car use, 0.40 EUR a km
- Switzerland: the federal tax administration's Berufskosten rate, 0.75 CHF a km from 2026
- Norway: Skatteetaten's forskuddssatser for the year, the tax-free 3.50 NOK a km
- Malta: Fringe Benefits Rules S.L. 123.55, rule 18(5), 0.35 EUR a km
- Cyprus: the Tax Department's benefits-in-kind guide, paragraph 4.15, 0.25 EUR a km
- Estonia: EMTA's tax-free limits, 0.50 EUR a km from 2025. EMTA also caps it at 550 EUR a calendar month per employer, which the file cannot hold
- Croatia: Pravilnik o porezu na dohodak (Narodne novine 143/2023), 0.50 EUR a km
- Slovenia: Uredba o davčni obravnavi povračil stroškov (Uradni list 87/2022), 0.43 EUR a km
- South Africa: SARS's Rate per Kilometre Schedule, the simplified rate, for the tax year starting 1 March
- Thailand: the Revenue Department's ruling that an allowance up to the government's own rate of 4 THB a km is tax free
- Ireland: DPER Circular 16/2022 and Revenue's [civil service rates](https://www.revenue.ie/en/employing-people/employee-expenses/travel-and-subsistence/civil-service-rates.aspx), in cent per km by engine size and by business km in the calendar year. They are for paying back employees and company directors; a sole trader cannot use them for their own car
- Poland: Dz.U. 2023 poz. 5, the maximum rates per km for an employee's own car by engine size, tax free for the employee up to them. They set none for electric or hydrogen cars, and a sole trader cannot use them for their own car
- France: BOFiP BOI-BAREME-000001, the barème kilométrique by fiscal horsepower, and Service-Public's yearly notice of the scales. An employer's allowance up to the scale is tax free
- Puerto Rico: Hacienda's Reglamento 9311 and Determinación Administrativa 15-01, 0.60 USD a mile

canada.ca blocks plain HTTP requests. Read it with Claude driving Chrome, as `PayrollRateUpdates.md` describes, or with Chrome in headless mode, as `AssetRateUpdates.md` shows. On the CRA page, the table lists each year's rate for the first 5,000 km and for the kilometres after that. The territories (Yukon, Northwest Territories and Nunavut) get 4 cents more on both, which is `territoryExtra`.

## The file

```json
{
  "revision": 1,
  "reviewedOn": "2026-12-15",
  "canada": [
    { "from": "2026-01-01", "to": "2026-12-31", "firstTier": 0.73, "afterTier": 0.67, "tierLimit": 5000, "territoryExtra": 0.04 }
  ],
  "unitedStates": [
    { "from": "2026-07-01", "to": "2026-12-31", "rate": 0.76 }
  ],
  "sources": [ "..." ]
}
```

- **Canada** is dollars per kilometre. Each period is a whole calendar year, because CRA sets one rate per year, and `tierLimit` is the kilometres a year at the first rate.
- **United States** is dollars per mile. A period can be shorter than a year.
- **countries** holds every other country, one entry each, in its own currency:

```json
{ "country": "GB", "unit": "miles", "yearStart": "04-06", "periods": [
  { "from": "2026-04-06", "to": "2027-04-05", "firstTier": 0.55, "afterTier": 0.25, "tierLimit": 10000 }
] }
```

  - `country` is the two-letter code and `unit` is `km` or `miles`.
  - `yearStart` is the month and day (MM-dd) the tax year starts on, which the tier limit counts from: `04-06` for the United Kingdom, `07-01` for Australia, `04-01` for New Zealand. It is `01-01` when left out.
  - A period gives either `rate`, one rate for every distance, or `firstTier`, `afterTier` and `tierLimit`. An `afterTier` of 0 means the authority's rate stops at the limit, as Australia's does at 5,000 km and Austria's at 30,000 km, so the distance after it is paid nothing.
  - `fuel` (petrol, diesel, hybrid or electric) makes a period apply only to cars with that fuel, as New Zealand's rates do. The car form asks for the fuel only in a country whose rates have one, and a car with none set is paid the petrol rate.
  - The tier limit counts the distance paid back to one person in the tax year. `tierPerCar: true` counts each of that person's cars apart, as Australia's 5,000 km per car and New Zealand's 14,000 km per vehicle do.
  - `tierCountsAllTravel: true` says the limit counts all of the car's travel, private as well, as Inland Revenue's does. The app only knows the trips it pays back, so the Pay back window says the amounts are too high for a car also driven privately.
- **bandedCountries** holds the countries whose rate depends on the car's size and on how far it has gone in the year. They have their own key because earlier versions of the app refuse a period with neither a rate nor tiers, and would then ignore the whole file:

```json
{ "country": "FR", "unit": "km", "tierPerCar": true, "sizeBy": "fiscalHorsepower", "carSizes": ["cv3OrLess", "cv4", "cv5", "cv6", "cv7OrMore"], "method": "yearTotal", "defaultSize": "cv5", "electricMultiplier": 1.2, "periods": [
  { "from": "2022-01-01", "to": "2027-12-31", "sizes": [
    { "size": "cv5", "bands": [ { "upTo": 5000, "rate": 0.636 }, { "upTo": 20000, "rate": 0.357, "fixed": 1395 }, { "rate": 0.427 } ] }
  ] }
] }
```

  - `country`, `unit`, `yearStart` and `tierPerCar` mean what they do under `countries`. Ireland counts each person's business km in the year; France counts each car's (`tierPerCar: true`). Poland's rate is one band with no end, so nothing is counted.
  - `sizeBy` is `engineSize` or `fiscalHorsepower`, and `carSizes` lists the country's own sizes, smallest first: `engineUpTo1200`, `engine1201To1500` and `engine1501AndOver` for Ireland, `engineUpTo900` and `engineOver900` for Poland, `cv3OrLess` to `cv7OrMore` for France. A new size needs a name in the app's `CarSize` list and a label on the car form, so it comes with a release. The car form asks for the size only in a banded country, and a car with none set is paid as `defaultSize`.
  - Each period lists bands for every size, or one entry with no `size` for every car. A band ends at `upTo` km in the year; the last band has no `upTo`.
  - `method` is `marginal` when each km is paid at the rate of the band it falls in, as Ireland's are, or `yearTotal` when the band the year's total falls in prices the whole year as total times `rate` plus `fixed`, as France's scale does. A trip is then paid what it adds to the year's amount.
  - `electricSize` pays every electric car as that size, as Ireland pays them the 1,201 to 1,500cc rate. `electricMultiplier` multiplies an electric car's amount, as France adds 20%. Hybrids use their own size and no multiplier. `noElectricRate: true` says the country sets no rate for electric cars, as Poland's does: their trips take the rate the company types on the Pay back window, which then asks for one.
- Periods in one list may not overlap (for one fuel, or for a period with no fuel), and every rate must be above 0. Other countries' rates may be up to 100, since some currencies have small units.
- The app logs trips in miles in the United States and the United Kingdom and in kilometres everywhere else, and converts the distance when the rate is in the other unit. A United Kingdom company that logged trips before version 2.0.28 keeps kilometres, so its distances keep their meaning, and so does a company that moves to a country using the other unit after logging trips.
