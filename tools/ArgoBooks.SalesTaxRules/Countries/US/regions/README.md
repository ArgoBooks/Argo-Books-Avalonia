# US state files

`Countries/US/rules.json` holds what every state shares: `none`, `exempt` and `export` codes, place of supply by the customer's state, foreign sellers, the `regular` and `cash-allowed` filing methods, and the optional local agencies. Each state adds itself in `regions/{ST}.json` (`{ST}` is the two-letter USPS code, upper case; `{st}` below is the same code in lower case). The assembler appends every region file's `agencies`, `parts`, `codes`, `thresholds` and `sources` to the US file; no other key is allowed.

## Shape

| Item | Rule |
|---|---|
| Agency | One per state that has a sales tax. `id` is `us-{st}`, `name` the department's own name, `region` `{ST}`, `currency` `USD`. `frequencies` lists every frequency the state assigns, `defaultFrequency` the one a new seller gets, `due` one rule per frequency. `filingMethods` is `["regular"]`, or `["regular", "cash-allowed"]` when the state's own source lets a seller report on cash receipts. Leave `optional` out. |
| Part | The state's own rate only. `id` is `us-{st}-state`, `agencyId` `us-{st}`, `claimableShare` `0`, `rates` dated, oldest first, with every change in the last two years or announced as its own entry. `name` is what the state calls the tax, such as "Hawaii general excise tax" or "New Mexico gross receipts tax". |
| Default code | `id` `{st}`, `name` `"{State} {rate}"`, `treatment` `Standard`, `region` `{ST}`, `parts` `[{ "partId": "us-{st}-state" }]`, `isDefault` `true`. |
| Other codes | `id` `{st}-{suffix}`, always with `region` `{ST}`. A product kind from `SalesTaxKinds.ProductKinds` taxed at a lower state rate gets a `Reduced` code with its own part (`us-{st}-{suffix}`, `claimableShare` `0`); one the state and its localities exempt gets an `Exempt` code with no parts. A kind the state taxes at a reduced rate (or 0%) while local tax still applies at the place's normal local rate, such as Tennessee food, sets `"keepsLocalTax": true`: the owner's local rate is added to the code's parts. Where some localities exempt the kind too, `"localExemptOption"` names a `registrationOptions` entry on the state's agency, and a business that ticks it gets the code without its local rate (New York clothing in New York City and ten counties). A uniform statewide local rate on the kind, such as North Carolina's 2% on food, goes in the code's own parts instead. `"priceUnder"` limits a code to items whose price is under it (New York clothing under \$110), and `"exemptPerItem"` leaves that much of each item's price untaxed (Massachusetts clothing over \$175). |
| Threshold | `agencyId` `us-{st}`, `region` `{ST}`, `amount` in `USD`, `currency` `USD`, `basis` `calendarYear` (current or previous calendar year) or `previous12Months`, `text` one plain sentence naming the amount and any transaction count, such as the example's "Xx asks remote sellers to register once sales into Xx pass \$100,000.00 in the current or previous calendar year." A transaction count goes in the text only. |
| Sources | Every official page the file's figures come from, `file` as `US/{ST}/{file name}`, saved in `Sales tax sources\US\{ST}\` and listed in `_manifest-US-{ST}.md`. |

Due rules use the shared kinds: `{ "rule": "dayOfMonth", "months": 1, "day": 20 }` is the 20th of the month after the period, `{ "rule": "endOfMonth", "months": 1 }` the last day of the month after it. A state that moves a weekend due date to the next business day still gets the plain rule; the app does not shift dates.

Never repeat an id the core file has (`none`, `exempt`, `export`, the `us-ak-arsstc`, `us-al-local`, `us-co-home-rule`, `us-la-local` and `us-la-remote` agencies). Never edit `rules.json`: a rate change announced before 2027-12-21 goes in your report, so the controller can bring `reviewBy` forward.

## Special cases

