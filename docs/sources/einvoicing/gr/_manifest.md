# Greece e-invoice sources

AADE's own myDATA API documentation (v2.0.2, September 2026) could not be read: aade.gr answers automated downloads with HTTP 403. The schema files and value labels below are the copies the 2026-12-30 research round took from the firebed/aade-mydata mirror, which copies AADE's files.

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| SimpleTypes-v2.0.2.xsd | AADE myDATA simple types schema (type `VatType` 1 to 10, `VatExemptionType` 1 to 31), mirror copy of AADE's file | myDATA v2.0.2 | 2026-12-31 | https://github.com/firebed/aade-mydata/tree/6.x/xsd |
| InvoicesDoc-v2.0.2.xsd | AADE myDATA invoice schema (elements `vatCategory` "Κατηγορία ΦΠΑ" and `vatExemptionCategory` "Κατηγορία Αιτίας Εξαίρεσης ΦΠΑ"), mirror copy of AADE's file | version="2.0.2" | 2026-12-31 | https://github.com/firebed/aade-mydata/tree/6.x/xsd |
| mydata-v2.0.2-vat-labels-firebed-mirror.txt | Labels of each vatCategory and vatExemptionCategory value, extracted from the mirror's `VatCategory` and `VatExemption` enums, which copy the appendix tables of AADE's API documentation (secondary: not read from AADE itself) | myDATA v2.0.2 labels (Law 5144/2024 article numbers) | 2026-12-31 | https://github.com/firebed/aade-mydata/tree/6.x/src/Enums |
| n5222-2025-fek-a-134-arthra-226-227.txt | Ν. 5222/2025, άρθρα 226 and 227: replacement of Κώδικας ΦΠΑ άρθρο 44 (special scheme for small businesses, covering arts 44α to 44στ) and new άρθρο 44α (the domestic EUR 10,000 exemption and its invoice wording), text extracted with pdftotext from the gazette copy saved at `Tax sources/Sales tax sources/GR/GR-n5222-2025-fek-a-134-arthro-227-44a-endeixi-apallagi-mikron.pdf` | ΦΕΚ Α 134/28.07.2025 | 2026-12-31 | https://ia37rg02wpsa01.blob.core.windows.net/fek/01/2025/20250100134.pdf |

What each file settles:

- `VatType` and the labels give `myDataVatCategory`: 1 to 6 for 24, 13, 6, 17, 9 and 4 percent, 7 for 0% with an exemption category, 8 for records without VAT such as payroll and depreciation, 9 and 10 for the 3% and 4% rates of art. 31 ν. 5057/2023.
- `VatExemptionType` and the labels give `myDataExemption`, each citing a Κώδικας ΦΠΑ (ν. 5144/2024) article: 1 arts 2 and 3, 4 art. 18, 7 art. 27, 8 art. 29, 14 art. 33, 15 art. 44, 16 art. 45, 27 other exemptions.
- Ν. 5222/2025 art. 226 makes art. 44 the small business scheme that arts 44α to 44στ apply, so the art. 44α exemption falls under exemption category 15.

The Greek VAT Code already saved on disk (`Tax sources/Sales tax sources/GR/GR-n5144-2024-fek-a-162.txt`, ΦΕΚ Α 162/11.10.2024) gave the article titles behind those numbers: art. 2 (object of the tax), art. 3 (taxable persons), art. 18 (place of supply of services), art. 26 par. 1 (0% for COVID-19 vaccines of CN 3002), art. 27 (domestic exemptions), art. 29 (exports), art. 33 (supplies to another member state), art. 44 (small business scheme) and art. 45 (tax paid by the recipient).

## Settings tab (P12)

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| incomeClassification-v2.0.2.xsd | AADE myDATA income classification schema (`classificationCategory`, `classificationType`), mirror copy of AADE's file | myDATA v2.0.2 | 2026-12-31 | https://github.com/firebed/aade-mydata/tree/6.x/xsd |
| expensesClassification-v2.0.2.xsd | AADE myDATA expenses classification schema, mirror copy of AADE's file | myDATA v2.0.2 | 2026-12-31 | https://github.com/firebed/aade-mydata/tree/6.x/xsd |
| mydata-v2.0.2-classification-labels-firebed-mirror.txt | Greek labels of each income and expense classification category and type, from the mirror's `IncomeClassificationCategory`, `IncomeClassificationType`, `ExpenseClassificationCategory` and `ExpenseClassificationType` enums (secondary: not read from AADE itself) | myDATA v2.0.2 | 2026-12-31 | https://github.com/firebed/aade-mydata/tree/6.x/src/Enums |

What these settle: the default classifications the settings tab offers are values of `IncomeClassificationCategoryType` and `IncomeClassificationValueType` (category1_1 to category1_5; E3_561_001 to E3_561_007 and E3_562) and of `ExpensesClassificationCategoryType` and `ExpensesClassificationValueType` (category2_1 to category2_5 and category2_7; E3_102_001, 002, 004, 005 and 006, E3_202_001, E3_585_009 to E3_585_016) in `SimpleTypes-v2.0.2.xsd`. The English labels on the tab are plain renderings of the mirror's Greek labels.
