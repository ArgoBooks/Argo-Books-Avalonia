# GIFI export sources

The saved copies are in `C:\Users\evand\Desktop\Tax sources\File format sources\GIFI\`, not in git. Read `docs/sources/gifi/` in the paths below as that folder, and copy this manifest there again when you change it.

Read on 2026-12-30. canada.ca did not answer automated requests, so the RC4088 pages were saved from the Wayback Machine copy of the same address.

| File | Title | Edition | URL |
|---|---|---|---|
| rc4088-en.txt | RC4088 General Index of Financial Information (GIFI), Canada Revenue Agency | RC4088(E) Rev. 23, page modified 2023-08-24 | https://www.canada.ca/en/revenue-agency/services/forms-publications/publications/rc4088/general-index-financial-information-gifi.html (saved from https://web.archive.org/web/20261026030556id_/ of that address) |
| rc4088-fr.txt | RC4088 Index général des renseignements financiers (IGRF), Agence du revenu du Canada | RC4088(F) Rév. 23 | https://www.canada.ca/fr/agence-revenu/services/formulaires-publications/publications/rc4088/index-general-renseignements-financiers-igrf.html (saved from https://web.archive.org/web/20260801102806id_/ of that address) |
| taxcycle-import-gifi.txt | Import GIFI from a File, TaxCycle | Updated 2025-07-15 | https://www.taxcycle.com/Documentation/Preparing-returns/Import-data/Import-GIFI |
| taxcycle-enter-gifi-codes.txt | Enter GIFI Codes, TaxCycle | Updated 2024-10-01 | https://www.taxcycle.com/resources/help-topics/t2-corporate-tax/general-index-of-financial-information-gifi/enter-gifi-codes/ |
| caseware-export-gifi.txt | Export to GIFI, Caseware Working Papers | Current web edition | https://www.caseware.com/docs/en/desktop/working-papers/practice/tax-canada/export-gifi |
| sage50-export-gifi.txt | Export GIFI Codes, Sage 50 Canada | Published 2017-06-19 | https://help-sage50.na.sage.com/en-ca/core/2017/Content/Accounts/ExportGIFI.htm |
| dtmax-t2-user-guide.txt | DT Max T2 user guide, Thomson Reuters (Import GIFI, pages 70 to 72) | Current PDF | https://www.thomsonreuters.ca/content/dam/openweb/documents/pdf/ca/en/DTTax/dtmaxt2-userguide.pdf |
| protaxcommunity-gfi-format.txt | ".gfi file format" thread, ProTaxCommunity (a TaxCycle staff answer quotes the Caseware header line) | 2024-08-23 | https://www.protaxcommunity.com/t/9047 |

## What each source settles

- Codes and names in English and French, which codes are totals, and the required items 2599, 3499, 3620, 8299, 9368, 9999: RC4088 Appendix A and "Required GIFI items".
- Whole dollars, no cents, and the balance sheet must balance: RC4088 "Reporting amounts".
- Signs: accumulated amortization and allowances are negative, a deficit is negative, a loss on disposal is negative: RC4088 Appendix D example, and TaxCycle "Enter GIFI Codes" (accumulated amortization should be negative).
- File types the T2 programs import: TaxCycle T2 takes "a file with a GFI, CSV or TXT extension"; Caseware exports a "Standard ASCII GIFI file" (.GFI, comma delimited) for TaxPrep and ProFile; DT Max T2 has Import GIFI; Sage 50 writes a GIFI file for the T2 program.
- The .gfi layout: CRA no longer publishes it. The header follows the Caseware line quoted on ProTaxCommunity; each amount is one `"code",amount` line.
