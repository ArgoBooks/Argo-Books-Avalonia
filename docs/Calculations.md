# Calculation Standards

This document is the single source of truth for how money is counted across the app: revenue, expenses, profit, tax, refunds, invoices, payments. Every dashboard stat card, chart, report, and analytics figure should follow these rules so that numbers agree wherever the user looks.

If you find a calculation that disagrees with this document, the calculation is wrong. Fix the code, not the doc. If a new requirement genuinely needs a different rule, update this doc first, then update the code.

Symbols used below: § means "section" (§4 is section 4), and Σ means "the sum of".

---

## 1. Vocabulary

| Term | Meaning |
|---|---|
| **Invoice** | A bill the business issued to a customer. Has a status (Draft, Sent, Paid, etc.) and a balance owed. |
| **Revenue** | Money the business earned, usually from a customer. It can be linked to the invoice it came from. Its `PaymentStatus` says whether the money has been collected. |
| **Expense** | Money the business spent, usually with a supplier. |
| **Payment** | A single payment received on an invoice. A refund (below) is a payment going back out. |
| **Refund** | A `Payment` row with `IsRefund=true` and a negative amount. It is tied to the invoice (and usually the payment) it gives money back on, and dated on the day it was issued. |
| **Owner money** | Money the owner put into the business (money in, shown on reports as Owner Contributions) or took out of it (money out, shown as Owner Draws). It changes cash and the owner's equity, and is never revenue, an expense or profit (§18). |
| **Loan** | Money the business borrowed and owes back. Borrowing adds cash and a liability; each payment is split into principal, which pays the debt down, and interest, which is an expense. Neither borrowing nor principal is revenue, an expense or profit (§19). |
| **Subtotal** | The line items added up, each after its own discount, before any invoice-wide discount, fee, shipping or tax (§4). This is not the same as the pre-tax amount, which is `EffectiveSubtotalUSD` (§3). |
| **Tax amount** | The sales tax charged or paid. |
| **Total** | What the customer was charged or the business paid: Subtotal − discount + fees + shipping + tax, plus the security deposit on an invoice (§4). |

---

## 2. Foundational rules

### Rule 1: Revenue includes tax; profit doesn't.

Sales tax collected from customers is owed to the government, so it is shown as part of revenue but never counted as profit. Tax the business pays on its own purchases is set against that tax when the business can claim it back, and is a cost when it can't. `PurchaseTax.RuleFor` decides which, from each part's claimable share, from the rules file, for agencies the business is registered with. A part owed to an agency the business isn't registered with, such as Quebec's QST on a meal an Ontario business bought in Montreal, is all cost whatever its share, and so is every part under a filing method that doesn't claim purchases, apart from purchases of fixed assets where the method still claims those. A reverse-charge part isn't in the purchase's total, so the share of it that can't be claimed adds to the cost.

A purchase with no tax parts, saved before they existed, is still read from the company's country and province: none is claimed in the United States and Puerto Rico, the 5% GST only (at most 5% of the amount before tax) in British Columbia, Saskatchewan and Manitoba, and all of it anywhere else. A Canadian company needs its province for this, so the create wizard and Edit Company require one; one saved before then, with no province, claims all of it. A purchase with no tax parts claims nothing when it was made in another country the business has no direct registration in, such as US sales tax on a receipt an Ontario business scanned, or in a sales tax country such as the United States even where the business is registered to collect its tax (a scan or import keeps the supplier's place on a record no code fits), and under a simplified scheme it is claimed only where a purchase with parts would be (`PurchaseTaxRule.ClaimsWithoutParts`).

What a purchase cost the business is `PurchaseTax.CostUSD`, its `EffectiveTotalUSD` less `PurchaseTax.ClaimableUSD` (`PurchaseTax.Cost` in its own currency).

- **Total Revenue** card and charts, and customer billings, use `EffectiveTotalUSD` (tax included).
- **Net Profit**, **Profit Margin** and **Profit Over Time** use `EffectiveSubtotalUSD` (tax excluded) for revenue, and what each expense cost the business (`PurchaseTax.CostUSD`).
- **Total Expenses** cards and charts use `EffectiveTotalUSD` (tax included), since they show what was spent.
- **Tracked stock** is the one exception, on the profit side only (§14).

```
Total Revenue  = Σ Revenue.EffectiveTotalUSD − Refunds(full)
Net Profit     = Σ Revenue.EffectiveSubtotalUSD − Σ OperatingExpenseUSD(expense, rule) − Σ CostOfGoodsSoldUSD(revenue) − Refunds(pre-tax) + Σ asset sale price (§16) + Σ tax kept under a simplified scheme
Profit Margin  = Net Profit / Σ Revenue.EffectiveSubtotalUSD
Tax Owed       = Σ over registrations SalesTaxReturns.For(registration, period).Owed
               = Σ over the registration's parts (collected + reverse charge − refunded − claimed back)
```

Each registration counts the parts owed to its agency (for a One Stop Shop registration, the parts owed to the other member countries it isn't registered in directly), in the currency it files in. A record in that currency counts as saved; any other converts through its USD amount at its own date (a sale's or purchase's parts at its own USD tax per unit of tax, so they convert to the tax the record reports), and one still waiting for its rate makes the return Pending (`SalesTaxReturns.For`). Each part is rounded to the cent once, at the end. A record that carries tax but no tax parts yet can't be split by agency, so it is left out here and counted with one registration instead (`SalesTaxReturns.TaxWithoutParts`, §17).

**Simplified schemes.** Under a simplified scheme (Canada's Quick Method, a flat rate VAT scheme, a deemed purchases scheme), what the sales owe is set by the scheme, not by the tax charged, and purchase tax is a cost, except where the method's rules say otherwise: tax on purchases that bought fixed assets is still claimed under a method that claims capital purchases, such as the Quick Method (§16), from the method's minimum up when it sets one (the purchase's total with tax, in the registration's currency at the purchase's date, `FilingMethodRule.CapitalPurchaseMinimum`), and reverse-charge tax is still claimed at its claimable share under a method that says so (`FilingMethodRule.ClaimsReverseCharge`). The tax collected but not owed is the business's to keep, and it is income: the Income Statement shows it on its own line and Net Profit adds it (`SalesTaxSchemes.KeptByDayUSD`). `SalesTaxSchemes.PerSale` works it out sale by sale, on the dates the registration's basis counts each sale (on cash basis, each payment's share), in the registration's currency:

```
Percent of sales (Quick Method, flat rate):
  amount  = rate × base, where the base is the sale plus that part's tax
            (rate less the first-year reduction for sales within a year of the VAT registration date,
             which HMRC VAT Notice 733 §4.7 counts from, not the day the business joined the scheme)
  credit  = credit % × the base, on the tax year's bases in date order until they reach the credit limit,
            plus any uncapped credit % × the base
  owed    = amount − credit
Deemed purchase share:
  owed    = the sale's tax × (100 − deemed share) / 100
kept      = the sale's tax − owed
Owed      = Σ owed over the period's sales, less refunds (worked out the same way, below zero)
            + reverse charge − tax claimed on capital purchases (from the method's minimum up)
            − tax claimed on reverse charges (where the method claims them)
```

The rate row is picked by the scheme option the business chose, its province, and the sale's tax part, so a Quebec business has separate GST and QST rates on one return, each on the sale plus that part's tax, and the QST credit has its own limit (CA\$31,421). GST and HST are one tax at different rates, so they share the CA\$30,000 credit limit. CRA's 90% rule applies only under a method whose rules file sets a dominant share (`FilingMethodRule.DominantShare`, 90 on Canada's Quick Method): when 90% or more of a reporting period's GST and HST sales (by base) are at one tax rate and more than one rate is present, every sale in that period uses the row of that rate's largest part. Sales at 0% don't count toward any rate's share and keep their own row. It is measured by rate, so Canada's GST-only sales count together and HST provinces at one rate count together: an Ontario services business selling 5,000.00 into New Brunswick and 5,000.00 into Newfoundland and Labrador, both at 15% HST, and 1,000.00 in Ontario has 11,500.00 of its 12,630.00 at 15%, so every sale takes the New Brunswick HST row and owes 10.4% of 12,630.00, 1,313.52, less its credit. With 10,000.00 + 1,300.00 HST of services sold by an Ontario business in a quarter: 8.8% of 11,300.00 is 994.40, less a 113.00 credit, so it owes 881.40 and keeps 418.60; equipment bought for 2,000.00 + 260.00 HST then takes 260.00 off, so it pays 621.40. A sale with no scheme rate for its date owes all its tax, and a purchase made on a date the scheme has no rate for (for the business's option and province) is claimed as under the regular method (`SalesTaxSchemes.HasRateOn`). Profit counts the tax kept on a sale once the sale is paid, as it counts the sale (Rule 2); the Income Statement counts it for every sale in the range (§10). The tax return summary reports it as CRA's T4002 sets out: on the T2125, the tax collected less the scheme's amount is part of adjusted gross sales on line 8000 (amount 3F, 305.60 in the example), and only the method's own credit, the 1% credit of at most CA\$300 a year, is other income on line 8230 (113.00). A credit the rate sets, such as the 2.8% an Ontario goods business takes off GST-only sales, comes off the scheme's amount inside 3F, so a 1,000.00 + 50.00 GST sale puts 79.40 on line 8000 and 10.50 on line 8230. The line 8000 detail names the scheme the kept tax came from. On Schedule C all of it is other income on line 6.

The refund terms are defined in §8.

### Rule 2: The dashboard counts only money actually received.

Every revenue total on the dashboard, in Analytics and in `ReportChartDataService` first keeps only collected revenue (`RevenueAggregator.IsCollected`, §7). Every expense total there keeps only paid expenses, which leaves out bills not paid yet (`ExpenseAggregator.IsPaid`, §9). Tax figures follow the same rule.

Unpaid revenue counts only in:
- Outstanding and Overdue Invoices, which exist to show what hasn't been paid.
- The Revenue page list, which lists every revenue.
- Counts of rows or customers rather than money: Customer Growth, Active vs Inactive Customers, Customer Payment Status, Transactions Processed, Transactions by Accountant, Tax Rate Distribution.
- Formal reports (§10).

### Rule 3: Add up in USD, show in the company's currency.

Every row stores its amounts in USD as well as in its own currency (its USD amount properties, listed in §3), so totals across different currencies add up correctly. Every number the user sees or exports is then converted to the display currency. That is normally the company's currency, or USD for a report or Insights run that is missing an exchange rate it needs (Rule 4).

### Rule 4: Convert using the exchange rate for the transaction's own date.

Exchange rates come from the Argo server (`/api/exchange-rates*.php`), which returns every currency's rate against USD for a given day. A transaction is converted using the rate for the day it happened. There are two exceptions:

- **Online payments, their refunds, and a kept deposit** are stored in USD using their invoice's rate, so a fully paid invoice nets to zero in USD. If the invoice is still waiting for its rate, they wait too. Editing a kept deposit converts it at its invoice's rate again, as creating it did, unless the edit moves it to another currency. When shown, they convert from USD to the display currency at their own date, like any other row.
- **Forecasts and Past Predictions** describe future periods and have no transaction date, so they use today's rate (§10).

What this means in practice:

- **A row already in the display currency** shows its original amount and needs no rate, both on its own (`FormatWithOriginal`) and in `TrySumDisplayFromUSD` totals. One still waiting for its USD value counts as 0, as it does everywhere else (§3). `FormatTotalOrPending` totals and reports convert every row from USD.
- **A row whose rate isn't available** (offline, future-dated, or missed by import's check) is never converted at a nearby day's rate. It is saved as waiting (`IsPendingConversion`) with its USD amounts at 0, and converted automatically once its rate can be fetched (`PendingConversionService`). Import fetches the rates it needs first (`RateReadinessService.EnsureRatesAsync`) and, if it can't, stops with a prompt to retry or cancel. Opening a company fetches any rates its transactions are missing the same way (`CurrencyService.WarmCompanyRatesAsync`), including the purchase and sale dates of an asset bought in another currency when the company's currency is USD. Saving, selling or scrapping an asset fetches its dates' rates straight away.
- **One way to store or wait.** Every save, import, sync and generated row stores its USD amounts through `UsdConversion.Apply`, including the draft invoice a quote converts into and each invoice a recurring schedule makes, which converts at its own issue date rather than keeping its template's USD amounts. It looks the rate up once and converts every amount field with it, or, with no rate, zeroes them, marks the row waiting and queues it. The queue converts with the same field writes, so a row converted straight away and one converted later are identical. The queue holds one entry per record, identified by the record's id and type together, because two records of different types can share an id (an imported sheet keeps its own ids). A record queued again replaces its entry, so its latest amounts are the ones converted. A pass converts only the entries it read before fetching the rate, and an entry replaced meanwhile waits for the next pass. When the pass ends it takes off the queue only the entries it converted, as they were when it converted them, so an entry an undo or redo put back meanwhile, even the same one, stays queued.
- **The company file holds the queue.** The queue is the company's own list (`CompanyData.PendingConversions`), saved in the company file together with the records it converts, so the two always agree. `PendingConversionService` works from a copy of it, which `UsdConversion` keeps in step, and opening a company makes that copy the file's list again, less any entry whose record has already converted. Nothing else is read: a queue kept anywhere else could hold an entry for an edit that was thrown away unsaved, and would convert the saved record with the discarded amounts.
- **Undo and redo.** A record's entry leaves the queue with the record and comes back with it. Whatever puts a record back queues it again if it is still waiting (`UsdConversion.Requeue`), or puts back the entry it held when it was removed (`UsdConversion.Snapshot` and `Restore`), which keeps the date whose rate it waits for. Nothing else is needed: a record converted before the undo keeps its USD amounts. Undo and redo take a record out and put it back by its id (`RecordLists`), not by the object they kept, because undoing or redoing an import restores the company from a snapshot. The restore keeps each record that is still there, and each queue entry it leaves as it was, the same object (`RecordLists.RestoreInPlace`), so an undo further back on the stack still changes what is in the books: a stock undo moves the live stock and removes the live adjustment, and reads off the queue entry it holds whether the stock's cost converted meanwhile. The restore puts back every id counter too (`IdCounters.CopyFrom`), and the bank, Stripe and Argo Books API imports' undo and redo move them with `IdCounters.RewindTo` and `RaiseTo`. This covers deleting revenue, expenses, payments and purchase orders, approving and voiding a pay run, switching a receipt between expense and revenue, recurring entries, and the bank, Stripe and Argo Books API imports.
- **Halves round up.** Wherever an amount is rounded, a figure sitting exactly halfway goes to the larger number: 6.305 becomes 6.31, not 6.30. C# does the opposite unless told, rounding a half to whichever neighbour is even, which would make half of all halfway amounts a cent lower than the other half. So every `Math.Round` on money passes `MidpointRounding.AwayFromZero`. This is what payroll, the record of employment and `Invoice.IsPaidInFull` already did, and the line item figures in §4 now do the same, so one amount cannot round two ways depending on which screen worked it out.
- **Precision.** Stored USD amounts are kept at full precision and never rounded to cents (`ExchangeRateService.TryConvertToUsdBase`, `UsdConversion`). Only the displayed number is rounded, to the currency's decimal places (`ExchangeRateService.TryConvertExact`). This way a row converted straight away and one converted later store the same USD amount.
- **Totals.** Each row is converted at its own date before the total is added up, so a total always matches its rows to the cent. A card or total built with `FormatTotalOrPending` (or `TryComputeDisplay`, its core) or `FormatSumDisplayFromUSD` shows `CurrencyService.PendingMarker` ("Pending") while any of its rows is missing a rate. A chart can't show Pending, so a point with a missing rate plots the USD amount (`CurrencyService.GetDisplayAmount`), or 0 for a return or loss, which has no USD amount (§10).
- **Reports and Insights** use one currency for the whole document (`DisplayCurrency.Resolve` over `DisplayCurrency.ReportDates`): the company's currency when every date has a rate, otherwise USD throughout, so a printed report never mixes currencies. Insights forecasts and Past Predictions are the exception and always show the company's currency at today's rate (§10).

---

## 3. USD amounts

Totals that add up rows in different currencies use each row's USD amount properties: `EffectiveTotalUSD`, `EffectiveSubtotalUSD`, `EffectiveTaxAmountUSD`, `EffectiveShippingCostUSD` and `EffectiveUnitPriceUSD` on revenues and expenses, `EffectiveAmountUSD` on payments, `EffectiveTotalUSD` and `EffectiveBalanceUSD` on invoices, and `EffectiveTotalUSD` on purchase orders. Never add up rows' own-currency fields (`Total`, `Amount`, `TaxAmount`) when the rows are in different currencies, because that would add dollars to euros.

| Property | Meaning |
|---|---|
| `EffectiveTotalUSD` | The total, tax included, in USD. |
| `EffectiveSubtotalUSD` (`Transaction` only) | The total without tax, in USD (Total − Tax). |
| `EffectiveTaxAmountUSD` (`Transaction` only) | The tax, in USD. |
| `EffectiveShippingCostUSD` (`Transaction` only) | The shipping, in USD. It is already part of the total. |
| `EffectiveAmountUSD` (`Payment`) | One payment or refund, in USD. Negative for a refund. |

A row with `IsPendingConversion = true` is still waiting for its exchange rate (Rule 4) and has no USD amount yet, so every one of its USD amount properties returns 0 until it is converted.

---

## 4. Invoice math

How an invoice's total is worked out, step by step:

