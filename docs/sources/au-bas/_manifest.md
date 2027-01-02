# Manifest: Australian business activity statement (BAS) worksheet

The saved copies are in `C:\Users\evand\Desktop\Tax sources\Sales tax sources\AU\Full BAS\`, not in git. Read `docs/sources/au-bas/` in the paths below as that folder, and copy this manifest there again when you change it.

Sources for the GST labels of the BAS in `ArgoBooks.Core/Services/SalesTax/SalesTaxForms.cs` (Simpler BAS and full reporting with the GST calculation worksheet). The ATO site refuses automated downloads (HTTP 403), so each page was read in a browser on 2026-12-30 and its text saved here by hand. Tables are written out row by row.

| File | Title | Last updated | URL | Read |
|---|---|---|---|---|
| ato-gst-reporting-methods.txt | GST reporting methods | 15 April 2021 (QC48878) | https://www.ato.gov.au/businesses-and-organisations/preparing-lodging-and-paying/business-activity-statements-bas/goods-and-services-tax-gst/gst-reporting-methods | 2026-12-30 |
| ato-simpler-bas-gst-bookkeeping-guide.txt | Simpler BAS GST bookkeeping guide | 1 May 2025 (QC52122) | https://www.ato.gov.au/businesses-and-organisations/preparing-lodging-and-paying/business-activity-statements-bas/goods-and-services-tax-gst/simpler-bas-gst-bookkeeping-guide | 2026-12-30 |
| ato-choose-a-method-to-complete-your-full-bas.txt | Choose a method to complete your full BAS | 14 September 2026 (QC17458) | https://www.ato.gov.au/businesses-and-organisations/gst-excise-and-indirect-taxes/gst/completing-your-bas-for-gst/choose-a-method-to-complete-your-bas | 2026-12-30 |
| ato-instructions-for-completing-your-bas.txt | Instructions for completing your BAS | 14 September 2026 (QC17458) | https://www.ato.gov.au/businesses-and-organisations/gst-excise-and-indirect-taxes/gst/completing-your-bas-for-gst/complete-your-bas | 2026-12-30 |
| ato-step-1-sales.txt | Step 1: Sales (G1 to G3) | 9 September 2026 (QC17458) | https://www.ato.gov.au/businesses-and-organisations/gst-excise-and-indirect-taxes/gst/completing-your-bas-for-gst/complete-your-bas/step-1-sales | 2026-12-30 |
| ato-step-2-calculating-sales-using-the-calculation-worksheet.txt | Step 2: Calculating sales using the calculation worksheet (G4 to G9) | 9 September 2026 (QC17458) | https://www.ato.gov.au/businesses-and-organisations/gst-excise-and-indirect-taxes/gst/completing-your-bas-for-gst/complete-your-bas/step-2-calculating-sales-using-the-calculation-worksheet | 2026-12-30 |
| ato-step-3-purchases.txt | Step 3: Purchases (G10 and G11) | 9 September 2026 (QC17458) | https://www.ato.gov.au/businesses-and-organisations/gst-excise-and-indirect-taxes/gst/completing-your-bas-for-gst/complete-your-bas/step-3-purchases | 2026-12-30 |
| ato-step-4-calculating-purchases-using-the-calculation-worksheet.txt | Step 4: Calculating purchases using the calculation worksheet (G12 to G20) | 9 September 2026 (QC17458) | https://www.ato.gov.au/businesses-and-organisations/gst-excise-and-indirect-taxes/gst/completing-your-bas-for-gst/complete-your-bas/step-4-calculating-purchases-using-the-calculation-worksheet | 2026-12-30 |
| ato-step-5-summary.txt | Step 5: Summary (1A and 1B) | 9 September 2026 (QC17458) | https://www.ato.gov.au/businesses-and-organisations/gst-excise-and-indirect-taxes/gst/completing-your-bas-for-gst/complete-your-bas/step-5-summary | 2026-12-30 |
| ato-how-to-make-adjustments.txt | How to make adjustments, with the Jim and Maria worked example | 14 September 2026 (QC17458) | https://www.ato.gov.au/businesses-and-organisations/gst-excise-and-indirect-taxes/gst/completing-your-bas-for-gst/making-adjustments-on-your-activity-statements/how-to-make-adjustments | 2026-12-30 |
| ato-reverse-charge-gst-on-offshore-purchases-bas-section.txt | Reverse charge GST on offshore goods and services purchases, section "Completing your business activity statement (BAS)" | QC17450 | https://www.ato.gov.au/businesses-and-organisations/gst-excise-and-indirect-taxes/gst/in-detail/rules-for-specific-transactions/international-transactions/reverse-charge-gst-on-offshore-goods-and-services-purchases | 2026-12-30 |

## What the worksheet takes from each source

- Simpler BAS asks for G1, 1A and 1B; full reporting asks for G1, G2, G3, G10, G11, 1A and 1B; Simpler BAS is the default under \$10 million GST turnover: ato-gst-reporting-methods.txt.
- Every label is in whole dollars rounded down, never negative: ato-instructions-for-completing-your-bas.txt.
- On the calculation worksheet method every label includes GST and the Yes box at G1 is ticked: ato-choose-a-method-to-complete-your-full-bas.txt.
- G1 takes taxable sales with their GST, GST-free sales and input-taxed sales; G2 export sales; G3 other GST-free sales: ato-step-1-sales.txt and ato-simpler-bas-gst-bookkeeping-guide.txt (Tables 1 to 3).
- G4 input-taxed sales, G5 = G2 + G3 + G4, G6 = G1 - G5, G7 increasing adjustments, G8 = G6 + G7, G9 = G8 / 11 transferred to 1A: ato-step-2-calculating-sales-using-the-calculation-worksheet.txt.
- G10 capital purchases (business assets such as machinery, computers, cars, land and buildings), G11 every other business purchase: ato-step-3-purchases.txt. The app counts a purchase as capital when the books turned it into a fixed asset.
- G12 = G10 + G11, G14 purchases without GST in the price, G15 the private or non-deductible part, G16 = G13 + G14 + G15, G17 = G12 - G16, G18 decreasing adjustments, G19 = G17 + G18, G20 = G19 / 11 transferred to 1B: ato-step-4-calculating-purchases-using-the-calculation-worksheet.txt.
- 1A comes from G9 and 1B from G20 on the worksheet method, or straight from the records on the accounts method that Simpler BAS uses: ato-step-5-summary.txt.
- A refund or discount on a sale reported in an earlier period, and a bad debt written off, are decreasing adjustments: at 1B on the accounts method, and at G18 (the price, which is GST times 11) on the worksheet method. The test uses Jim and Maria's \$350 refund, \$108 discount and \$1,500 bad debt: ato-how-to-make-adjustments.txt.
- The increasing and decreasing adjustments are netted, and only the overall amount goes at G7 or at G18, never both: ato-how-to-make-adjustments.txt, step 12.
- A purchase under the reverse charge goes at G1 and at G10 or G11, each at the price times 1.1, with its GST at 1A and any credit at 1B: ato-reverse-charge-gst-on-offshore-purchases-bas-section.txt.

## What the app leaves to the owner

- G13 (purchases for making input-taxed sales): the books do not mark which purchases are used for input-taxed sales, so the worksheet leaves G13 at 0 and says so when the period has input-taxed sales.
- Adjustments the books do not hold, such as a change in creditable purpose, bad debts recovered and supplier rebates (Jim and Maria's \$5,250, \$300 and \$1,450 lines).
- PAYG instalments and withholding on the same statement.