- **No sales tax (DE, MT, OR):** the file holds `sources` only. These states use the core `US:none` code.
- **New Hampshire:** no general sales tax, so no default code, but the Meals and Rooms (Rentals) Tax has an `optional` agency `us-nh` and kind codes for restaurant meals and accommodation. A sale of one of those kinds takes its code once the business is registered with `us-nh`; every other sale stays on `US:none`.
- **Alaska:** no state agency, part or default code. Remote sellers file local tax with the core agency `us-ak-arsstc`; its registration threshold goes in `AK.json` with `agencyId` `us-ak-arsstc` and `region` `AK`.
- **Local tax filed apart from the state:** the owner's combined code gives the local share its own part owed to the core agency: `us-al-local` (Alabama local tax through ONE SPOT), `us-co-home-rule` (Colorado home-rule cities), `us-la-local` (Louisiana parish collectors). State-administered local tax stays in the owner's code under `us-{st}`.
- **Louisiana remote sellers** file state and local tax with `us-la-remote`. If LDR's own guidance confirms that, the Louisiana part may name `us-la-remote` as its `agencyId` with `"agencyForHomeRegion": { "LA": "us-la" }`, so a Louisiana business owes LDR.
- **Use tax:** a buyer owes use tax at the state's rate when the seller does not collect (South Dakota v. Wayfair, slip op. p. 2). By ruling no file carries a use-tax or `ReverseCharge` code, because the rate is the state's plus the buyer's local rate; the owner records it with a combined code of their own.
- The core's local agencies carry their state's region; the app skips optional agencies when it looks for a state's own agency.

## Example

`regions/XX.json`, a made-up state whose figures are placeholders:

```json
{
  "agencies": [
    {
      "id": "us-xx",
      "name": "Xx Department of Revenue",
      "region": "XX",
      "currency": "USD",
      "frequencies": [ "Monthly", "Quarterly", "Yearly" ],
      "defaultFrequency": "Monthly",
      "due": [
        { "frequency": "Monthly", "rule": "dayOfMonth", "months": 1, "day": 20 },
        { "frequency": "Quarterly", "rule": "dayOfMonth", "months": 1, "day": 20 },
        { "frequency": "Yearly", "rule": "dayOfMonth", "months": 1, "day": 20 }
      ],
      "filingMethods": [ "regular" ]
    }
  ],
  "parts": [
    {
      "id": "us-xx-state",
      "name": "Xx sales tax",
      "agencyId": "us-xx",
      "rates": [ { "from": "2015-01-01", "percent": 5 }, { "from": "2027-07-01", "percent": 5.5 } ],
      "claimableShare": 0
    },
    {
      "id": "us-xx-groceries",
      "name": "Xx sales tax on groceries",
      "agencyId": "us-xx",
      "rates": [ { "from": "2015-01-01", "percent": 1 } ],
      "claimableShare": 0
    }
  ],
  "codes": [
    { "id": "xx", "name": "Xx {rate}", "treatment": "Standard", "region": "XX", "parts": [ { "partId": "us-xx-state" } ], "isDefault": true },
    { "id": "xx-groceries", "name": "Xx groceries {rate}", "treatment": "Reduced", "region": "XX", "parts": [ { "partId": "us-xx-groceries" } ], "productKind": "groceries" },
    { "id": "xx-medicine", "name": "Xx exempt medicine", "treatment": "Exempt", "region": "XX", "productKind": "medicine" }
  ],
  "thresholds": [
    { "agencyId": "us-xx", "region": "XX", "amount": 100000, "currency": "USD", "basis": "calendarYear", "text": "Xx asks remote sellers to register once sales into Xx pass $100,000.00 in the current or previous calendar year." }
  ],
  "sources": [
    { "title": "Xx Department of Revenue: Sales tax rates", "edition": "Read 2026-12-21", "url": "https://revenue.xx.gov/sales-tax", "file": "US/XX/XX-sales-tax-rates.html" }
  ]
}
```

Check the product kinds you use against `SalesTaxKinds.ProductKinds`; one that isn't there stops the unit as BLOCKED. Run `dotnet run --project tools/ArgoBooks.SalesTaxRules -- check US` after adding a file: it must still say `ready` with validation passed.