```
0. LineSubtotal     = max(0, Quantity × UnitPrice − Discount), rounded to 2 dp            (LineItem.Subtotal)
1. Subtotal         = Σ over LineItem of LineSubtotal
2. invoiceDiscount  = clamp(DiscountIsPercent ? Subtotal × DiscountAmount/100 : DiscountAmount, 0, Subtotal)
3. invoiceCustomFee = max(0, CustomFeeIsPercent ? Subtotal × CustomFeeAmount/100 : CustomFeeAmount)
4. TaxableBase      = max(0, Subtotal − invoiceDiscount + invoiceCustomFee + ShippingAmount)
5. TaxParts         = for each tax part of the lines' codes: Σ over its lines of lineTaxable × Percent/100, rounded to 2 dp once per invoice
   TaxAmount        = Σ over TaxParts, leaving out reverse-charge parts
6. Total            = max(0, TaxableBase + TaxAmount + max(0, SecurityDeposit))
```

In step 5, each line's taxable share is `lineTaxable = LineSubtotal − invoiceDiscount × w + (invoiceCustomFee + ShippingAmount) × w`, where `w = LineSubtotal / Subtotal` (an even share of the lines when `Subtotal` is 0). A line with no code adds no tax. With 100.00 at HST 13% and 50.00 zero-rated and a 10% discount (15.00), the HST line's share is 90.00, so HST is 11.70 and the total is 146.70.

When the invoice's prices include tax, each line's share already holds its tax, so a part's tax is worked out from inside it: `Σ over its lines of lineTaxable × Percent / (100 + P)`, where `P` is the sum of the line code's part rates, rounded to 2 dp once per invoice like the other variant. A part's taxable amount is then its lines' total less the tax inside it, so the two add up to the price. A single sale or purchase is worked out the same way as an invoice with one line: 100.00 at GST 5% + QST 9.975% with tax included is 4.35 + 8.68 = 13.03 tax on 86.97. A reverse-charge code is never inside the price. The tax is then already inside `TaxableBase`, so it isn't added again in step 6.

Zero-rated, exempt and no-tax codes have no parts, so their lines add no tax. An invoice none of whose lines has a code (`InvoiceMath.HasTaxCodes` is false) still uses the invoice's own rate: `TaxAmount = max(0, TaxIsFixed ? TaxRate : TaxableBase × TaxRate/100)`.

Records saved before tax codes get theirs once, when the company is opened (`TaxCodeHeal`), and no saved amount changes. A company with no registrations first gets the ones its country and province suggest. A record with no tax gets the country's no-tax code. Otherwise it gets the first of the home province's codes, then the country-wide codes, whose rates on the record's date give the saved tax within a cent per part (on `TaxableBase` for an invoice or quote, and on the total less tax or on `Amount` for a sale or purchase), or whose percent is the one typed on the invoice: an Ontario sale of 100.00 with 13.00 tax gets HST 13% (ON), and a Quebec sale of 100.00 with 15.00 tax gets GST + QST with parts of 5.01 and 9.99. Failing that it gets a "Tax at x%" code owed to the agency of the home province's default code, where x is the typed percent or the saved tax over the taxable amount to three decimals (a fixed 25.00 on 200.00 is "Tax at 12.5%"); a US company gets "{State} x%" codes owed to its state instead, and one in a state the US rules hold no agency for gets them owed to its own agency (`custom:US`), with a registration for it in place of the state's. A company in a state with no state sales tax, such as Oregon, gets no registration. The saved tax is split over the code's parts in proportion to their rates, with any fraction of a cent the saved figure holds kept on the largest part, so the parts always add up to it. A sale made from an invoice takes the invoice's parts. On a purchase, the claimable shares of the parts that give credits are set so the purchase claims back exactly what Rule 1 gave it before, and a part that gives none, such as BC PST, keeps a share of 0: a BC purchase of 100.00 with 13.00 tax still claims 5.00, and one of 100.00 with 20.00 shipping and 12.00 tax claims its 6.00 on the GST part alone. A purchase none of whose parts gives credits keeps its parts' own shares, and the update counts it. Returns filed before then are marked as filed for every home registration and keep their amounts. A recurring sale or purchase template whose tax is 0 and whose code is a no-tax code takes the code of the latest record it made, or, for a sale template that made none, the code `TaxCodeChooser` gives its customer and first product (a purchase template that made none keeps no tax, as its amount came from a bill that may already hold the tax), and its parts, tax and total are worked out from that code on its own date, so its next records carry tax as its past ones did. A code with no tax, such as No tax on records made without tax, leaves the template as it is. Saved records keep their amounts. A company the first version of the update already did has only these templates looked at again.

**In the invoice and quote editors.** A new line takes the code `TaxCodeChooser.ForSale` gives it from the customer's place and the line's product, and every line is chosen again when the customer changes; the owner can change any line's code. Changing a code, or the "Prices include tax" box, works the parts out again from step 5. Typing a tax amount over the total keeps every line's code and scales the parts to it (`TaxPartMath.ScaleChargedTo`): each part becomes `typed × part / Σ parts`, rounded to 2 dp, with the leftover cent on the largest part (the first on a tie), and reverse-charge parts stay as they are. A Quebec invoice of 100.00 has GST 5.00 and QST 9.98; a typed 13.01 makes them 4.34 and 8.67. A typed tax equal to the one the codes give is no change. A quote saves only its lines that have a description, and its tax and parts are worked out from those lines alone, so a priced row left without a description adds nothing to the tax the editor shows, the saved tax or the invoice made from the quote. A saved invoice or quote keeps the parts it was saved with until a line, a code, the discount, fee, shipping, the "Prices include tax" box or the date changes, so opening and saving it changes no amount, and a typed tax scales those saved parts: GST 5.01 and QST 9.99 with 13.01 typed become 4.35 and 8.66. When a line's code no longer exists, the editor says so and keeps the saved parts and tax whatever else changes, until a code is chosen. A coded document stores its tax over its amount before tax, to three decimals, as `TaxRate` once its tax is worked out again, and keeps its saved `TaxRate` otherwise. The revenue created from an invoice takes the invoice's parts, codes and "Prices include tax" setting.

**In the revenue and expense windows.** A record has one code, which `TaxCodeChooser.ForSale` gives a sale from the customer's place and `ForPurchase` gives a purchase from the supplier, both with the first line's product and category, and it is chosen again when the customer or supplier, or that product or category changes; the owner can change it. A category with no purchase kind chosen takes the kind its name suggests (`SalesTaxKinds.GuessPurchaseKind`), so an Ontario purchase in "Meals" from an Ontario supplier gets the meals HST code, which claims back half its tax. The parts are worked out as for an invoice with one line whose taxable share is `Subtotal + Shipping + Fee − Discount`. With "Prices include tax" ticked the tax is worked out from inside that amount and isn't added to the total again: 226.00 at HST 13% is 26.00 tax on 200.00, total 226.00. On every record whose prices hold the tax, from these windows, an invoice or Shopify, `Amount` and a sale's `Subtotal` hold the tax too, as its lines do: 226.00 here. Anything that needs the amount before tax takes it out with `Transaction.BeforeTax`, `amount × (Total − TaxAmount) / Total`, which gives 200.00: a loss's value (`ReturnLossAmounts.LostValue`), the Amount column on the Revenue and Expenses pages, a return's refund (§10), a refund's tax share (`ReturnLossAmounts.RefundFor`) and the cost of stock bought (§14). A supplier credit for such a purchase holds its tax in its `Amount` the same way, and a schedule correction doesn't add the tax to its total again. Typing a tax amount keeps the code and scales its parts to it (`TaxPartMath.ScaleChargedTo`), so 26.00 typed on a 200.00 HST purchase is one part of 26.00; the typed tax stays until the code or the "Prices include tax" box changes, which works the tax out again from the amount before tax. A code with no part that charges tax, such as exempt, zero-rated or no tax, has nothing to carry a typed tax, so the tax goes back to what the code gives, as in the editors. The record stores its tax over the amount it was worked out on less any tax inside it, to three decimals, as `TaxRate`: 200.00 plus 20.00 shipping at HST is 28.60 tax and 13. As in the editors, a saved record keeps its parts and its `TaxRate` until an amount, the code, the box or the date changes, so opening and saving it changes no amount, and a record whose code no longer exists keeps its saved tax until a code is chosen. A copy works its tax out from its code on its own date, so a copy today of a Nova Scotia purchase from before the HST fell to 14% charges 14%, unless the original's tax had been typed over what its code gave, which the copy keeps. A bill recorded from a purchase order gets its code too, but keeps the order's amounts, which hold no tax: its tax stays 0 until the owner types one or changes the code.

**The company's own codes.** A code the company made can be marked from the tax code picker as the one new sales at its place (its country and state or province) start with, one per place (`TaxCode.IsDefault`), so a US sale to a customer with no sales at that state yet gets it before the code last used there. The picker offers this only where the chooser uses the owner's codes, which is a US place, other than a code standing in for a state the rules hold, or a country without a rules file; elsewhere the rules file's default decides. A code of the company's own that no sale, purchase, invoice, quote, recurring template or category names can be removed from the picker (`IntegrationTaxCodes.InUse`), and a record open with it is given its code again. Both can be undone.

**Where the chooser looks.** A code limited to goods or services (`supply` in the rules file) is the default for that supply ahead of its region's general default, so a BC business's services to a BC customer take GST 5% alone (`gst-bc-services`), as most services there carry no PST, while its goods take GST + PST (BC); software and telecommunication services, product kind digital services, keep PST. A member of the business's bloc counts as a member even without a rules file of its own, from the bloc's list of members: a French business's goods to a Belgian consumer take French VAT until its sales to consumers in other member countries pass 10,000 EUR, and after that take no tax and appear on the list of places it may need to register in. Goods sold to a business with a tax number in another member country take the home file's intra-EU supply code (`businessGoodsInBlocCode`), which prints the exemption on the invoice: "Steuerfreie innergemeinschaftliche Lieferung" for a German business. Within the bloc a customer counts as a business only when its tax number can be a VAT number of its member country: after spaces, dots and dashes, no prefix or the member's own (EL for Greece), then up to 12 letters and digits with at least 2 digits (`VatNumbers.CouldBeFrom`), so "n/a" or a German number on a French customer is a sale to a consumer. In a country whose rules mark its territories as taxed apart (`territoriesTaxedApart`), such as Spain's Canary Islands, Ceuta and Melilla, the country's taxed codes never reach a place in those territories: the Canary Islands take the IGIC codes of their own region and agency, and Ceuta and Melilla, whose IPSI Argo Books hasn't checked, take the owner's own codes as a region with no agency does. A seller in the bloc follows the bloc's rule for sellers abroad when it sells to another member, not the member's own rule for sellers outside the bloc, so consulting for an Estonian consumer stays German VAT and never counts toward the threshold. Digital services to a consumer abroad are taxed where the consumer is; inside the bloc the same threshold decides, so a Danish business's e-book to a Swedish consumer takes Danish VAT under it and, with an OSS registration, Swedish VAT over it, while one to a Swedish business is reverse charged. A British or German business's digital service to a consumer in a country it isn't registered in takes no tax and shows on that list.

**US product kinds.** A product kind code at a US place wins over the owner's combined code, so groceries in Texas take no tax at all and clothing in Minnesota is exempt. Where the state taxes the kind at its own rate but local tax still applies (`keepsLocalTax`), the sale takes the kind code joined to the owner's code for the place, `US:tn-groceries+custom:{id}`: its parts are the kind code's and the owner's parts above the state's general rate, so a Nashville grocer with a 9.25% code (7% state, 2.25% local) charges 4% + 2.25% = 6.25% on food. A part of the owner's code at exactly the state's rate is the state's own and the rest are local; one part holding both gives a "Local sales tax" part for what lies above the state's rate. A code limited by price (`priceUnder`) applies only to a product whose own price is under the limit, as New York clothing under \$110, and `exemptPerItem` leaves the first part of each item's price untaxed, worked out from each line's quantity and unit price: a \$200 coat in Massachusetts is taxed on \$25, 1.56. A New Hampshire business registered for the Meals and Rooms Tax charges it on its meals and rooms, though its other sales take no tax.

**From a scanned receipt.** The scan keeps each tax line the receipt prints, with its name, amount and the rate when one is printed, and the record's tax is their sum, or the tax as changed in the review. A sale or purchase made from the scan, on the desktop or from the phone, gets its code from `ScannedTaxMatcher`: a code whose parts are each named by one line, by the part's name or a name its rules file lists for it (TPS for GST, TVQ for QST), takes the printed amounts as its parts. When more than one code fits, the one whose rates match the printed rates wins, then the one whose rates on the total less tax give the printed amounts, then the code `TaxCodeChooser` gives the record, so an Ontario business's receipt with HST 15.00 on 100.00 gets a 15% HST code, not HST 13% (ON). A BC receipt with GST 5.00 and PST 7.00 on 100.00 gets GST + PST (BC) with parts of 5.00 and 7.00, and one with TPS 2.50 and TVQ 4.99 gets GST + QST, wherever the business is. When no code fits, as with one line called "TAX", the record takes the chooser's code with its parts scaled to the tax (`TaxPartMath.ScaleChargedTo`): 13.00 on an Ontario receipt is HST 13% with one part of 13.00. A tax changed in the review scales the matched parts to it the same way. A chooser's code with no part that charges tax can't hold printed tax, so such a record keeps its tax with no code. Switching a receipt between expense and revenue gives the new record its own side's code the same way, with its old parts as the lines, so a Quebec meals purchase that becomes a sale gets GST + QST with the same amounts. The switched record keeps its tax and total exactly as saved, a tax of 0 included. A new scan keeps them too, except that one with no tax lines whose tax is left at 0 in the review has no tax figure of its own and follows the import rule below; a printed tax of 0.00 is a figure, and the tax stays 0. A new scan whose tax ends at 0 takes the home no-tax code in place of a code that charges tax, as an import does.

**From an import.** A sale or purchase brought in from a spreadsheet, Stripe or the Argo Books API gets the code its "Tax Code" column names, by id (such as `CA:gst`) or by name, and otherwise the code `TaxCodeChooser` gives it, as in the windows (`ImportedTax`). It keeps the tax it came in with, and the code's parts on the total less tax are scaled to it (`TaxPartMath.ScaleChargedTo`): a Quebec company's purchase of 100.00 with 14.00 tax gets GST + QST with parts that add up to 14.00, and an Ontario company's Stripe charge with 13.00 tax gets HST 13% (ON) with one part of 13.00. A code with no part that charges tax can't hold imported tax, so such a record keeps its tax with no code. A record imported with a tax of 0 and no code named takes the home country's no-tax code in place of a chosen code that charges tax, as the update above and Shopify do (`IntegrationTaxCodes.HomeNoTax`), so an Ontario sale of 100.00 with no tax gets No tax whether it comes from Stripe, Shopify, a spreadsheet or the API; a reverse-charge code stays, since it charges the record nothing. In a country Argo Books hasn't checked, the import makes a "No tax" code when the company has none, and undoing the import or a new scan takes it away again unless a record, recurring template or category names it. Undoing or redoing a spreadsheet import changes only the codes the import itself made or took away, so a code made or deleted since stays as it is. An import with no tax figure of its own, such as a spreadsheet row with no Tax column, or a Stripe charge whose invoice has no tax worked out (a missing or null `tax`, while a `tax` of 0 is a figure), takes its tax from its total. When the total is more than its amount plus shipping and fee less discount, the difference is its tax, kept as given with prices that leave the tax out: a row with a unit price of 100.00 and a total of 121.00 has 21.00 tax on 100.00. When the total is that amount, the record is saved with "Prices include tax" if the country's rules say prices include tax, and its tax is worked out from inside its total, its amount holding the tax as in the windows: 121.00 at a 21% rate is 21.00 tax on 100.00. A new scan with no tax lines and its tax left at 0 follows the same rule. Processing fees from Stripe, the API and Shopify take the purchase code with their own tax, or the no-tax code when their tax is 0. An imported invoice's lines with no code take the chooser's code under the same rules, its parts keep its tax, and a sale made from it or naming it takes its code and parts, scaled to the sale's own tax when that differs. A row that updates a saved record changes its code and parts only when the row changes its tax, its code or its "Prices include tax" setting, so importing the same file again changes nothing, and a row in a filed period is still left out (§17). The spreadsheet export writes "Tax Code" and "Prices Include Tax" on the Sales and Purchases sheets, so an exported sale comes back with its code. Shopify orders keep the codes their own tax lines name, and an order abroad whose lines are each a home tax at its home rate, named nothing by the destination's rules, takes the home code, since a store can charge home tax on an export, and Steam sales keep no tax on the home country's no-tax code, since Steam collects the tax.

**From a bank statement.** A statement line gives only the money that moved, so its total is taken to hold its tax whatever the country's prices usually do, and the record is saved with "Prices include tax" (`BankLineImportService`). Each line's review row shows the code it is imported with, the one its supplier or customer, product and category give (`BankLineImportService.StartingTaxCode`), and the code can be changed there; its parts are worked out from inside the total, so an Ontario purchase of 113.00 gets HST 13% (ON) with 13.00 tax on 100.00 and claims the 13.00, and an Ontario sale of 113.00 owes 13.00. A code picked in the review stays when the line's product or supplier changes, and the merchant's bank rule remembers it, so the next statement's lines from that merchant start with it; a code the chooser gave is not remembered, so it follows the supplier and product. A company not registered for sales tax shows no code column and imports every line on the home no-tax code. A record a statement brought in with no code and no tax keeps its amounts until it is edited: giving it a code in its window ticks "Prices include tax", so its tax comes from inside the total the bank showed and the total stays as it was (`ImportTracking.IsFromBankStatement`).

