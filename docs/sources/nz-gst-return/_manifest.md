# Manifest: New Zealand GST return worksheet (GST101A)

The saved copies are in `C:\Users\evand\Desktop\Tax sources\Sales tax sources\NZ\GST return\`, not in git. Read `docs/sources/nz-gst-return/` in the paths below as that folder, and copy this manifest there again when you change it.

Sources for the GST101A boxes in `ArgoBooks.Core/Services/SalesTax/SalesTaxForms.cs`. The guide was downloaded as a PDF and turned into text with pdftotext; the web pages were downloaded and their main text kept.

| File | Title | Edition or last updated | URL | Read |
|---|---|---|---|---|
| ir375-gst-guide-2026-03.txt | GST guide, Working with GST (IR375), with the example GST101A return on pages 12 and 13 | March 2026 (PDF SHA-256 7b7419533395ac3cfcf15f99a08cc79dc14f006708aacc34b57128a8c57afa03) | https://www.ird.govt.nz/-/media/project/ir/home/documents/forms-and-guides/ir300---ir399/ir375/ir375.pdf | 2026-12-30 |
| ird-calculating-your-gst.txt | Calculating your GST | 14 Apr 2025 | https://www.ird.govt.nz/gst/filing-and-paying-gst-and-refunds/calculating-your-gst | 2026-12-30 |
| ird-other-gst-credit-adjustments.txt | Other GST credit adjustments | 28 Apr 2021 | https://www.ird.govt.nz/gst/gst-adjustments/other-gst-credit-adjustments | 2026-12-30 |
| ird-other-gst-debit-adjustments.txt | Other GST debit adjustments | 28 Apr 2021 | https://www.ird.govt.nz/gst/gst-adjustments/other-gst-debit-adjustments | 2026-12-30 |

## What the worksheet takes from each source

- Boxes 5 to 15 and their wording, Box 8 = Box 7 x 3 / 23, Box 12 = Box 11 x 3 / 23, Box 15 the difference between Boxes 10 and 14: IR375 pages 12 and 13 (the example GST101A, April 2023 edition of the form).
- Box 5 includes GST and zero-rated supplies; exempt income is not shown: IR375 pages 7 and 12.
- A price cut or refund after the sale's return was filed goes in purchases and expenses (Box 11) of the period it is made; in the same period the sale can be shown net. The test uses Kevin's \$1,000 sale and \$100 reduction: IR375 page 18, "Kevin's cleaning goods".
- Bad debts written off are a credit adjustment of 3/23 of the amount (Box 13). The test uses Brent's \$115 debt: IR375 page 36 and ird-other-gst-credit-adjustments.txt.
- Entertainment: the full cost goes in Box 11 and the GST on the half that can't be deducted is a debit adjustment (Box 9). The test uses XYZ Ltd's \$230 lunch, adjustment \$15.00: IR375 page 34 and ird-other-gst-debit-adjustments.txt.
- Taking GST out of a GST-inclusive price, \$115 x 3 / 23 = \$15: ird-calculating-your-gst.txt and IR375 page 5.

## What the app leaves to the owner

- Inland Revenue makes the entertainment adjustment once a year; the app makes it in the period of each purchase, as the Sales Tax page counts it.
- Other calculation sheet items the books do not hold, such as barter, insurance payments and change in use.
