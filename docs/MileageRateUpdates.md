# Mileage rate updates

The mileage log prices a trip at the rate for its date: CRA's automobile allowance for a Canadian company, the IRS standard mileage rate for a US one. Like the payroll tables and the CCA rates, none of those figures are in code. They are one data file, so a change is a file upload rather than a release.

The file lives in two places.

| | Where | Who it serves |
|---|---|---|
| **Upload** | `resources/downloads/mileage/mileage.json` on the website | Everyone already running the app. Each run checks it once, in the background. |
| **Commit** | `ArgoBooks.Core/Resources/Mileage/mileage.json` in this repo | A fresh or offline install, which uses the built-in copy until it can reach the server. |

The app only replaces its copy with a download whose `revision` is higher, so **raise `revision` by one every time the file changes**, and commit the same file you upload. A download that does not parse or fails `MileageRateValidator` is ignored, and nothing tells the customer, so check it before uploading.

## When to look

- **Late December, for both countries.** The IRS announces the next year's rate in December, and the Department of Finance announces CRA's new rates around the same time. Setting `reviewedOn` and raising `revision` is the whole job when nothing changed.
- **Whenever the IRS announces a mid-year change**, as Announcement 2026-11 did from July 1, 2026. Add a period for the new dates and end the old one the day before.

Add new periods and leave the past ones alone, because trips and summaries for earlier years still read them. A trip on a day no period covers has no rate, and the app says so rather than pricing it wrongly.

## Sources

- Department of Finance Canada, the yearly announcement of the automobile deduction limits and expense benefit rates
- [Automobile and motor vehicle allowances](https://www.canada.ca/en/revenue-agency/services/tax/businesses/topics/payroll/benefits-allowances/automobile/automobile-motor-vehicle-allowances.html), CRA's page with the tax-free rates
- The IRS standard mileage rate notices, announced each December on irs.gov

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
- Periods in one list may not overlap, and every rate must be above 0.