**Recurring records and quotes.** A recurring sale, purchase or invoice copies its template's codes, and each one made works its parts out again at the rates in force on its own date, so a monthly sale set up before a rate rise charges the new rate from the day it starts. The schedule editor gives a new recurring sale or purchase the code `TaxCodeChooser` gives it from the customer or supplier and the product, chosen again when either changes, as in the windows, and the owner can change it; editing a schedule keeps its template's code. The schedule's amount is before tax unless the country's prices include tax, and the template's parts are worked out on its start date: a monthly Quebec sale of 100.00 makes sales of 100.00 with GST 5.00 and QST 9.98. A schedule saved before tax codes gets its code from the update above, so an Ontario retainer whose sales carried HST makes its next sale with HST 13% (ON). Correcting past entries to a schedule's new amount works the tax out again on an entry whose tax its code gave, and keeps a tax typed over it. Converting a quote copies its lines' codes and works the tax out again at the invoice's date, so a quote accepted after a rate rise is invoiced at the new rate. As with a copy, a template or quote whose tax was typed over what its codes gave on its own date keeps that tax, and only its parts follow the new rates, scaled to it: a template of 100.00 with 19.00 typed over 20% VAT still charges 19.00 after the rate rises to 21%. A record or quote whose code no longer exists keeps the tax it has.

`InvoiceMath` does steps 1 to 6, and all C# code that needs these figures calls it. The one other copy is the script inside the editable invoice preview (`PaperTaxScript`, run by `InvoicePreviewControl`), which repeats the same steps in JavaScript as the owner types, with the same per-line shares, per-part rounding and scaling of a typed tax.

- The invoice-wide discount and fee appear as their own lines on the invoice, separate from `Subtotal`. A percentage discount or fee is a percentage of `Subtotal`.
- An invoice or quote with tax parts shows one tax line per charged part ("GST 5%", "QST 9.975%") instead of one tax line. A part at 0% that comes to 0.00 is left off while another part charges tax, such as Ghana's COVID-19 levy beside VAT, NHIL and GETFund from 2026. When its prices include tax, the totals have no tax line, since the tax is already in `Subtotal`, and "Prices include tax." sits under the items with each part's tax beneath it, so the lines still add up to the total. A document with codes, no charged part and no tax, such as a zero-rated, exempt or reverse-charge sale, has no tax line. A document with neither codes nor parts shows the invoice's own rate as one line (`TaxSystems.InvoiceLabel`), as before. The preview of a quote takes its tax lines from the rows a save keeps, as the editor does. Under the items the document prints the invoice note of each code its lines use, whatever the code's treatment, and a reverse-charge sale whose code has no note prints "Reverse charge: the customer accounts for the tax." The business's registration numbers print under its address as "{agency}: {number}", each number once, on any document with codes or parts, and always on a purchase order.
- A discount on a single line only reduces that line, so a line discount bigger than the line makes the line free rather than reducing other lines.
- The invoice-wide discount can't be more than `Subtotal`, so shipping is still charged even when the discount covers all the goods.
- Each line's code decides its tax. A line item's own `TaxRate` isn't used.
- **Security deposit** is a refundable hold against damage. It is added to the total but isn't taxed and isn't revenue, so the revenue created from the invoice is `Total − SecurityDeposit`. §15 covers a deposit that is kept, and §8 covers how refunds treat it. Helper: `SecurityDeposits`.

---

## 5. Payment totals on an invoice

Each invoice keeps these running totals, worked out from its payments. After changing an invoice's payments, the payment form, portal sync, currency conversion and recurring invoices call `InvoiceTotalsService.Recalculate(invoice, allPayments)`. The spreadsheet importer is different: it takes `AmountPaid` from the sheet, and sets `Balance` to `max(0, Total − AmountPaid)` when the sheet gives an amount paid, and to the sheet's balance when it gives only that. When it gives neither, a row whose status is Paid, Refunded or PartiallyRefunded was paid in full, so `AmountPaid` is the total and `Balance` is 0, unless the invoice already has payments recorded against it. Then its amounts are worked out from those payments with `InvoiceTotalsService.RecalculateFromPayments`, so they agree with its payments; the invoice's currency is set first, since only payments in its currency count. Any other row owes the total less what was already paid. It then works out the status from them (§6). Both imports, the column one and the AI one, set the balance this way.

**Updating an existing record.** Both imports change only what the sheet gives. The column import changes the fields it has columns for, and the AI import the fields its row gives a value for (`RecordLists.FillAbsent`), whatever the record: an invoice, a revenue, an expense, a payment, a customer, and so on. So a sheet that only updates the status of existing invoices leaves their amounts as they are, one that gives only a new total keeps what was already paid, and a record's USD amounts are converted again only when something they are worked out from (a date, an amount or the currency) is given. A part of a record made of several fields, such as an address, is updated field by field too: a sheet with only a City column, or an AI row giving only the city, keeps the street and country.

A revenue's or expense's lines follow one rule in both imports (`SpreadsheetImportService.SetSingleLine`). A new record gets one line for the product its description names. An existing record with one line, or none, has that line rebuilt when the row gives any field it is made from (the product or description, quantity, unit price, tax or pre-tax amount), keeping the line's own values for the ones the row leaves out; a row that gives none of them leaves the lines alone. A product or description that is still the line's own description, or the current name of its product (ignoring case and surrounding spaces), keeps the line's product. The product is looked up by name only when the text changed, so re-importing the app's own export, whose Product column is the record's description, doesn't move a sale onto another product when its product was renamed since or shares its name with another. A record with several lines keeps them, since one row can't describe them. Its pre-tax amount, when the row gives a quantity or unit price, is its lines' subtotal (`InvoiceMath.Subtotal`), as when the app saves it; for a record with one line or none it is quantity × unit price. The export writes a multi-line record's total quantity and average unit price, and their product is not the lines' sum. A revenue that names an invoice takes the invoice's lines only when it is new, has no lines, or the row moves it to another invoice; an existing sale keeps its own lines and the cost of goods sold they carry. How a changed line affects stock is in §14.

| Field | How it's worked out | Notes |
|---|---|---|
| `AmountPaid` | Σ `Amount` of the payments that aren't refunds, in the invoice's currency | Refunds don't reduce it. |
| `AmountRefunded` | Σ of the refund amounts as positive numbers, in the invoice's currency, leaving out credit notes | Never negative. |
| `AmountCredited` | Σ of the credit note amounts as positive numbers, in the invoice's currency, leaving out write-offs | What returns took off what the customer owed (§10). |
| `AmountWrittenOff` | Σ of the write-off amounts as positive numbers, in the invoice's currency | What was written off as bad debt (§8). Kept apart from `AmountCredited`, so a write-off never makes the invoice paid in full. |
| `Balance` / `BalanceUSD` | `max(0, Total − AmountPaid − AmountCredited − AmountWrittenOff)`. In USD: `TotalUSD × Balance / Total` when every payment and credit note (write-offs included) is in the invoice's currency, so what is still owed is valued at the invoice's rate. Otherwise `max(0, TotalUSD − Σ EffectiveAmountUSD of the payments that aren't refunds − Σ |EffectiveAmountUSD| of the credit notes and write-offs)` | What the customer still owes. A refund doesn't increase it. |

When a company opens, these totals are recalculated once for every invoice that has payments, to repair any old errors (`CompanyManager.HealInvoiceTotalsIfNeeded`). It only runs again when that repair logic changes. An invoice imported without payments keeps the `AmountPaid` the import gave it.

A payment can't be recorded on a Draft invoice, because a draft has no revenue until it is sent. A sheet can still give a Draft invoice an amount paid. The import then treats that amount as a payment: the invoice is no longer a draft (§6), and it gets its revenue like any other invoice imported with an amount paid.

Payments recorded together, one payment that settles several invoices of a customer, are one `Payment` per invoice sharing a `GroupId`, which is the id of the payment's first part when it was recorded and stays the same through edits. Each part counts toward its own invoice's totals above, so grouping changes no total. Bank matching treats the group as one record and matches it by its total (`PaymentGroups`).

A refund never changes the payment it gives money back on. The original payment keeps the full `Amount` received, including any processing fee the customer paid. Refunds are subtracted from totals only, never from the amount shown for a single payment.

---

## 6. Invoice status

| Status | Meaning | How it's set |
|---|---|---|
| `Draft` | Being prepared; never sent. | Saved without sending. |
| `Pending` | Ready but not sent yet. | Only by a spreadsheet import. |
| `Sent` | Sent to the customer, waiting for payment. | When the invoice is sent. |
| `Viewed` | The customer opened it. | Only by a spreadsheet import. |
| `Partial` | The customer paid some and still owes the rest. | Some paid, but not paid in full. |
| `Paid` | Paid in full (`Invoice.IsPaidInFull`), counting credit notes as paid. | When a payment or credit note covers the balance. An invoice a credit note settles shows as Paid, as accounting software shows an invoice a credit note closes. |
| `Overdue` | Past its due date and still owed (not paid in full, and `Balance > 0`), and not a Draft, Paid, Refunded, Cancelled or WrittenOff invoice. | Always worked out when shown (`Invoice.IsOverdue`), never saved. A spreadsheet import reads a sheet's Overdue as Sent. An old file can still hold a saved Overdue; it counts for nothing, and the invoice shows as Sent until it really is overdue. |
| `Cancelled` | The invoice was voided. | Only by a spreadsheet import. |
| `PartiallyRefunded` | Paid, then refunded less than `Total`, or refunded in full and then paid again. | The refund status rule below. |
| `Refunded` | Paid, then refunded in full with no later payment. | The refund status rule below. |
| `WrittenOff` | The customer will not pay what is still owed. | A write-off covers what is still owed. Set by Write off on the Invoices page. |

**Paid in full** compares the amount paid, plus any credit notes, with the total as the invoice reads, both rounded to the currency's displayed places (`Invoice.IsPaidInFull`), not the stored figures. A payment one displayed cent short has not paid it. Totals are stored at full precision and only the displayed figure is rounded (§2, Rule 3), so a percentage tax, discount or fee routinely leaves a total like 37.6629 on an invoice that reads $37.66. The customer pays what it reads, and the third of a cent left over would otherwise keep the invoice owing, and eventually overdue, while the revenue linked to it already counted as collected. Every question about whether an invoice is settled goes through `Invoice.IsPaidInFull`: the status above, `Invoice.IsOverdue` (§6), and the payment status of the revenue it is linked to (`SyncLinkedRevenueStatus`, §7).

`InvoiceTotalsService.RecalculateStatus` sets the five payment statuses: Paid, Partial, PartiallyRefunded, Refunded and WrittenOff. An invoice keeps any other status until its first payment, refund, credit note or write-off arrives, and that earlier status is saved in `Invoice.StatusBeforePayment`. If every payment is later removed (deleted, undone, or moved to another invoice), the invoice goes back to that status, so it is owed again and can become overdue. A written-off invoice whose write-off no longer covers the balance, because the write-off or a payment under it was removed, also goes back to that status (Sent when it has none) and from there to Partial or Paid as its payments decide. A spreadsheet import saves the earlier status the same way when it works an invoice's status out from its amounts (below): the status the sheet gives (for one that says Paid or Partial, the invoice's own earlier status, or Sent) is kept in `StatusBeforePayment` as the amount paid moves the invoice on. Only a payment status set with no amounts, as by a sheet that updates just the Status column, leaves an invoice without an earlier status unless it already had one, and such an invoice keeps the status it has.

**Imported invoices.** The spreadsheet importer takes the sheet's status, reading Overdue as Sent. Cancelled, Refunded and PartiallyRefunded can't be worked out from an amount paid, so one the sheet gives is taken at its word whatever the amounts, and so is one an existing invoice already has when the sheet gives no status: a cancelled invoice with a payment stays Cancelled, and so is never overdue. Every other status, Draft included, is one the amounts decide. The invoice starts from the status it had before any payment (`StatusBeforePayment`, or Sent when it has none), and `RecalculateStatus` moves it on with the imported amounts, as if the amount paid had arrived as a payment. So an Overdue or Sent invoice with 50 of 100 paid becomes Partial, one paid in full becomes Paid, an unpaid Draft, Pending, Sent or Viewed invoice keeps its status, a Draft with an amount paid becomes Partial or Paid, as `RecalculateStatus` moves a Draft on at its first payment, and one marked Paid or Partial with nothing paid is Sent and owes its total. A row for a new invoice that gives no status is read as Draft, so one paid in full still becomes Paid. A row that updates an existing invoice and gives no status keeps that invoice's own status, which its amounts then work out the same way when the sheet gives any. A status counts as given only when it is one of the statuses above, in any case and ignoring spaces, hyphens and underscores, or one of a few other spellings: Canceled, Void and Voided are Cancelled, Paid in full is Paid, and Partially paid is Partial. Anything else, such as Open or Unpaid, is read as giving no status, so the amounts decide it (`SpreadsheetImportService.ParseImportedInvoiceStatus`). A sheet that updates existing invoices with a Status column and no amount columns, such as one marking a batch paid, sets the status as given, except that Overdue is still worked out from the stored amounts.

**Refund status rule** (`InvoiceTotalsService.RefundedStatus`). `Total` here is the total less any credit notes, what the customer was to pay. If less than `Total` has been refunded, the status is PartiallyRefunded. If at least `Total` has been refunded, it is Refunded, unless the customer then paid again so that net paid (`AmountPaid − AmountRefunded`) is still at least `Total`, in which case it is PartiallyRefunded. A processing fee the customer paid isn't refunded, so a $100 invoice paid with a $3 fee and refunded $100 is Refunded.

Screens and report tables show `InvoiceTotalsService.DisplayStatus`: Overdue if the invoice is overdue; otherwise, if it has refunds, the refund status rule worked out fresh; otherwise the saved status, with a saved Overdue shown as Sent. Never show the saved `Status` on its own. The Invoices page's status filter matches this displayed status.

Every overdue count and total (the Invoices page card and Overdue filter, the dashboard's Overdue Invoices card and Upcoming Invoices list, customer payment standings, the overdue notification and the Insights card) uses `Invoice.IsOverdue` and nothing else. A draft is never overdue, because it was never sent and nobody owes it yet.

The invoice document (the preview, the email and the page on the payment portal, all drawn by `InvoiceHtmlRenderer`) marks the due date as overdue from `Invoice.IsOverdue` too. An invoice being sent is drawn with the Sent status it goes out with, so a draft whose due date has already passed shows as overdue, and the create form's preview does the same. A cancelled, refunded or fully paid invoice never shows as overdue. A quote is drawn as a draft invoice, so it never shows as overdue.

---

## 7. Revenue `PaymentStatus`: which revenue counts as collected

`Revenue.PaymentStatus` is the `RevenuePaymentStatus` enum. When a company file loads, a blank or unrecognised value is read as `Paid`.

| Value | Counts as collected? |
|---|---|
| `Paid` | ✅ Yes (the default for new rows) |
| `Complete` | ✅ Yes (an old name for Paid, from earlier imports) |
| `Partial` | ❌ No |
| `Pending` | ❌ No |
| `Unpaid` | ❌ No |
| `Overdue` | ❌ No |

Always check with `RevenueAggregator.IsCollected(revenue)` rather than comparing the enum yourself. The spreadsheet importer's `NormalizePaymentStatus` turns free-form text into the enum.

**Revenue created from an invoice** counts as collected once the invoice is paid in full. It stays collected after a refund, because the refund is subtracted separately, on its own date (§8). `InvoiceTotalsService.SyncLinkedRevenueStatus` updates it whenever a payment is recorded or removed, whether by hand or through the payment portal.

---

## 8. Refunds

A refund is subtracted from revenue, profit and tax owed on the day the refund was issued, not on the day of the original payment.

A **credit note** (`Payment.IsCreditNote`) is the part of a return taken off what the customer still owed rather than paid back (§10). It is stored as a refund, so it comes off revenue and tax on its date the same way, but no money moves: it is left out of cash, the cash flow statement, the general ledger's payments, bank matching and the refund figures on the Analytics page, and it comes off the invoice's balance and receivables like a payment. A figure that counts only paid sales, such as the dashboard, counts a credit note only once the sale it credits is paid (`RefundAggregator.ForPaidSales`), since until then it hasn't counted the sale either. The formal reports count every sale and every credit note.

A **write-off** (`Payment.IsBadDebt`) is a credit note for what a customer still owes and will not pay, made by `BadDebts.Create`. It is a credit note, so it takes the tax off tax owed on its own date and clears the invoice's balance and receivable, and it never moves cash, so it is left out of cash, the cash flow statement and bank matching. Its pre-tax part is not less revenue but a **Bad Debts** expense on its date, so net income is what it would be for an ordinary credit note. It is never counted as collected, and the dashboard, Analytics, Insights and the refund figures leave it out (`RefundAggregator.ForPaidSales`), while the tax methods still count its tax. `RefundAggregator.GetBadDebtsPreTaxInDateRangeDisplay` adds up the expense. Any part of the balance that is a security deposit still held is the write-off's `DepositAmount`: it was never revenue, so it is neither taxed nor a bad debt, and the deposit stops being held (`BadDebts.DepositPart`).

### Effect on revenue

Revenue is reduced by the refund, except for any part of the refund that gave back a security deposit (below):

```
Revenue in period = Σ Revenue.EffectiveTotalUSD (paid only, in the date range)
                  − Σ |Payment.EffectiveAmountUSD| × Payment.RevenueShare for refunds in the date range
```

Helper: `RefundAggregator.GetRefundedInDateRangeUSD(payments, start, end)`.

### Effect on profit and tax

Part of every refund is tax being handed back. Profit only loses the part that was revenue before tax, and tax owed loses the rest:

```
Per refund:   pre-tax part = |Payment.EffectiveAmountUSD| × Payment.RevenueShare
                             × ((Invoice.Total − Invoice.SecurityDeposit − Invoice.TaxAmount) / (Invoice.Total − Invoice.SecurityDeposit))
              tax part     = |Payment.EffectiveAmountUSD| × Payment.RevenueShare − pre-tax part
Recorded tax: a refund that stores its own tax (`Payment.RefundTaxAmount`, set by marking a sale returned) uses it instead:
              tax part     = |Payment.EffectiveAmountUSD| × |RefundTaxAmount| / |Payment.Amount|
Fallback:     if the refund has neither, or its invoice is all deposit, the whole amount counts as pre-tax
```

A processing fee the customer paid on top of the invoice carries no tax, so the part of a refund that gives it back is taken out before the invoice's tax share is applied (`RefundAggregator.FeesReturned`, `TaxPortion`). The refunds of one payment are taken in date order and its fee counts as returned after the rest of it: 1,000.00 + 200.00 VAT paid as 1,236.00 with a 36.00 fee and refunded in full hands back 200.00 of tax, not 206.00, and refunded as 1,000.00 then 236.00 hands back 166.67 and 33.33. Sales tax figures (returns, the Sales Tax page, the Tax Summary, the tax charts and the Balance Sheet's payable) allow for the fee this way, and so does the part that comes off profit: it is the refund's revenue part less that tax, so the full refund above takes 1,036.00 off profit, the 1,000.00 sale before tax and the 36.00 fee (`PreTaxPortionUSD` with the fee returned). Threshold counts, the distance selling total and the "may need to register" list, count sales only, so they take 1,000.00 off, as the fee was never a sale (`RefundAggregator.SalesBeforeTax`).

The pre-tax share is taken from the invoice's total less its deposit and tax, not from `Subtotal / Total`, because `Subtotal` leaves out the invoice-wide discount, shipping and fees (§4). Helpers: `RefundAggregator.PreTaxShare`, `PreTaxPortionUSD`, `TaxPortionUSD`, `GetRefundedPreTaxInDateRangeUSD`.

A refund's tax part is split over the sale's tax parts in proportion to their amounts, each share rounded to the cent and the leftover cent, and any fraction of a cent the refund's tax holds, on the largest part, so each agency's return takes back its own share (`RefundAggregator.TaxParts`). Half of a \$114.98 Quebec sale hands back \$2.50 GST and \$4.99 QST.

### Refunds that give back a deposit

A deposit was never revenue (§4), so the part of a refund that returns it doesn't reduce revenue. Each refund records that part in `Payment.DepositAmount`, and the sums above use `Payment.RevenueShare`, the share of the refund that isn't deposit.

- A refund made in Argo Books says how much of it is deposit: the refund form shows the deposit as its own line, and the payment sync records that line's amount.
- A refund made directly in the payment provider's dashboard doesn't say, so it is taken from the deposit first, since that is usually what such a refund is for.
- Either way, the deposit part is never more than the deposit still held: the deposit less earlier refunds of it and any part the business kept. Refunding a deposit the business had kept does reduce revenue, because keeping it had made it revenue.

`DepositAmount` is set when the refund syncs (`PaymentPortalService`), and for older refunds by the one-time repair when a company opens. Helper: `SecurityDeposits.RefundPortion`.

---

## 9. Expenses

An expense is paid on the day it is recorded, unless it is a **bill**: one paid after it arrived, which has a `DueDate` and, once paid, a `PaidDate`. Unticking Paid on the expense form makes it a bill, due 30 days after its date unless another day is picked. It is paid by ticking Paid again, by Mark as paid on the Expenses page, or by matching it to a bank line, which pays it on the line's date and owes it again if the match is undone. Once paid it stays a bill, so its due date is kept.

| | Unpaid bill | Paid bill |
|---|---|---|
| Dashboard, Analytics, charts, Insights | Left out (Rule 2) | Counted on its own date, as collected revenue is |
| Income Statement, General Ledger, Tax Summary | Counted on its own date (accrual) | Counted on its own date |
| Cash Flow Statement, Balance Sheet cash | Left out | Counted on its `PaidDate` |
| Balance Sheet Accounts Payable, AP Aging | Owed from its date until its `PaidDate` (`Expense.IsOwedOn`) | Not owed |

Always check with `ExpenseAggregator.IsPaid(expense)` or `Expense.IsOwedOn(date)` rather than reading the dates yourself. Every amount is converted at the bill's own date, as for any expense (Rule 4).

Expense totals include tax (`EffectiveTotalUSD`, Rule 1). Profit uses `OperatingExpenseUSD` instead, which leaves out tracked stock (§14).

A **supplier credit** is an expense below zero: every amount on it, tax included, is negative, so it comes off expenses, cash paid and the tax claimed back on its own date, as standard bookkeeping takes a credit note off the purchase it refunds. Marking a purchase returned records one (Returns and Losses, §10). Its lines are copies of the purchase's, so it comes off the same categories, and the tax it gives back is the purchase's tax in the share of the purchase's whole refund that the credit is (`PurchaseTax.Claimable` mirrors the purchase's claim). It carries the purchase's code, place and "Prices include tax" setting, and its parts are the purchase's below zero: the credit's tax is split over the parts that charge tax in proportion to them, with the leftover cent on the largest, and each part's taxable amount, and the amount of a reverse-charge part, is the purchase's in the share of the amount before tax that the credit gives back. A Quebec purchase of 100.00 with GST 5.00 and QST 9.98 returned in half gives a credit of 7.49 tax, with parts of −2.50 and −4.99 on −50.00 each.

**Payroll.** Approving a pay run records each employee's net pay as an expense dated on the pay date (`PayrollService.ApproveAndRecord`), the money that leaves the bank that day. What was withheld from employees and the employer's own CPP, EI and QPIP are owed to CRA, and Revenu Québec for Quebec employees, until they are paid. Recording that payment on the Pay Runs page (Record remittance, `PayrollBooks.RecordRemittance`) adds one expense per agency for every run paid by that day that has none yet, and links those runs to it. Wages are worked out in the company's currency, and each wage and remittance expense is stored in USD like any other expense, at its own date's rate (Rule 4). A pay run approved ahead of its pay date has no rate yet, so its expenses wait for that date's rate and convert once it can be fetched; until then they count as 0 (§3) and totals that include them show Pending. Voiding a pay run removes its expenses, and undoing the void puts them back waiting again if they still are.

Expenses count money as it leaves, so the dashboard, Analytics and the Cash Flow Statement count a pay run's net pay on its pay date and its remittance on the day it is paid. The formal reports count payroll on the accrual basis instead (§10).

---

## 10. Formal reports and other screens

`AccountingReportDataService` builds the formal reports (Income Statement, Balance Sheet, Cash Flow, General Ledger, and similar), and `ReportTableDataService` fills the transaction tables in the Report Builder. Both deliberately follow accounting conventions instead of the dashboard rules:

- The Income Statement, General Ledger and Report Builder revenue tables show revenue without tax (`EffectiveSubtotalUSD`), because the Balance Sheet shows tax separately as Sales Tax Payable. Their expense amounts are what each expense cost the business (`PurchaseTax.CostUSD`, Rule 1), so tax claimed back comes off Sales Tax Payable instead and tax that can't be claimed is an expense. Cash figures and Sales by Product (§13) include tax (`EffectiveTotalUSD`). For a business registered under a simplified scheme, the Income Statement adds a "Sales tax kept under {scheme name}" line under revenue, such as "Sales tax kept under Quick Method", which counts in Total Revenue and Net Income: the tax its sales and refunds in the range keep (Rule 1), at each one's own date. It shows even when the range kept nothing.
- The Tax Summary and the Balance Sheet set only the tax claimed back against the tax collected. Where none is claimed back, the Tax Summary leaves out its tax paid section.
- For a company with sales tax registrations whose own country Argo Books has checked, the **Tax Summary** groups by agency and then by part, in the company's currency. Each part is its own line set, named by the part; two parts of one name, such as Germany's VAT at 19% and at 7%, carry their rate ("VAT 19%", "VAT 7%"), and a One Stop Shop part carries the member state's agency ("VAT (Yland Tax Office)"). Under each part come the tax collected, refunded, claimable, owed under the reverse charge and repaid on lost goods (§10) (lines that are 0 left out, except collected), indented, then the part's net, so Revenu Québec's GST and QST each show their own. A "Tax without a tax code" line covers records with tax but no parts, then comes what the agency is owed. After the agencies, tax collected and refunded on parts owed to an agency none of the registrations files is a group of its own, "Tax collected for places you're not registered in", a line per part naming its agency and a total, and that total is part of the net. Under a simplified scheme, the tax collected and refunded on each part, less the tax kept under the scheme, add up to what its sales owe under it, and that line, the claimable, reverse charge and repaid on lost goods lines and the tax without a tax code add up to what the agency is owed. Each indented set adds up to the line below it, and the lines one level in add up to the agency's Owed line. These are the Sales Tax page's figures for the report's dates (`SalesTaxReturns.For` and `SalesTaxReturns.TaxWithoutParts`, §17). The agencies' Owed lines add up to the Balance Sheet's one Sales Tax Payable line only when the report starts on or before the first taxed record and no return in its dates has been paid; otherwise the payable also holds what was owed before the start and takes off what was paid. A BC sale of 100.00 has a Canada Revenue Agency group with GST collected 5.00 and a British Columbia Ministry of Finance group with PST collected 7.00, and the net is 12.00, the Balance Sheet's GST/HST Payable. An Ontario services business on the Quick Method with 10,000.00 + 1,300.00 HST in a quarter shows HST collected 1,300.00, tax kept (418.60), owed on sales 881.40 and owed 881.40. A company with no registrations, or whose country hasn't been checked, keeps the summary by rate (§13).
- On the Analytics Taxes tab, Tax Rate Distribution counts a record with tax parts once at each part's rate, so that BC sale counts in the 1-5% and 6-10% brackets rather than 11-15% for the 12% they add up to. Tax Collected vs Paid can show the tax collected as a line per agency (By agency, offered when the period's paid sales owe more than one), each sale's and refund's tax shared over its parts by their amounts, and records without parts on the Tax Collected line.
- They count all revenue in the date range, paid or not. Accountants call this the accrual basis.
- Cash (on the Cash Flow Statement and the Balance Sheet's Cash line) includes tax: paid revenue that has no invoice, plus every payment (refunds count as negative), minus every expense on the day its money left, which for a bill is its `PaidDate` (`ExpenseAggregator.SumCashPaidDisplay`, §9). Money the owner put in adds to it and money the owner took out comes off it (§18). Money borrowed adds to it and the principal of a loan payment comes off it, while the interest is already an expense (§19).
- The Balance Sheet's **Accounts Payable** is what sent purchase orders had not yet received or been billed for by the end date, plus the bills owed on the end date (§9). A unit counts as received on the day it was received in the app: the day of the stock adjustment the receipt made, or, for a product that doesn't track stock, the day the order notes for that receipt (`PurchaseOrder.UnstockedReceipts`). A unit with neither, such as one on an order imported as received, counts from the order's expected delivery date, or its order date when it has none. A unit counts as billed once an expense recorded with Record Bill on the Purchase Orders page for that order is dated by the end date. Shipping counts while some of the order is still owed and no bill for it is entered. Each order converts at its own rate (`PurchaseOrderPayable.OwedUSD`). The **AP Aging** report lists the bills by supplier and by days past due; purchase orders are owed on delivery, so it leaves them out.
- The Balance Sheet lists **Inventory** as a current asset (`InventoryValuationService.TotalValueAsOf`). It counts each item's stock on hand as of the report's end date, placing each stock change on the date of its sale or purchase, or on its own date when it has neither. A stock record added on the Stock Levels page records its starting quantity as a stock adjustment on the day it is added, so it is not on hand before then. Stock is valued at the item's current `UnitCost` in USD, because the app doesn't keep a history of costs, and converted at the end date's rate (§14, Stock value). The Income Statement shows a Cost of Goods Sold line and Gross Profit whenever a sale in the date range has a cost (§14).
- The Balance Sheet lists **Loans** as a liability, right after Payroll Remittances Owing: what is still owed on every loan on the end date (`LoanBalances.OwedAt`, §19).
- The Balance Sheet lists **Security Deposits** as a liability: the deposit on every invoice issued by the end date, less what refunds by then gave back and any part kept by then (`SecurityDeposits.StillHeld`).
- **Payroll** counts on the pay date, as a cost incurred then whenever it is paid. The Income Statement shows each pay run's gross pay as Wages and Salaries and the employer's contributions as Employer Payroll Contributions, converted from the company's currency at the pay date, and leaves out the expenses that recorded the net pay and the remittances, which would count it again (`PayrollBooks.ExpenseIds`). The Balance Sheet lists **Payroll Remittances Owing** as a liability: each pay run's remittance, run by run at its pay date, until an expense dated by the end date records paying it (`PayrollBooks.OwingAsOf`). The General Ledger lists the wage and remittance expenses under Payroll, and Expenses by Supplier gives them one Payroll row.
- A US pay run's card tips show as their own "Tips paid out" expense category rather than in Wages and Salaries, and its cash tips are left out of wages because the employee already holds them, so only the employer's tax on them is a cost.
- The **Trial Balance** lists the Balance Sheet's accounts on the end date and the Income Statement's for the date range, each on its debit or credit side, with the profit from before the range as Retained Earnings at Start of Period. Owner Contributions is a credit and Owner Draws a debit in the equity section (§18), and Loans is a credit in the liabilities section (§19). The app has no double-entry postings, so the balances are worked out from the records and Owner's Equity is the amount left over. The two columns always agree, which means the report does not prove the records are complete.
- The Balance Sheet's **Accounts Receivable** is what invoices issued by the end date were still owed then, each at its issue date's rate, plus every sale with no invoice that is not marked paid, at its own date's rate, less the credit notes its returns gave by then. Such a sale is income from its date, so it has to be either cash or a receivable.
- **Inventory Valuation**, **Open Invoices** and **Unpaid Bills** list what makes up the Balance Sheet's Inventory, the invoices in its Accounts Receivable, and the bills in its Accounts Payable, with the same dates and exchange rates. Unpaid sales with no invoice are in Accounts Receivable but not in Open Invoices or the AR Aging report, and purchase orders not yet received are in Accounts Payable but not in Unpaid Bills, as with the Accounts Payable Aging report.
- The **Income Statement** can compare with last year (the same dates a year earlier, or the same whole month when the range ends on a month's last day) or show a column per month, up to the last 12 months of the range, with a Total column when there is more than one. Each column is the same calculation over its own dates, in one currency for the whole report (Rule 4). A **Bad Debts** row after Depreciation lists the pre-tax part of invoices written off in the range (§8).
- **Equity** lists the opening bank balance, when one is set. **Owner Contributions** and **Owner Draws**, the money the owner put in and took out from the opening balance's date on (§18), when there is any. **Owner's Equity**, whatever is left of total assets less total liabilities after the other equity lines: what the business owned before these books, such as land or stock already on hand. **Retained Earnings**, the profit to date: the Income Statement's net income from the first record to the end date. Owner's Equity is worked out last, so the Balance Sheet always balances.

### Insights tab (`InsightsService`)

The Insights tab (trends, anomalies, forecasts, recommendations) uses collected revenue and expenses, both with tax included (`IsCollected`, `EffectiveTotalUSD`). It does not subtract refunds (§8). Forecast profit is simply forecast revenue minus forecast expenses, not the Rule 1 net profit.

**Trend comparisons** compare against the period `ComparisonPeriod.For` gives (§12). It works this out from the date preset's name (`AnalysisDateRange.PresetName`), so the page must build its range with `AnalysisDateRange.FromPreset`. A range built with `AnalysisDateRange.Custom` is compared with the same number of days just before it. A forecast range such as "Next Month" is first mapped to this month, quarter or year so far.

**Currency.** Insights does its analysis in USD and converts only the amounts it shows. Like a report, each run picks one currency for everything (Rule 4), except that it ignores dates after today, since it never converts anything at a future date. Amounts in descriptions, averages included, convert each row at its own date, and the overdue total converts each invoice's balance at its issue date. Forecast cards, ranges and Past Predictions convert their stored USD figures to the company's currency at today's rate (`InsightsPageViewModel.FormatForecastAmount`). The sample numbers shown to free users are for illustration only and are never converted.

**Top Performing Product** compares each product's collected revenue with its `CostPrice` converted to USD at each sale's date. A sale still waiting for its rate, or a line whose cost price can't be converted yet, is left out of the comparison rather than counted as having no revenue or no cost. A product with under a cent of revenue in the period has no meaningful margin and is left out too.

**Forecast accuracy.** A forecast is saved under the future period it covers. Once that period ends, it is checked against actual results worked out the same way the forecast was (`ForecastAccuracyService.ValidatePastForecasts`, `RunBacktestAsync`).

### Returns and Losses

A return (items returned by customers or sent back to suppliers) and a loss (lost or damaged stock) are records of goods. A return's money reaches the books through the refund recorded with it (`ReturnRefunds`, `Return.RefundRecordId`), which is what changes revenue, expenses, tax and cash; a loss changes none of them, apart from the purchase tax some countries take back on lost goods (below). The Financial Impact charts and stat cards add up `Return.RefundAmount` and `LostDamaged.ValueLost`. The Analytics return cards (Total Returns, Return Rate and Financial Impact) and the Financial Impact chart count only customer returns, since a return to a supplier brings money back rather than taking a sale away. The Returns page shows `Return.NetRefund`, which is the refund less any restocking fee.

Sales and purchases are returned the same way, from the Record Return form on their row (`TransactionReturns`). The user picks how many of each line came back, every unit left by default and never more than is left (`TransactionReturns.Line.Left`): the line's quantity less what earlier returns took and what was marked lost or damaged. A larger number shows "Only 3 left to return." under it and the return can't be recorded. The user also picks whether the shipping and the fee are refunded too, which they are not by default since a shop usually keeps them. Each return item keeps the line it came from (`ReturnItem.LineIndex`), so a later return offers only what is left. The row shows **Partial Return** while anything is left to return and **Returned** once everything has come back. A return not made from the form, such as one recorded before returns could be partial or a refund imported from Stripe or the Argo Books API, has no lines, and counts as the whole transaction (`TransactionReturns.IsByLine`).

The refund is the chosen lines' share of the items, less the same share of the discount, plus the same share of the tax, plus the shipping and fee when chosen (`TransactionReturns.AmountsFor`):

```
share  = Σ chosen li.Subtotal × (returned / li.Quantity)  ÷  Σ every li.Subtotal
refund = items returned − discount × share + tax × share + shipping? + fee?
```

On a record whose prices hold the tax, the items, discount, shipping and fee each count only their part before tax, `× (Total − TaxAmount) / Total`, since the tax comes back on its own line: returning all of a 226.00 sale at HST 13% with tax included refunds 200.00 and 26.00 tax.

Each part is rounded to the cent. Returning everything with the shipping and fee refunds the transaction's whole total. The tax part is stored on the return (`Return.RefundTax`). A restocking fee comes off the refund and is never more than it. Recording a return also records the refund, dated on the return:

- **A returned sale** comes off what the customer still owes first, the way accounting software applies a credit note, and only the rest is paid back. What is owed is the invoice's total less what was paid and credited, or, for a sale with no invoice, its total less earlier credit notes until it is marked paid and nothing after. The part owed becomes a credit note (§8) and the rest a refund payment, at most what the customer has paid toward the sale and not had back: the invoice's net paid, or for a sale with no invoice that was collected, its total less what its earlier returns credited and refunded. So a \$100 invoice with \$60 paid gets a \$30 return as a credit note, leaving \$10 owed, and a \$50 return as a \$40 credit note and a \$10 refund. Each gives back the return's tax in its share of the return's refund (`RefundTaxAmount`). That tax comes off tax collected and the rest off revenue. Both are linked to the sale's invoice when there is one, so its balance and status follow. A cash refund on an invoice paid online is left to the payment provider, and arrives with the payment sync. The form says which of these applies before it is saved. An unpaid sale with no invoice that has a return can't be edited, so its row has a Mark as paid button.
- **A returned purchase** records a supplier credit (§9) for `NetRefund`, carrying copies of only the returned lines at the returned quantity, so it comes off the same categories. The credit follows its purchase's bill (`ReturnRefunds.FollowBill`): on a bill not paid yet it is owed too, so it comes off what is owed straight away, and it counts as paid, and comes off expenses and cash, on the later of the day the bill is paid and the day of the return. On a purchase paid on the day it is paid on the return date. The credit is not a row on the Expenses page: like a sale's refund on the Revenue page, it shows as its purchase being returned. A purchase recorded as an asset (§16) can't be returned, because the asset would stay on the books and keep depreciating; it leaves through the asset's sale or disposal on the Assets page. For the same reason a purchase with a return can't be made an asset.

When the products track stock, the form offers to move them, ticked by default (Cost of goods sold, §14). A sale or purchase with a return can't be edited, since the return points at its lines and amounts. What is left of it can still be marked lost or damaged, and what is left after a loss can still be returned. Undoing a return, from its row or the Returns page, removes its refund and puts back any stock it moved. The row's undo takes back the latest return of that transaction. Deleting a sale or purchase takes its returns out with it, and undoing the delete puts them back.

A loss is marked the same way, from the Mark as Lost / Damaged form on the row: the user picks how many of each line were lost or damaged, every unit left by default and never more than is left (`Line.Left`), so 1 of 5 chairs can be lost and the other 4 still returned. Each line chosen becomes a record of its own (`TransactionLosses.Record`) with the line's product, the quantity, the line it came from (`LostDamaged.LineIndex`) and its value, that share of the line before tax and without the shipping and fees (`ReturnLossAmounts.LostValue`): 1 of 5 chairs bought at 50.00 each plus 13% HST is worth 50.00. A loss with no line, such as one imported from a spreadsheet or marked before a loss could be part of a line, counts as all of the sale or purchase. The row shows **Lost / Damaged** once anything of it is lost. Its Undo Lost / Damaged takes back every loss of that row, and the Lost / Damaged page takes them back one at a time. Deleting the sale or purchase takes its losses with it.

The form's reasons are recorded as Damaged (damaged in transit, damaged during storage, defective product), Lost (lost in warehouse), Stolen, Expired or Other (`LostDamagedReason`).

A loss on a sale changes no tax: the sale's tax is still owed unless the sale is returned or refunded, which the return records. A loss on a purchase keeps the tax claimed back on it in most countries, as GST/HST input tax credits and EU VAT on goods later lost, stolen or destroyed are kept. Where the agency takes that claim back, its rules file says so (`TaxAgencyRule.LossReversal`), with the reasons it applies to and the day it starts, and the loss stores the tax it reverses when it is recorded (`LostDamaged.ReversedTax`): the purchase's parts owed to that agency, in the share of the purchase's tax that the lost units carry, as a return of them would give back. An Indian purchase of 5 chairs at 1,000.00 and 2 desks at 500.00, with 9% CGST and 9% SGST, claims 540.00 of each; losing 2 chairs reverses 180.00 of each, 360.00 in all, which the return for the period the loss was found in owes back (§17). The countries and reasons are:

| Country | Reasons that reverse the claim | From | Law |
|---|---|---|---|
| India | all | 1 July 2017 | CGST Act s.17(5)(h) |
| China | Lost, Stolen, Expired (theft, loss and spoiling through poor management; not damage or natural disasters) | 1 January 2026 | VAT Law art. 22(3), Implementing Regulations art. 19 |
| Turkey | all | 1 January 1985 | KDV Law 3065 art. 30(c) |
| Peru | Lost, Other (not force majeure, crimes against the business, or proven shrinkage and spoilage) | 1 January 1999 | TUO Ley del IGV art. 22 |
| Colombia | all | 26 December 2012 | Estatuto Tributario art. 486 |
| Ukraine | all | 1 July 2015 | Tax Code art. 198.5 |
| Slovakia | Stolen | 1 January 2023 | Act 222/2004 §53(5) |
| Bulgaria | Lost, Stolen, Other (not force majeure, blameless accidents or expiry) | 1 January 2007 | ZDDS art. 79(3) and 80(2) |

Undoing a loss takes its reversal back with it, and redoing it puts the reversal back. A loss recorded before reversals existed reverses nothing.

A loss of bought goods that track stock takes them out of stock (Cost of goods sold, §14), and undoing it puts them back. A loss on a sale, or on a purchase that never moved stock, moves none. A loss records no expense of its own.

Neither record stores a USD amount or its own currency. The amount is in the currency of the sale or purchase it came from (`Return.OriginalTransactionId`, `LostDamaged.InventoryItemId`), or in the company's currency if there is none, and it is converted from that currency at the record's own date (`ReturnLossAmounts.CurrencyOf`, `DisplayCurrency.FromNative`). An amount already in the display currency is used as it is. If the rate is missing, the amount counts as 0 on a chart and shows Pending on a stat card or page total.

### Integration import previews

Before a Stripe or Argo Books API sync imports anything, it asks the user with totals of the sales, fees or expenses it is about to bring in (`IntegrationImportFlow`). Those rows aren't in the books yet, so they have no USD amount. Each total converts every amount from its own currency at its own date (`DisplayCurrency.TrySumFromNative`), the way Returns and Losses are converted, and shows Pending while a rate is missing. Amounts in different currencies are never added together as they stand.

### Bank matching

Bank Matching (`BankMatchingService`) only marks revenue, expenses, invoices, payments, sales tax filings (§17), owner money (§18) and loan entries (§19) as matched (`BankMatched`); it never changes an amount. It compares each row's amount in its own currency (`Total`, or the `Amount` of a payment, filing, owner money or loan entry) with the bank line, not a USD amount.

### Mobile app

The phone shows a snapshot the desktop builds (`SnapshotBuilder`), covering all time. Money In is worked out the same way as the dashboard's Total Revenue card: collected revenue less refunds (Rule 2, §8). Money Out is every paid expense, and Profit is Money In minus Money Out. The monthly chart under those cards is worked out the same way, one month at a time. Like a report, the snapshot picks one currency for everything (`DisplayCurrency.Resolve`, Rule 4) and converts each row at its own date. It sends the numbers together with that currency, and the phone writes them out with the currency's symbol. Each invoice row carries the status the desktop shows (`InvoiceTotalsService.DisplayStatus`, §6), as text the phone displays as it is.

---

## 11. Quick reference: where each number comes from

Use this table to check where a number on screen comes from. For a new chart or stat card, find the closest row and copy a screen that already follows it.

| Screen | Revenue field | Expense field | Paid sales only? | Refunds subtracted? |
|---|---|---|---|---|
| Total Revenue card (dashboard, Analytics and the Revenue page's Monthly Revenue card), Revenue Over Time, Revenue Growth (Analytics) | `EffectiveTotalUSD` | — | Yes | Yes, in full |
| Top Customers (the Analytics chart and the dashboard widget, both over the selected date range, `TopCustomers.Rank`) | `EffectiveTotalUSD` | — | Yes | Yes, in full, the refunds issued in the range. A customer left at or below 0 is not listed |
| Customer Total (the customers table in a report, over the report's date range, and the Total Purchases column of a customer export, over all time in USD, `TopCustomers.ByCustomer`) | `EffectiveTotalUSD` | — | Yes | Yes, in full, the refunds issued in the range |
| Total Expenses card (dashboard, Analytics and the Expenses page's Monthly Expenses card), Expenses Over Time | — | `EffectiveTotalUSD`, paid expenses only (§9) | n/a | n/a |
| Bills to Pay card (Expenses page) | — | `EffectiveTotalUSD` of unpaid bills and their unpaid supplier credits, leaving out bills returned in full | n/a | n/a |
| Net Profit card, Profit Margin (Analytics), Profit Over Time | `EffectiveSubtotalUSD`, plus fixed asset sale prices (§16) | `OperatingExpenseUSD` (`PurchaseTax.CostUSD` less tracked stock), plus cost of goods sold (§14) | Yes | Yes, the pre-tax part |
| Revenue vs Expenses | `EffectiveTotalUSD` | `EffectiveTotalUSD` | Yes (revenue) | Yes, in full (revenue) |
| Report Summary box total | The same as the Total Revenue card (Revenue reports), the Total Expenses card (Expenses reports) or the Net Profit card (all other reports) | | | |
| Tax charts and Analytics tax cards | `EffectiveTaxAmountUSD` | `EffectiveTaxAmountUSD`, but `PurchaseTax.ClaimableUSD` for net tax liability and tax owed over time | Yes (revenue) | Yes, the tax part (except the by-category, by-product and Effective Tax Rate figures) |
| Avg Shipping Cost (Analytics) | `EffectiveShippingCostUSD` | `EffectiveShippingCostUSD` | Yes (revenue) | n/a |
| Return / Loss Financial Impact | `Return.RefundAmount` (§10) | `LostDamaged.ValueLost` (§10) | n/a | n/a |
| Forecasts, backtests and accuracy checks (Insights) | `EffectiveTotalUSD` | `EffectiveTotalUSD` | Yes (revenue) | No |
| Geographic / Country charts | `EffectiveTotalUSD` | `EffectiveTotalUSD`, leaving out wages and remittances, which no supplier was paid | Yes (revenue) | No |
| Outstanding and Overdue Invoices cards | `BalanceUSD` | — | **No** (they show what's unpaid) | n/a |
| Revenue page list | `EffectiveTotalUSD` | — | **No** (it lists everything) | n/a |
| Income Statement / General Ledger | `EffectiveSubtotalUSD` | `PurchaseTax.CostUSD` (Income Statement: payroll from its pay runs instead, §10; without tracked stock, plus cost of goods sold, §14, and without the share that bought fixed assets, plus their depreciation, §16) | No (all revenue) | Yes, the pre-tax part |
| Sales by Product (Analytics tab) | `EffectiveTotalUSD`, shared out per line | — | Yes | No (§13) |
| Sales by Product (report) | `EffectiveTotalUSD`, shared out per line | — | No (all revenue) | No (§13) |

---

## 12. Implementation pointers

Helpers for adding things up, in `ArgoBooks.Core/Services/` unless the entry says otherwise:

- `RevenueAggregator.SumCollectedRevenueUSD(revenues, start, end)`: collected revenue, tax included, in USD.
- `RevenueAggregator.SumCollectedRevenuePreTaxUSD(revenues, start, end)`: collected revenue without tax, in USD (for profit, not for display).
- `ExpenseAggregator.SumExpensesUSD(expenses, start, end)`: paid expenses, tax included, in USD.
- `ExpenseAggregator.SumCashPaidDisplay(expenses, start, end, toDisplay)`: the cash paid out for expenses in the range, placing each bill on the day it was paid.
- `RefundAggregator.GroupRefundsByDayUSD(payments, start, end)`: refunds by day, for time-series charts.
- `OwnerMoneyTotals.Between(data, start, end, displayCode)`: the money the owner put in and took out in the range, both positive, in the display currency, and whether a rate is missing (§18).
- `ProfitCalculator.CalculateNetProfitUSD(data, start, end)` and `CalculateNetProfitByDayUSD`: the Rule 1 net profit, as a total and by day. Every screen that shows profit calls these rather than working it out again.
- `CostOfGoodsAggregator`: cost of goods sold on sales (`SumCostOfGoodsSoldUSD`, paid only or all), and expenses without the tracked stock they bought (`SumOperatingExpensesUSD`). `ProfitCalculator` uses both.
- `DatePresetNames.GetDateRange(preset)` (in `ArgoBooks.Core/Models/Reports/`): the dates every preset covers, and the only code that works them out (the dashboard, Analytics, Insights, report templates, and the Revenue and Expenses pages' monthly cards). This week, month, quarter and year run from their first day to the end of today, not to the end of the period, so a future-dated row isn't counted yet and the comparison below compares like with like. Last month, quarter and year cover the whole period. The preset names are `DatePresetNames`; the `DateRangePreset` enum names the same presets for code, and both custom spellings, "Custom Range" (dashboard and Analytics settings) and "Custom" (report templates), read as a custom range.
- `DashboardCalculations.FormatRevenue` and `FormatExpenses` (in `ArgoBooks/ViewModels/Dashboard/`): the Total Revenue and Total Expenses cards, on the dashboard and in Analytics, so the two agree for the same range. The Revenue and Expenses pages' monthly cards call them with This Month's dates, so they always match the dashboard set to This Month.
- `ComparisonPeriod.For(preset, start, end)`: the period every "vs previous period" figure compares against (the dashboard, Analytics, Insights trends, and the report Summary box's growth rate). This month, quarter or year so far is compared with the same days of the previous one, cut short if the previous one is shorter (This Month on Sep 11 compares with Aug 1 to Aug 11; This Year on Feb 29 compares with Jan 1 to Feb 28). Last month, quarter or year is compared with the whole period before it. Every other range is compared with the same number of days just before it.

---

## 13. Sales by product

The Analytics Products tab and the Report Builder's Sales by Product template both show **revenue and units sold** for each product, using `ProductSalesService`. They differ only in which revenue they count (below).

**Neither shows profit per product.** Cost of goods sold only exists for products that track inventory, and it reads low while stock from before it began is still selling (§14), so a per-product profit margin would be misleading.

### Revenue per product (tax included, USD)

A transaction's USD total isn't stored per line, so each line gets a share of it in proportion to the line's own subtotal. Tax is shared out the same way:

```
lineItemsTotal = Σ over LineItem of li.Subtotal          (in the transaction's own currency, before tax)
revenueUSD(li) = lineItemsTotal != 0
               ? li.Subtotal / lineItemsTotal × txn.EffectiveTotalUSD     (the last line with a subtotal takes what is left)
               : 0
```

Lines with no product are grouped under "Unknown". A transaction with no lines at all is left out, and one whose lines add up to 0 (every line discounted to nothing) counts its units but no revenue.

**One way to share out a transaction.** `LineAllocation` is the only code that splits a transaction's amount across its lines, for every screen that shows money per product, per category or per tax rate: Sales by Product, Insights' Top Performing Product, the revenue and expense by-category charts, the Income Statement and General Ledger, the tax by-category and by-product charts, the Tax Summary report and refunds by product. An amount is shared by each line's subtotal. Tax is shared by each line's own tax (`LineItem.TaxAmount`, its subtotal times its own rate) when any line carries one, so an untaxed line takes none of it, and otherwise by subtotal like any other amount, since the tax was worked out on the whole invoice (§4) (`LineAllocation.AllocateTax`). The shares are kept at full precision (Rule 3) and the last line with a weight takes whatever is left, so the lines always add up to the transaction's amount exactly and a free line always gets exactly 0. Only the number shown is rounded. A screen that shows the company's currency converts the transaction's amount once, at its own date (Rule 4), and then shares that out, so its lines add up to the same converted figure every other report shows for the transaction. What each screen shares out, and where a transaction goes when its lines can't take it (no lines, or lines that add up to 0), differs by screen:

| Screen | Amount shared out | When the lines can't take it |
|---|---|---|
| Sales by Product (both), Top Performing Product (Insights) | `EffectiveTotalUSD` | Left out, since it can't be put on any product |
| Revenue and expense by-category charts | `EffectiveTotalUSD` | "Uncategorized", kept apart from the "Other" slice that pie charts make of their smallest slices. Wage and remittance expenses have no product and go under "Payroll" instead |
| Income Statement categories, General Ledger | `EffectiveSubtotalUSD` for revenue, `PurchaseTax.CostUSD` for expenses | The transaction's own line ("Uncategorized" on the Income Statement, the Revenue or Expenses heading in the General Ledger), so the report still balances |
| Tax by category and tax by product charts | `EffectiveTaxAmountUSD`, as tax | "Uncategorized" by category, "No product" by product |
| Tax Summary report, by rate | `EffectiveTaxAmountUSD`, as tax, grouped by each line's own rate. A sale or purchase a Stripe or Argo Books API sync brought in has its rate worked out from cent amounts, such as 13.026% from \$0.65 on \$4.99, so it is grouped under the shortest rate (whole percent, then one, two or three decimals of a percent) that gives the same tax to the cent on its taxable amount, here 13%. When several rates at that length fit, as 13%, 14% and 15% all give \$0.07 on \$0.50, it goes under one that other lines in the report are listed under, and otherwise under the nearest. A rate finer than a thousandth of a percent, such as one a spreadsheet import works out from a row's tax and price, is grouped the same way. A rate the user entered is kept as it is. The taxable amount is before tax, so a sale whose price includes its tax, \$0.07 in \$0.57, is \$0.07 on \$0.50 (`Transaction.BeforeTax`). An expense counts only the tax claimed back (Rule 1); when that is less than its whole tax, it goes under the rate claimed, such as 5%. This is the summary for a company with no registrations or in a country Argo Books hasn't checked; otherwise it goes by agency (§10) | The transaction's own rate, which is also where its tax goes when no line carries a rate of its own |
| Refunds by product | Each invoice's refunds, in the display currency | Left out |

On the Income Statement, an expense that bought tracked stock shares out only what is left after the stock (§14) across its other lines. When those lines can't take it, as when every line bought stock and only shipping or fees are left, it goes under "Uncategorized" like any transaction whose lines can't.

Units sold is the sum of the lines' quantities. Average sale price is revenue ÷ units sold (0 when no units were sold), rounded to 2 decimals.

### Which revenue each one counts

- **Analytics Products tab** (`cashBasis: true`) counts paid sales only (`RevenueAggregator.IsCollected`). Its total can differ from the Total Revenue card in two ways: it is higher by any refunds, because it doesn't subtract them (below), and lower by any revenue that has no lines or whose lines add up to 0.
- **Report Builder template** (`cashBasis: false`) counts all revenue in the date range, paid or not, like the Income Statement.

Refunds are recorded against a whole invoice (§8), not against individual lines, so per-product revenue can't subtract them. Returns by Product and Losses by Product show returned and lost stock instead.

---

## 14. Cost of goods sold

Products with **Track Inventory** turned on are treated differently for profit: what their stock cost is subtracted when a sale uses it, not as an expense on the day it was bought. Products that don't track inventory aren't affected.

`InventoryStockService` is the only code that moves stock: for a purchase, a sale, editing or deleting either, a Stripe or Argo Books API import, a spreadsheet import changing the lines of a sale or purchase that moved stock (Locations, below), a transfer, or receiving a purchase order. It is also the only code that sets a sale line's cost of goods sold. `CostOfGoodsAggregator` is the only code that adds those figures up.

### Buying tracked stock

A purchase line for a tracked product adds its quantity to stock and is marked `LineItem.IsStockPurchase`. Its cost before tax counts as stock, not as an expense. That cost is the line's subtotal less its share of the purchase-wide discount, which is spread over all the purchase's lines by their subtotals:

```
lineCost(li)                 = max(0, li.Subtotal − expense.Discount × li.Subtotal / Σ over all lines of Subtotal)
                               × (expense.Total − expense.TaxAmount) / expense.Total, when the prices hold the tax
stockPurchaseUSD(expense)    = max(0, min( Σ over stock lines of lineCost(li) × (expense.EffectiveTotalUSD / expense.Total),
                                           expense.EffectiveSubtotalUSD ))
operatingExpenseUSD(expense) = expense.EffectiveTotalUSD − stockPurchaseUSD(expense)
```

A supplier credit is below zero throughout, so for one the same limits apply the other way round. Tax, shipping and fees on the purchase are still expenses. The stock record's `UnitCost` is set to the line's cost per unit before tax (`lineCost(li) / li.Quantity`), in USD, at the purchase's exchange rate. Helper: `CostOfGoodsAggregator.LineCost`. While that rate is missing, the cost is pending (see Stock value below). If the purchase is in the company's currency, the product's `CostPrice` is set to that cost per unit too, unless a later purchase of the product in the company's currency, at any location, set it.

Saving or editing a purchase marks it `Expense.StockCostAfterDiscount`, and only a marked purchase takes its discount off its stock. A purchase last saved before this rule keeps the rule its stock costs and past sales were worked out under: `lineCost(li) = li.Subtotal`, `CostPrice` is the line's unit price, and `stockPurchaseUSD(expense) = min(Σ over stock lines of li.Subtotal × (expense.EffectiveTotalUSD / expense.Total), expense.EffectiveTotalUSD)`. A supplier credit follows the purchase it returns.

A purchase recorded with **Record Bill** on the Purchase Orders page is the supplier's bill for that order (`Expense.PurchaseOrderId`). Its lines are stock purchases like any other and set the stock's cost, but a line for a product on the order adds no stock: that product's stock comes only from receiving the order, so entering, editing or deleting the bill moves none of it, whether the bill is entered before or after the goods arrive. A line for a product not on the order adds stock like any purchase. Deleting a purchase order takes back the stock its receipts added, and undoing the delete puts it back; an order with a bill can't be deleted until the bill is.

### Selling tracked stock

A sale line for a tracked product takes its quantity out of stock and saves its cost on the line, in USD:

```
openingUsed(li)   = min(item.OpeningUnits, li.Quantity)
li.CostOfGoodsUSD = (li.Quantity − openingUsed(li)) × item.UnitCost
```

That cost is saved and not recalculated later. Editing a sale keeps the unit cost its lines were saved with, for each product and location. Only a product or location added by the edit, one whose earlier lines were all opening stock, or one whose earlier lines were still waiting for their cost (below), uses the current `UnitCost`. A sale still waiting for its exchange rate has no cost, just as it has no revenue yet.

**A sale made while its stock's cost is pending.** When the stock record's cost is still waiting for its rate (Stock value, below), the line is marked `LineItem.IsCostOfGoodsPending` and its `CostOfGoodsUSD` is 0 for now, as any amount waiting for its rate counts as 0 (§3). It is not left at 0: when the stock record's cost converts, every line waiting on that record (same product and location) gets `(li.Quantity − li.OpeningUnitsUsed) × the converted unit cost`, and from then on it is fixed like any other. This happens even if a later purchase with a known rate has already given the record a new cost, so the sale keeps the cost the stock had when it sold. A record holds one pending cost at a time: if another purchase waiting for its rate comes first, its cost replaces the earlier one, and the waiting sales take that.

Undoing a change puts the stock record's cost back as it was before the change. If that cost was waiting for its rate and has converted since, it comes back converted rather than waiting again. A sale the undo puts back, such as one deleted or edited while its lines were waiting, was out of the books when the cost converted, so its waiting lines get that converted cost as the undo puts the stock back (`InventoryStockService.Revert`). This happens even when a later purchase has since given the stock a new cost.

### Profit

Net profit is the Rule 1 formula. The dashboard counts only paid sales, for both revenue and cost of goods sold (Rule 2). The Income Statement counts every sale in the date range, shows **Cost of Goods Sold** and **Gross Profit** under revenue whenever that cost isn't zero, and leaves tracked stock out of its expense categories. The Expenses card, the Expenses page and cash flow still count every purchase in full, because that money really was spent.

**Profit while a sale waits for its stock's cost.** A sale waiting for its stock's cost counts that cost as 0, so a figure that subtracts cost of goods sold would read high. While any sale it counts is waiting (`CostOfGoodsAggregator.IsCostOfGoodsPending`), such a figure follows the all-or-nothing Pending rule of Rule 4 and shows Pending until the cost converts. That covers the dashboard's Net Profit card, the Analytics Net Profit and Profit Margin cards (`CurrencyService.FormatNetProfitOrPending`), and the report Summary box's net profit. The cards' change against the previous period is left blank, and the Summary box's net profit growth rate reads Pending, while a sale in either period is waiting (`CostOfGoodsAggregator.IsProfitChangePending`), since a period that reads high makes the change wrong either way. On the Income Statement the Cost of Goods Sold, Gross Profit and Net Income lines read Pending, while its revenue and expense lines still show their amounts. Profit Over Time is a chart and can't show Pending, so it plots the cost as 0.

### Returned stock

A return can move the stock of tracked products (`InventoryStockService.ApplyReturn`). Goods a customer returns go back into stock, and goods sent back to a supplier come out of it. Each move is a stock adjustment marked automatic, with the return's id as its reference, so undoing the return finds and reverses it (`InventoryStockService.RemoveMoves`). A return moves no stock for a sale or purchase that never moved any, such as a sale made from an invoice or an imported or scanned purchase (`InventoryStockService.MovedNoStock`), and the return form doesn't offer it.

Bought goods marked lost or damaged (§10) come out of stock the same way, under the loss's id (`InventoryStockService.ApplyLoss`), and undoing the loss puts them back. Their adjustment is dated the day the loss was found, so stock value up to that day still counts them: 5 chairs bought at 1,000.00 are worth 5,000.00 until 2 are found lost, and 3,000.00 from then on. A loss marked before losses moved stock stays as it was, and undoing it moves nothing.

When a customer's goods go back into stock they were not sold after all, so what they cost comes off cost of goods sold on the return date:

```
Return.CostOfGoodsReturnedUSD = Σ restocked lines of li.CostOfGoodsUSD × (returned / li.Quantity)
```

`CostOfGoodsAggregator.ReturnedCostUSD` adds these up for returns in the date range. The dashboard and Profit Over Time take off only the returns of paid sales, as they count only paid sales' cost of goods sold to begin with. The Income Statement takes off every one. Goods that come back but are not put back in stock, such as broken ones, leave cost of goods sold as it was.

### Stock on hand when this began (opening units)

Stock that was already on hand when cost of goods sold was introduced had already been counted as an expense when it was bought, so it must not reduce profit a second time when it sells. The first time a company opens in a version with cost of goods sold, `CompanyManager.StartCostOfGoodsIfNeeded` records each stock record's units on hand as `InventoryItem.OpeningUnits`. Sales use these opening units first, at no cost (`LineItem.OpeningUnitsUsed`), and editing or deleting a sale gives them back. A transfer moves opening units in proportion to the stock it moves. A purchase or sale saved before cost of goods sold was introduced keeps the old treatment when it is edited: it moves stock, stays a full expense (or has no cost), and uses no opening units.

### Stock value

A stock record's `UnitCost` is always in USD. A product's `CostPrice` is in the company's currency. They are set as follows:

- A purchase of tracked stock sets `UnitCost` from the purchase line (above). Deleting the latest purchase of a stock record, removing its line for that record, or moving it to a date before another purchase of it, sets `UnitCost` back from the latest purchase still buying it (`InventoryStockService.RestorePreviousPurchaseCost`). A product has one cost price for all its locations, so it goes back to the product's latest purchase in the company's currency at any location. Deleting an earlier purchase leaves the cost the later one set. A supplier credit copies its purchase's stock lines but buys nothing, so it never counts as a later or earlier purchase here.
- A new stock record starts at the product's `CostPrice` converted to USD at one day's rate (`InventoryStockService.StartAtCostPrice`). The day is the date of the sale or purchase that created the record, the order date for a purchase order being received, and today for a record added on the Stock Levels page. When receiving a purchase order creates the record, its cost comes from the order line instead, converted at the order's own rate. Receiving into an existing record doesn't change its cost. A transfer gives the new record the cost of the stock it came from, pending if that cost is pending.
- A transfer into a location that already stocks the product sets that record's `UnitCost` to the average of the two costs, weighted by the units that carry a cost (opening units are left out, since they sell at no cost):

  ```
  costed(item)      = item.InStock − item.OpeningUnits
  movedCosted       = quantity − openingUnitsMoved
  destination.UnitCost = (costed(destination) × destination.UnitCost + movedCosted × source.UnitCost)
                         / (costed(destination) + movedCosted)
  ```

  If the destination has no costed units (none, or below zero), it takes the source's cost. While either cost is pending, the destination keeps its own. Undoing the transfer puts the destination's cost back.
- **A missing rate leaves the cost pending**, following Rule 4. The record is marked `InventoryItem.IsPendingConversion`, its `UnitCost` is 0 for now, and the cost in its own currency waits in the conversion queue (`PendingConversionService`, type `InventoryItem`) with the date whose rate it needs. When that rate can be fetched, the queue converts it into `UnitCost` and fills in the sales that were waiting on it (above). A purchase with a known rate that sets the cost first ends the wait for the record, but the queued cost still converts for those sales.
- The spreadsheet Inventory sheet's Unit Cost column is the stored USD value, both on export and on import. Both imports, the column one and the AI one, update a stock record through `InventoryStockService.ImportStockRecord`, which changes only the fields the sheet gives. A pending cost is exported as 0, so a Unit Cost of 0 leaves a pending cost waiting, and a different, non-zero Unit Cost replaces it. Sales already waiting on the queued cost still take that one.
- Sales waiting on a record's pending cost find the record by its product and location. An import therefore leaves the product and location of a record with such sales as they are, and changes its other fields.

Stock value is `InStock × UnitCost`, added up in USD and converted to the display currency once, at the date the stock is valued at:

- **On screens** (the dashboard's Inventory Value card and the Locations page), stock is valued as it stands now, at today's rate (`CurrencyService.FormatStockValue`). It shows Pending while today's rate is missing, or while a record holding stock has a pending cost.
- **In reports** (the Balance Sheet and the Report Builder's inventory table), at the report's end date, the date `DisplayCurrency.ReportDates` makes sure has a rate. A record with a pending cost counts at 0 there.

Cost of goods sold uses `UnitCost` directly, since it is already in USD.

### Locations

Each line takes stock from, or adds it to, the stock record at its location (`LineItem.LocationId`). If the line has no location, or the product has no stock record there, the product's first stock record is used. If the product has no stock record at all, a new one is created at the line's location, or at the company's first location. Editing or deleting a transaction gives back exactly what its own stock adjustments show it moved, to the same records. So a transaction saved before its product tracked stock, or brought in by an import or a receipt scan, has nothing to give back, and editing it leaves stock and the stock's cost alone, as the spreadsheet import does. A line for a tracked product added to a record that had none moves stock like a new sale or purchase.

**A spreadsheet import updating a sale or purchase.** The import moves no stock for the records it brings in, even when a stock adjustment already names a new record's id (a company restored from an export, or an id used again). When it changes the lines of an existing one (§5), a line whose product and quantity stay the same, and for a purchase its unit price too, keeps the stock it took and its cost of goods sold as saved. Otherwise, a record that moved stock or whose lines say what stock they took is applied to stock again exactly as editing it in the app is (`InventoryStockService.ApplyEdit`), so its cost of goods sold is worked out afresh rather than lost, and a record that never moved stock stays out of it. A purchase that bought tracked stock is applied again the same way when the row changes its date or currency, even if its lines stay the same or it has several, because its stock's unit cost is converted at the purchase's own date and currency, and editing either in the app costs the stock again too.

### Not covered

- **Returns** only record the return (§10). They don't put stock back or reverse the sale's cost of goods sold.
- **Receipt scans and revenue created from invoices** don't move stock.
- **Losses** (§10) take bought stock out, but don't write off what it cost as an expense.

---

## 15. Rentals

`RentalBookings` does the rental math. A rental has one or more lines, each with an item, a quantity, a rate type (daily, weekly or monthly) and a deposit per unit. A rental saved by the old Rent Out action has no lines; its single item and total deposit are stored on the rental itself, and `RentalRecord.EffectiveLineItems()` turns them into a line.

### Charges

```
days            = max(1, returnDate.Date − startDate.Date)
line (Daily)    = rate × days × quantity
line (Weekly)   = rate × ceil(days / 7) × quantity
line (Monthly)  = rate × ceil(days / 30) × quantity
TotalCost       = Σ lines + ExtraCharges
```

Days are counted by date, not time, so out Monday and back Wednesday is two days, and every rental is at least one day. Estimates are worked out to the due date. An invoice made from a rental has one line per item, charged up to the return date (or the due date if the rental is still out), plus a line for any extra charges. A rental that comes back with more to charge than its invoices bill, such as late days or extra charges, can be invoiced again for only the difference (`RentalBookings.Unbilled`): its charges, plus the kept deposit when no invoice billed the deposit, less the rental's lines on its invoices.

### Deposits and extra charges

The rental's `SecurityDeposit` is the per-unit deposit × quantity, added up over its lines. At return, any part of it can be refunded (`DepositRefunded`) and the rest is kept. A kept deposit becomes revenue on the return date:

- On a rental with an invoice, it becomes its own revenue row (`Revenue.IsKeptDeposit`), linked to the invoice and converted at the invoice's rate (Rule 4).
- On a rental without an invoice, it is added to the revenue recorded when the rental is marked paid (below).

An invoice made after the rental is back bills no deposit, since the deposit is already settled. The part kept is a line on it like any other charge, so it becomes revenue with the invoice.

If the invoice was paid online, the refunded deposit goes back through the payment provider, and the Balance Sheet stops counting it as held once that refund syncs. Otherwise the return records it straight away, dated on the return (`SecurityDeposits.RecordGivenBack`): the part the customer still owed comes off the invoice as a credit note, and the rest is a refund payment, at most what was paid. Both are all deposit, so neither comes off revenue. Extra charges, such as a late fee or damage, are billed on top of the rental and don't come out of the deposit.

### Paid without an invoice

Marking a rental paid when it has no invoice records a revenue row for `TotalCost` plus any kept deposit, in the company's currency and converted at its own date (Rule 4). It is dated on the return date if marked paid at return, otherwise on the day it was marked paid. `RentalRecord.RevenueId` links the two, so marking the rental unpaid, or deleting it, removes that revenue. A rental with an invoice is counted through its invoice instead, and a rental already marked paid can't be invoiced, so its money is never counted twice.

### Stock and reservations

A rental that starts after today is **Reserved** and doesn't touch stock. Checking it out makes it Active and takes its units out of stock; returning it puts them back. Before a rental is saved or checked out, each item must have enough units free on every day the rental covers:

```
owned  = InStock + units out on active and overdue rentals
booked = the most units other rentals need on any one day of this rental's dates
free   = owned − booked
```

A reservation needs its units from its start date to its due date. A rental that is out needs them for its dates and, once it's late, every day up to today. A rental that takes stock now also can't take more than is in stock, plus what it already has out when it is being edited.

---

## 16. Fixed assets

A fixed asset is something the business keeps for years: land, a building, a vehicle, equipment, furniture, computers. `AssetDepreciation` does the math, and every amount on an asset is in its own `Currency`.

### Cost

- **Bought with an expense** (`FixedAsset.ExpenseId`): what the expense cost the business, `PurchaseTax.Cost` (its total less the tax claimed back, Rule 1), so shipping, fees and any tax not claimed back are part of the cost, in the expense's currency. Under the Quick Method the GST/HST on a purchase that buys a fixed asset is still claimed, so it isn't part of the asset's cost: equipment bought for 2,000.00 + 260.00 HST costs 2,000.00, while an ordinary purchase of 500.00 + 65.00 costs 565.00 (Rule 1). A cost already saved stays as it is when the company's country or province changes. When the expense changes, an asset that took all of it follows its new amount and one given a smaller cost keeps its own (`ExpenseAssetLink`). Both move to the expense's new currency, and one given a smaller cost keeps its amount in it, since a new currency usually corrects a wrong label. Deleting the expense deletes the assets it bought, and undoing the delete puts them back.
- **Owned before the books started:** it can carry `PriorDepreciation`, the depreciation claimed in earlier books up to `TrackedFrom` (1 January of the year it was added). These books depreciate it from that date.

### Depreciation

Land is never depreciated. Everything else is depreciated a month at a time, booked on each month's last day, from the month it was bought (or `TrackedFrom`) until it reaches its end value or leaves the books:

```
straight line      month = (Cost − EndValue) / (UsefulLifeYears × 12)
declining balance  month = value at the start of its 12-month year × RatePercent / 100 / 12
```

Each month is the running total rounded to the cent less what is already booked, so a year adds up to its exact amount. The last month is cut short so the value never goes below `EndValue`, and declining balance stops once a month rounds to nothing. A month the asset is sold or disposed of in is not depreciated.

### CRA's method, for Canadian companies

An asset with a CRA class (`CcaClass`) and declining balance is depreciated as CRA's Capital Cost Allowance is claimed, by calendar year rather than by month:

```
first year  = Cost × RatePercent / 100 × FirstYearFactor
later years = value left at the start of the year × RatePercent / 100
```

`FirstYearFactor` is 0.5 under the half-year rule and 1.5 under the Accelerated Investment Incentive, taken from the rate file for the purchase date and stored on the asset when it is saved. Each year's amount is spread over the months the asset was held in it, so a report for part of a year counts part of it. The year it is sold or disposed of has none, except a class 10.1 car owned since the year began, which takes half the year's amount, spread over the months up to the day it left (Income Tax Regulation 1100(2.5)). One carried over from earlier books (`TrackedFrom`) is past its first year. Where the rates come from, and what this leaves out, is in [AssetRateUpdates.md](AssetRateUpdates.md).

### Book value

Both methods give a value on any date the same way:

```
accumulated(date) = PriorDepreciation + Σ months booked on or before date
book value(date)  = Cost − accumulated(date)
gain on disposal  = sale price (0 when scrapped) − book value when it left
```

### In the reports

Each asset amount is converted at the asset's purchase date (Rule 4), and a sale price at the sale date. A missing rate shows Pending.

- **Income Statement:** the share of an expense that bought an asset (`AssetDepreciation.CapitalizedShare`: the assets' cost over what the expense cost the business, `PurchaseTax.Cost`, at most 1) comes out of its categories. A **Depreciation** line adds the months booked in the range, and a **Gain** or **Loss on Sale of Assets** line adds disposals in the range.
- **Balance Sheet:** **Fixed Assets** lists the cost of assets held at the end date and the depreciation booked on them so far. A sale price is cash on the sale date. The sale isn't also recorded as revenue.
- **Cash Flow Statement:** the asset share of an expense moves from operating to **Investing Activities**, with sale prices.
- **Asset Register:** each asset held at the end date with its cost, the depreciation in the range, the total so far and its book value, then the ones that left the books in the range.

The dashboard, Analytics and Insights count money as it moves (Rule 2), so they count an asset's purchase as an expense on the day it was paid, like any other expense. Net Profit, Profit Margin and Profit Over Time add its sale price, converted at the sale date, on the day it was sold (`ProfitCalculator.AssetSalesByDayUSD`). The sale price isn't revenue, so the revenue cards leave it out, and Insights' forecasts leave it out because a sale happens once.

## 17. Sales tax filing

The Sales Tax page lists, for each registration (`TaxRegistration`, one per agency the business files with, such as CRA and BC's Ministry of Finance for a BC business), the periods it files for at its own frequency (monthly, every two months, quarterly, every four months, half-yearly or yearly), and the returns filed for them (`SalesTaxFiling`). The periods start at the first sale or purchase, no further back than two years (`SalesTaxPeriods.Rows`). The page shows one group per registration, home registrations first, each headed by the agency, its filing method, frequency and currency, so a BC business sees a Canada Revenue Agency group and a British Columbia Ministry of Finance group. A One Stop Shop registration is a group of its own, also after the business moves country. Each period shows, in the registration's currency, the tax collected, refunded, claimable and owed under the reverse charge, the claimed tax repaid on lost goods (§10), and what it owes; when there is more than one line to show, a line per tax part follows, with the simplified scheme's figure and the tax on records without a tax code as lines of their own. A company with no registrations yet files as one company-wide return at the frequency it chose (`CompanyInfo.SalesTaxFrequency`, `SalesTaxPeriods.CompanyWide`), counting every record's tax as below in the display currency, and the page shows it with no heading.

### What a period owes

Each registration's period owes what its filing method sets (Rule 1, `SalesTaxReturns.For`):

```
regular method:     owed = Σ its parts (collected + reverse charge − refunded − claimed back + reversed)
simplified scheme:  owed = scheme amount − scheme credit + reverse charge − claimed back + reversed
                           (capital purchases from the method's minimum up, and reverse charges where the method claims them)
```

`reversed` is the claim taken back on bought goods later lost, where the agency takes it back (§10). Each loss counts the parts it stored that the period's method claims (`PurchaseTaxRule.Claims`), in the period the loss was found in, converted at the purchase's date as its claim was. On cash basis it waits until the purchase is paid, since the claim does too, and counts on the later of the two days. The Indian loss of 2 chairs above, found in the second quarter of a purchase paid in the first, leaves the first quarter claiming 1,080.00 and adds 360.00 to the second.

A levy on turnover, such as Sri Lanka's SSCL, is a filing method of its own registration: its rate on every sale made in the country before tax, less refunds, whatever the sale's tax code, counted on each sale's and refund's date. A services business's 1,000,000.00 quarter owes 25,000.00 SSCL beside its VAT.

An agency can charge surcharges on what a period owes (`SalesTaxReturns.Surcharges`), which the period's owed figure includes and the page shows as lines of their own. China charges city construction tax (7% in a city, 5% in a county seat or town, 1% elsewhere, chosen on the registration) and education surcharges of 3% and 2% on the VAT owed, half of each for small-scale taxpayers and sole proprietors to the end of 2027. A city business owing 1,300.00 VAT owes 91.00, 39.00 and 26.00 more, 1,456.00 in all. A period owing nothing owes no surcharge.

The parts counted are those owed to the registration's agency, in the currency it files in: the agency's own, or the company's when the agency also takes tax in it (`paidInCurrencies`), as Zimbabwe takes US dollars from a business that trades in them. The company-wide return of a company with no registrations owes

```
owed = Σ tax collected on sales dated in the period (EffectiveTaxAmountUSD)
     − tax handed back on refunds dated in the period (§8)
     − tax on purchases dated in the period that can be claimed back (PurchaseTax.ClaimableUSD)
```

which is the Tax Summary report's net for the same dates (`SalesTaxPeriods.For`), each amount converted at its own date (Rule 4). Either way each part is rounded to the cent as a return reports it.

A payment on account the agency takes during the year, such as Italy's 27 December acconto or Germany's special prepayment, is taken off what the tax year's last period owes, in the amount the owner enters on the registration for that year (`TaxRegistration.Advances`; Germany's only with the one-month extension). Interest the agency adds at the registration's frequency, such as 1% on Italy's quarterly payments, is then added to a period that owes something (`TaxAgencyRule.Interest`). An Italian quarter with 220.00 of IVA owes 222.20; a fourth quarter of 220.00 with a 100.00 acconto owes 121.20.

A part owed to an agency none of the company's registrations files, such as a Shopify order taxed for California by a business registered only in Texas, or a sale of a state whose registration was removed, is on no registration's return. It is still never dropped: the tax collected less refunded on such parts, counted on each sale's and refund's own date, is its own line in the Balance Sheet and the Tax Summary, and is shown against its place in the list of places the business isn't registered in (`SalesTaxReturns.Unregistered`).

On the Sales Tax page a period's lines add up to what it owes, before and after it is filed. Under a simplified scheme each part's line owes its reverse charge less what it claims back, and one more line owes what the scheme sets the sales to owe less its credit. Tax on records without parts has a line of its own. The Owed now and This period so far cards show Pending while a period they count is waiting for its rate, or its currency can't be converted to the display currency yet.

A record that carries tax but no tax parts yet, such as one in a company whose saved records haven't been given tax codes, still counts, with one registration: for a code of the home country's rules file, such as an export or a service outside the scope, the first in the home country wherever the customer is; for any other code the first in the record's place's country (the business's own country when it has no place); or else the first home registration (`SalesTaxReturns.WithoutPartsTaker`, `SalesTaxReturns.TaxWithoutParts`). Its tax converts from its US dollar amount at its own date. On cash basis it counts as a record with parts does: a sale once it is paid, a purchase on the day it is paid (`Expense.CashDate`), and only a refund that paid money back. Its purchase tax is claimed as Rule 1 claims it (`PurchaseTax.Claimable`), so none is claimed on a purchase made in a country the business has no registration in, or under a simplified scheme outside the purchases the scheme claims. A BC sale with 13.00 of tax and no parts adds 13.00 to the Canada Revenue Agency's quarter, so that quarter owes 18.00 with the 5.00 GST above. The page, a new return, the Sales Tax Liability report and the Balance Sheet all count it this way. While something the period counts is waiting for its exchange rate, what it owes shows Pending and it can't be filed: for a registration that is whatever its own return waits for (`SalesTaxReturns.For(...).Pending`) and any record without parts it takes that carries tax (`WithoutPartsAmounts.Pending`), so on cash basis it follows the payment dates, and for the company-wide return any sale, purchase or refund dated in the period (`SalesTaxPeriods.IsWaitingForRate`). Below zero, the government owes the business a refund.

**Cash basis.** A registration whose filing method allows it can count tax when money changes hands rather than when it is invoiced (`TaxRegistration.CashBasis`; it is ignored under a method whose rules file doesn't allow it). A method the law allows only on cash basis (`cashBasisOnly`), such as Mexico's, counts every registration on it that way, including one saved before, and the registration window keeps the box ticked (`SalesTaxReturns.UsesCashBasis`). An invoice's parts then count on each payment's date, in proportion to what has been paid toward the invoice's total less its security deposit. The deposit still held is paid first, so it carries no tax: with a 300.00 deposit on 1,000.00 + 200.00 VAT, paying 300.00 in one quarter collects nothing and paying the other 1,200.00 in the next collects 200.00. The payments are taken in date order, and each one counts the parts paid so far less those already counted (each split with `TaxPartMath.ScaleTo`), so once the invoice is paid its payments' parts add up exactly to the invoice's parts. A processing fee the customer paid on top isn't part of the payment. A refund that pays money back lowers what has been paid, less any deposit and any processing fee it gave back (a payment's fee is taken as returned after the rest of that payment), so an invoice paid again after a full refund collects its tax again. A deposit given back by a credit note, because it was still owed, stops being held: with 1,200.00 paid on that invoice and the 300.00 deposit then released, the payment's quarter collects 150.00 and the credit note's quarter the other 50.00. A payment or refund still waiting for its exchange rate makes its own period and every later period of that invoice Pending, since the later figures rest on it. The invoice's linked revenue isn't counted as well. A sale with no invoice counts on its own date once it is collected (§7), and an uncollected one counts in no period. So does the sale of an invoice that nothing was ever paid toward, such as one imported already marked paid: with no payments to follow, its linked revenue counts on its own date once it is collected. A refund comes off on its date as on the invoice basis, but a credit note or write-off doesn't, since no money moves and the unpaid tax it takes off was never counted. A purchase counts on the day it was paid: a bill on its `PaidDate`, another purchase on its own date, and an unpaid bill in no period. Its amounts still convert at the purchase's own date, as its USD amount was. A part owed to an agency the business isn't registered with is still never claimed. With 1,000.00 + 200.00 VAT invoiced in January and paid 600.00 in February and 600.00 in April, each quarter collects 100.00. A 0% part of a sale carries no tax, but it counts in a simplified scheme's base in proportion to each payment, so a 1,000.00 zero-rated invoice paid 400.00 in one quarter and 600.00 in the next adds 400.00 and 600.00 to those quarters' flat rate bases. A refund takes its share of the sale off that base. On cash basis, a refund that pays money back on an invoice takes off the drop it makes in what has been paid toward the invoice, worked out as for the tax above, so the deposit, a returned processing fee and paying again after a refund are allowed for: an invoice paid, refunded, paid again and refunded again counts its base twice and takes it off twice. Otherwise the share is the refund's amount less any deposit and any processing fee it gives back, over the sale's total less its deposit, in the sale's currency (through USD only when the refund is in another currency), and a sale's refunds never take off more than all of it. While a rate that share needs is missing, the refund's return shows Pending.

### Tax in the seller's currency

An invoice in another currency prints its tax in the currency of the seller's home agency too, where that agency's rules file asks for it (`homeCurrencyTax`), at the rate of the day its law names, counted from the tax point (`InvoiceParticulars.HomeCurrencyRateFor`). A return counts that invoice's tax at the same rate (`SalesTaxReturns.PrintedRate`).

Where the law names a central bank, the rate is that bank's last publication on or before that day, read from the bank's own feed (`CentralBankRateService.FeedFor`), and the invoice names the bank and the day, with the table number where the bank numbers its tables:

- Poland: NBP average rate, table A, or table B for a currency table A doesn't list, of the last working day before the tax point.
- Czechia: the CNB fixing valid on the tax point. Hungary: the MNB official rate on the tax point.
- Slovakia (the day before the tax point), Croatia, Lithuania, Romania and Sweden: the ECB reference rate, crossed through the euro when neither currency is the euro. Romania's law allows it beside the BNR's rate.
- United Arab Emirates and Saudi Arabia: the central bank's fixed rate to the US dollar, 3.6725 dirhams and 3.75 riyals. Other currencies there use the app's own rate.

A Polish invoice of Monday 21 December 2026 with 23.00 EUR of VAT prints "NBP rate on December 18, 2026 (246/A/NBP/2026): 1 EUR = 4.4612 PLN" and 102.61 PLN. A rate the bank has published is kept for good (`central_bank_rates.json` beside the exchange rates). Opening a company fetches the bank rates its invoices need, so its returns count each invoice at the bank's rate on a computer that has never shown that invoice. The ECB's rates are kept as it quotes them, units per euro, so EUR to RON at 4.2850 converts 1.00 EUR to exactly 4.285 and rounds to 4.29. One asked for on a day the bank hasn't published yet is asked for again ten minutes later, as is a bank that couldn't be reached. Until the bank's rate is here, or when the bank has none for the currency, the invoice uses the app's own rate for the day (Rule 4) and prints "Exchange rate on" with no bank named. The United Kingdom names no bank, so its invoices always use the app's own rate.

### Due dates

A registration's return is due by the rule its agency's rules file gives for its frequency (`SalesTaxDueDates.For`): the last day of the month a set number of months after the period's last month, plus a number of days if the rule gives one; a set day of that month; or a number of days after the period ends. An exception can move the due month and day for periods ending in one month of the year, for every business or only some business types (CRA gives a sole proprietor's yearly return ending in December until the end of April rather than March), and for every filing method or only some (such as a composition return due earlier than the regular quarterly one). An exception can also apply only in some provinces or states, matched against the business's own region (`SalesTaxPeriods.HomeRegionOf`): India's quarterly return is due the 22nd or the 24th by State. The first exception that fits, in the file's order, is used, so a file lists the method-specific ones first. An agency can also move a date that falls on a Saturday or Sunday to the Friday before or the Monday after (`weekend` in its file), as South Africa moves its 25th and last-business-day dates to the Friday before, and Australia, New Zealand, Korea, Taiwan and China to the Monday after. A date the agency itself published for that year wins over both (`dueDateMoves`): China moves 15 October 2026 to 26 October. A One Stop Shop registration uses its bloc's rule. With the Canadian rules a quarter ending 31 March 2027 is due 30 April 2027.

Where an agency files several forms, each with its own period and date, its rules file lists them under `returns` and `SalesTaxReturnSchedule` works out each one a registration owes: those for its filing method and frequency, over the form's own periods (a month for the IFF inside a quarter, the financial year for GSTR-9), only in the months of the registration's period the form covers, and only above any turnover floor, with the due date from the form's rule and the business's own state. An extension the agency announced moves the date and keeps the rules' date beside it. With the India rules a monthly filer in Maharashtra owes December 2026's GSTR-1 on 11 January 2027 and GSTR-3B on 20 January 2027, and a quarterly filer there pays October's tax on PMT-06 by 25 November 2026 and files the quarter's GSTR-3B by 22 January 2027, or 24 January in Delhi.

Where each month's tax is paid ahead of the return, the period also lists those payments (`SalesTaxDueDates.PaymentsFor`), each by a set day of the next month, and the page shows "Paid monthly" under the due date, with the dates in its tooltip. An Indian quarterly filer on the regular method pays January's and February's tax by 25 February and 25 March 2027, and March's with the return. A Sri Lankan filer pays every month by the 20th and files by the end of the next month. The next-due card names the earliest of these payments when it comes before the next return.

Germany, Italy and Spain move a weekend date to the Monday after, and a single due rule can carry its own `weekend`, as only Belgium's monthly returns move; public holidays are not counted. A registration granted its agency's due extension (`TaxRegistration.DueExtended`, such as Germany's Dauerfristverlängerung) is due that many months later at the frequencies the extension covers.

A registration in a country Argo Books hasn't checked has no due date: its periods show none, and the dashboard never reminds about them. When that is the company's own country, the page says "Argo Books hasn't checked {country}'s rules. Confirm this amount before you file." above the list; for a registration in another such country it says the same in that registration's group. The US rules hold every state and DC. A company in a state with a sales tax that a US file holds no agency for, as in a downloaded file missing one, is treated the same way for its own sales: it files with its own agency (`custom:US`) with no due date, its own codes for the state tax its home sales, and the page says "Argo Books hasn't checked {state}'s rules." A company in a state with no state sales tax (Alaska, Delaware, Montana, New Hampshire and Oregon) gets no registration and its home sales take No tax; a New Hampshire restaurant or inn registers for the Meals and Rooms Tax itself, and then its meals and rooms take that tax. Only a US company with no state, or one the app doesn't recognise, is asked to add it (`RegistrationSuggestions.MissingRegion`, `UncheckedRegion`).

Periods count from the month the registration's tax year starts in (`TaxRegistration.YearStartMonth`; for the company-wide return the one saved, `CompanyInfo.SalesTaxYearStartMonth`, or July in Australia and January anywhere else). A year that starts after January is named by both its years, such as 2024-25, and a period that isn't a calendar month, quarter or year by its months, such as Feb - Apr 2024. A period is Open until it ends, then Due, then Overdue after its due date (one with no due date stays Due), and Filed once a return is recorded. One with nothing to pay shows Nothing to pay instead of Due or Overdue: a nil return can still be recorded for it, but it isn't chased. Until a frequency is saved, the company-wide periods are listed quarterly.

### Filing a return

A return belongs to one registration: filing CRA's Q1 and BC's Q1 are two returns (`SalesTaxReturns.NewFiling`), and filing CRA's leaves BC's open. It records, in the registration's currency, what each part collected, refunded, claimed back, owed under the reverse charge and repaid on lost goods (`FiledTaxPart`, `FiledTaxPart.Reversed`), the filing method, and what it owed (`SalesTaxFiling.Owed`), which under a simplified scheme or the reverse charge differs from collected less refunded less claimed back: a Quick Method quarter with 1,300.00 HST collected files 621.40. Tax on records without parts that the registration takes is added to its collected, refunded, claimed back and owed figures. A company with no registrations files its company-wide figures in the display currency. What the return paid is `Amount`, its owed figure, or collected less refunded less claimed back for a return that stored none. A return filed before registrations existed belongs to every home registration (`RegistrationIds`) and keeps its stored amounts as one combined figure. A return with no registrations listed, or naming only registrations the company no longer has, counts as a company-wide return. The day it was paid has to be after the period ends. A return filed at one frequency stays in the list if the registration changes frequency later, and the dates it covers aren't shown again: a period it covers only part of is listed for the rest, such as Feb - Mar after filing January monthly and switching to quarterly. Filing and taking a filing back can be undone. Taking one back unmatches the bank line matched to its payment, and undoing that matches it again.

The payment is never an expense: the tax was never the business's money, so profit doesn't change.

- **Sales Tax Liability report:** one row per registration's filing period, what it owes and what its return paid, named by agency when the company has more than one registration. A return filed for several registrations is one row owing what each of them owes. Periods that ended before the date range are brought forward as one line, and a return paid after the end date counts as not paid yet. Its claimed column is the tax claimed back less any taken back on lost goods, so the columns still add up to what is owed. Tax collected for places the business isn't registered in, which no return reports, is a line of its own, as on the Balance Sheet, so the total is the Balance Sheet's Sales Tax Payable plus its line for those places: a Texas business's 7.25 collected for California shows on that line. Each record converts to the report's currency at its own date, and a simplified scheme's amounts at each sale's date. A transaction waiting for its exchange rate counts as 0, as on the Balance Sheet, and a footnote says so. A company with no registrations shows its company-wide periods, in quarters until a frequency is chosen.
- **Balance Sheet:** Sales Tax Payable is still one line: what each registration owes up to the end date under its filing method, summed across registrations, less every return paid by the end date. Open periods keep their fractions of a cent and filed periods count in whole cents, as a return reports them. Under a simplified scheme only what the scheme owes is payable; the tax kept is income (Rule 1), so the Balance Sheet still balances. A BC sale of 100.00 with 5.00 GST and 7.00 PST, with nothing paid, makes 12.00 payable. A record that carries tax but no tax parts yet still counts, on the day its registration's basis counts it, with the first registration in its place's country (the business's own country when it has no place), or else the first home registration: a sale with 13.00 of tax and no parts adds 13.00. On cash basis a sale whose invoice has parts counts through the invoice's payments instead. Below it, "Tax collected for places you're not registered in" lists the tax collected less refunded to the end date on parts owed to an agency no registration files (`SalesTaxReturns.Unregistered`): a Texas company with a 100.00 Shopify sale taxed 7.25 for California and no California registration shows 7.25 there, and it is part of the total liabilities. A company with no registrations owes what has been collected less what was claimed back and refunded, less every return paid by the end date (`SalesTaxPeriods.PaidBetween`), and less the fractions of a cent those returns' periods held. Cash goes down by the paid amount, at the rate on the day it was paid. A refund received does the opposite. A filing whose rate is missing makes both read Pending.
- **Cash Flow Statement:** **Sales Tax Paid** under operating activities, for returns paid in the range.
- **Bank Matching:** a return's payment can be matched to a money-out bank line, and a refund to a money-in one, like an expense (`BookRecordType.SalesTaxFiling`).
- **Spreadsheet export:** a Sales Tax Filings sheet lists each return paid in the range, with a blank due date where it had none, and a Tax Parts column giving each part's net (collected, reverse charge and repaid on lost goods, less refunded and claimed back), grouped by agency, which is not what the return owed under a simplified scheme: "Canada Revenue Agency: GST 5.00; British Columbia Ministry of Finance: PST 7.00". It is export only, like pay runs: a return records what was reported to the government, so an import skips the sheet. The Sales and Purchases sheets carry each record's Tax Code (its code id, such as CA:gst-pst-bc) and Prices Include Tax (True or False) beside its Tax column, the Invoices sheet carries Prices Include Tax, and the Invoice Line Items sheet each line's Tax Code. Re-importing lines from a sheet with no Tax Code column keeps the codes of the lines they replace.

### The filed-period lock

A filed return locks what it reported until it is unlocked on the Sales Tax page (`FiledPeriodLock`). A sale, purchase, refund, credit note or write-off with no tax parts is locked by any locked return covering its date. One with parts (a refund or credit note takes its sale's parts) is locked by a locked return covering its date for a registration any of its parts is owed to, so it locks on the first of its returns filed: a BC sale carrying GST and PST is locked once BC files Q1, even before CRA does, while a sale with only GST is not. A return filed as one company-wide figure, or one that stores no parts and no owed figure, locks every record dated in its period, whatever its parts are owed to. A return for a registration on cash basis also locks what it counted by the day money moved: the payments and money refunds dated in its period, the bills paid in it (`Expense.CashDate`), and the invoices and sales those payments are for. Where no record is at hand, such as a date picked on a form, any locked return covering the date locks it. A change that gets in anyway, through a sync or an undo, is put back (`FiledPeriodGuard`): each locked return's fingerprint hashes only the records it locks, their tax parts included. An import leaves out the rows dated in a filed period. If a sale or purchase in an unlocked return changes after filing, its row says how much more or less it now owes, and that difference is part of what the page shows as owed now, to be put right on the next return. A return filed for several registrations shows in each of their groups and is compared with what all of them owe now, so its difference is counted once.

### Reminder

The dashboard shows a banner for the earliest return, across the registrations that have due dates, that has ended, owes or is owed something, and is due within 14 days or overdue (`SalesTaxPeriods.ComingDue`). It names the registration: "British Columbia Ministry of Finance Q1 2027 is due 30 April 2027." A company with no registrations is reminded only once it has chosen how often it files, and its banner names only the period. The banner goes away when that return is filed.

### Sales owed to countries you aren't registered in

Below the note, the page lists each place the business sold to this calendar year without a registration there (`UnregisteredSales.ByPlace`): the country, or the country and region where that country's rules give each region its own threshold. Each shows its sales before tax less refunds over the threshold's period, in the threshold's currency, and the rules file's wording of the threshold. Sales to another member of the business's bloc are one total against the bloc's distance-selling threshold, taken from this or the last calendar year, whichever is larger: two sales of 6,000.00 to a fellow member country show 12,000.00 against a 10,000 threshold. A place also shows the tax already collected there for an agency no registration files, less refunds, over the same period and in the same currency, such as "USD 7.25 tax collected" for that California sale. The list is hidden when there is nothing in it.

---

## 18. Owner money

The Owner Money page records money the owner moves between their own pocket and the business (`OwnerMoneyEntry`): money in, such as a transfer from a personal account to cover a slow month, and money out, such as cash taken for themselves. The opening bank balance in Edit Company stays the figure for the day the books start, and owner money is what moves after it.

Each entry has a date, a direction (in or out), an amount that is always positive, and the currency it was entered in, which is the company's at the time. It keeps no USD amount: wherever it is shown in another currency it is converted at its own date (Rule 4), as sales tax filings and the opening balance are (`OwnerMoneyTotals.Between`). While a rate is missing the amount shows Pending, never zero.

Owner money is never revenue, an expense or profit. The Income Statement, sales tax, the Tax Summary, the dashboard, Analytics, Insights and the mobile app's Money In and Money Out all leave it out.

### In the reports

- **Balance Sheet:** Cash adds money in and takes off money out dated on or after the opening balance's date, or all of it when there is no opening balance, up to the end date, since the opening balance already includes what came before it. Equity lists **Owner Contributions** and **Owner Draws** (shown negative) when either has an amount or is waiting for a rate, before Owner's Equity, which is what is left after them (§10). An entry waiting for its rate makes Cash, these two lines and the totals read Pending.
- **Cash Flow Statement:** **Financing Activities**, after investing, when there is owner money or a loan figure (§19) in the range. Owner Contributions and Owner Draws show only when there is owner money in the range or one is waiting for a rate. Net Cash from Financing Activities and Net Change in Cash include it.
- **Trial Balance:** Owner Contributions is a credit and Owner Draws a debit in the equity section, at the Balance Sheet's amounts, so the two columns still agree.
- **General Ledger:** each entry in the range is listed after the categories under one of two groups, **Owner Contributions** (credits) or **Owner Draws** (debits). A group appears only when it has entries, and each is kept apart from any category with the same name.

### Bank statements

- **Bank Matching:** a deposit can be matched to money in and a withdrawal to money out, the way a sales tax payment is (`BookRecordType.OwnerMoney`). An unmatched line can be recorded as owner money, which creates the entry from the line's date, amount and description and matches it in one step. Deleting a matched entry frees its line, and undoing the delete matches it again.
- **Statement import:** any row can be switched to owner money. It then needs no product, category, customer or supplier, is left out of AI categorizing and rule learning, and becomes money in or money out by the sign of its amount. It needs no exchange rate to be imported, and a row of zero can't be imported as owner money.

### Spreadsheets

Export adds an Owner Money sheet with ID, Date, Type (In or Out), Description, Amount, Currency and Notes, limited to the export's date range like the other dated sheets. Import reads the sheet back, so an exported workbook comes back the same. Type also accepts the usual bookkeeping words: anything with "draw" in it (Draw, Drawings, Withdrawal) is money out, and Contribution or Deposit is money in. A row whose Type is some other word is skipped and counted in the import summary; a row with no Type is money in or money out by the sign of its amount.

---

## 19. Loans

The Loans page records each loan (`Loan`) and every entry on it (`LoanEntry`): the money borrowed, a payment, or the balance already owed when the books began. Each entry has a date, a kind, an amount that is always positive, and the loan's currency. A payment's amount is what left the bank, and its interest is the part of that amount that was interest, so the principal is the amount less the interest.

What a loan changes:

- **Owed:** an opening balance and money borrowed add the amount. A payment takes off its principal only.
- **Cash:** money borrowed adds the amount. A payment takes off its principal. An opening balance never touches cash, since the money was borrowed before these books.
- **Interest:** each payment's interest is recorded as an ordinary expense in the Loan Interest category, and that expense is the only place the interest is counted. It lowers profit and cash through the expense, so no loan figure takes it off again.

Borrowing and principal are never revenue, an expense or profit. The Income Statement, sales tax, the Tax Summary, the dashboard, Analytics, Insights and the mobile app leave them out, and the Income Statement shows only the interest, as a Loan Interest row. Like owner money, an entry is converted from the loan's currency at its own date (Rule 4, `LoanBalances`), and while a rate is missing it shows Pending, never zero.

A loan never owes less than zero: a new or edited payment's principal can be at most the lowest balance from its date onwards, and editing or deleting an opening balance or a borrowing is refused when a later payment would then pay more than is owed. A balance is read at the end of each day, so entries on the same date count together.

### The interest suggestion

When a payment is entered for a loan that has a yearly rate, the Interest box is filled in with a suggestion (`LoanBalances.SuggestInterest`), which can be overwritten. It is the amount owed on the payment's date, times the yearly rate as a percentage, divided by 100, times the days since the loan's latest earlier entry (on or before the payment's date), divided by 365. The result is rounded to two decimals, with halves rounded up. The amount owed is the loan's balance on that date, leaving out the payment being edited. The suggestion is blank when the loan has no rate or no earlier entry, and 0 when no days have passed or nothing is owed.

### The Loans page cards

- **Owed:** what is owed today on every loan, each entry converted to the display currency at its own date (opening balances and borrowing add, a payment's principal takes off). It shows Pending while a rate is missing.
- **Paid this year:** the whole amount of every payment dated in the current calendar year, interest included, converted at each payment's date. It shows Pending while a rate is missing.
- **Interest this year:** the interest part of those same payments, converted the same way.

### In the reports

- **Balance Sheet:** **Loans** is a liability, after Payroll Remittances Owing, shown when it has an amount or is waiting for a rate. It is what was owed on the end date. Cash adds money borrowed and takes off principal repaid, dated on or after the opening balance's date or all of it when there is none, up to the end date. The total liabilities include Loans, and Owner's Equity is what is left, so the sheet still balances. An opening loan adds no cash, so it lowers Owner's Equity by its amount.
- **Cash Flow Statement:** **Financing Activities** adds **Loans Received** and **Loan Principal Repaid** (shown negative) after the owner money rows, and only when either has an amount in the range or is waiting for a rate. Each pair shows Pending only for its own missing rate, and the net lines show it for either. Net Cash from Financing Activities and Net Change in Cash include them.
- **Trial Balance:** Loans is a credit in the liabilities section, at the Balance Sheet's amount, so the two columns still agree.
- **General Ledger:** a **Loans** group after the owner money groups lists money borrowed in the range as credits and each payment's principal as debits. The description is the entry's own, or Borrowed or Payment followed by the loan's name when it has none. Opening balances and interest-only payments, which repay no principal, are not listed, and the group is kept apart from any category called Loans.

### Bank statements

- **Bank Matching:** a deposit can be matched to money borrowed and a withdrawal to a whole payment, interest included, since the whole payment left the bank (`BookRecordType.Loan`). An opening balance is never matched, and a payment's interest expense is neither suggested for a line nor listed as missing from the statement. Once a loan exists, an unmatched line can be recorded as a loan: it opens the payment form for a withdrawal or the borrow form for a deposit, filled in from the line, and saving creates the entry, its interest expense and the match as one undo step. Deleting a matched entry or its loan frees the lines, and undoing the delete matches them again.
- **Statement import:** a row can't be marked as a loan payment. Leave it unticked and record it from Bank Matching or the Loans page.

### Spreadsheets

Export adds a Loans sheet with ID, Name, Lender, Rate, Currency, Owed and Notes, listing every loan with what it owed at the export's end date (today when there is none) in its own currency, and a Loan Entries sheet with ID, Loan ID, Date, Type (Opening balance, Borrowed or Payment), Amount, Interest, Principal, Description and Notes, limited to the export's date range. Import skips both sheets, as it skips pay runs, so loans are added on the Loans page.
