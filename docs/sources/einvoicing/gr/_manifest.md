# Greece e-invoice sources

The saved copies are in `C:\Users\evand\Desktop\Tax sources\E-invoicing sources\gr\`, not in git. Read `docs/sources/einvoicing/gr/` in the paths below as that folder, and copy this manifest there again when you change it.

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

## Printed copy (P14)

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| aade-a1112-2025-art5-annex-b.txt | Απόφαση Α.1112/01.08.2025 της ΑΑΔΕ (ΦΕΚ Β΄ 4206/01.08.2025), the paragraphs on transmission failures, article 5 and Annex B (excerpt). AADE's own site answers automated downloads with HTTP 403, so the text was read from taxheaven's publication of the decision | ΦΕΚ Β΄ 4206/01.08.2025 | 2026-12-31 | https://www.taxheaven.gr/circulars/50780 |

What it settles:

- Article 5(5): every document issued through a provider carries the provider's name and website, the authentication string, the MARK, the date and time of issue and the document identifier (UID).
- Article 5(6): a printed copy also carries the QR code and the provider's ΥΠΑΗΕΣ software licence number.
- Article 5(6)(a): when the business can't reach its provider, the copy carries none of the Annex B data and says «Απώλεια Διασύνδεσης Επιχείρησης - Παρόχου - Transmission Failure_1».
- Article 5(6)(b): when the provider can't reach AADE, the copy carries the Annex B data without the MARK and the authentication string and says «Απώλεια Διασύνδεσης Παρόχου - ΑΑΔΕ - Transmission Failure_2».
- `EInvoicePrint` takes Failure_1 from a record marked offline with no MARK, and Failure_2 from a record with a UID and no MARK. The Greek module fills `ProviderName`, `ProviderWebsite` and `ProviderLicence` on the record.


## Invopop and myDATA route (P7)

AADE's API documentation still answers automated downloads with HTTP 403, so the myDATA endpoints, headers, dev and production addresses, error codes and classification combinations come from the firebed/aade-mydata client, which follows AADE's documentation, and from AADE's own schemas in its mirror. The Invopop and GOBL entries are Invopop's own pages and code. The schemas are also kept under `ArgoBooks.Tests/Fixtures/EInvoicing/Greece/Schemas/`, where the tests validate every myDATA file Argo writes against them.

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| firebed-LICENSE.md.txt | firebed/aade-mydata licence: .md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/LICENSE.md |
| firebed-config-expense-classifications.php.txt | firebed/aade-mydata table of allowed classification combinations (secondary source): expense classifications.php | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/config/expense-classifications.php |
| firebed-config-income-classifications.php.txt | firebed/aade-mydata table of allowed classification combinations (secondary source): income classifications.php | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/config/income-classifications.php |
| firebed-docs-appendix-invoice-types.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): appendix invoice types.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/appendix/invoice-types.md |
| firebed-docs-appendix-measurement-units.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): appendix measurement units.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/appendix/measurement-units.md |
| firebed-docs-appendix-payment-methods.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): appendix payment methods.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/appendix/payment-methods.md |
| firebed-docs-appendix-transaction-mode.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): appendix transaction mode.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/appendix/transaction-mode.md |
| firebed-docs-classifications.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): classifications.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/classifications.md |
| firebed-docs-exceptions.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): exceptions.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/exceptions.md |
| firebed-docs-http-request-docs.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): http request docs.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/http/request-docs.md |
| firebed-docs-http-send-expenses-classification.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): http send expenses classification.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/http/send-expenses-classification.md |
| firebed-docs-http-send-income-classification.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): http send income classification.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/http/send-income-classification.md |
| firebed-docs-http-send-invoices.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): http send invoices.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/http/send-invoices.md |
| firebed-docs-invoices-credit-invoice.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): invoices credit invoice.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/invoices/credit-invoice.md |
| firebed-docs-invoices-retail-invoice.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): invoices retail invoice.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/invoices/retail-invoice.md |
| firebed-docs-invoices-retail-service-invoice.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): invoices retail service invoice.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/invoices/retail-service-invoice.md |
| firebed-docs-invoices-sale-invoice.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): invoices sale invoice.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/invoices/sale-invoice.md |
| firebed-docs-invoices-service-invoice.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): invoices service invoice.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/invoices/service-invoice.md |
| firebed-docs-models-error-type.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): models error type.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/models/error-type.md |
| firebed-docs-models-expenses-classification-type.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): models expenses classification type.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/models/expenses-classification-type.md |
| firebed-docs-models-invoice-expenses-classification-type.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): models invoice expenses classification type.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/models/invoice-expenses-classification-type.md |
| firebed-docs-models-invoice-income-classification-type.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): models invoice income classification type.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/models/invoice-income-classification-type.md |
| firebed-docs-models-requested-doc-type.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): models requested doc type.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/models/requested-doc-type.md |
| firebed-docs-models-response-type.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): models response type.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/models/response-type.md |
| firebed-docs-testing.md.txt | firebed/aade-mydata documentation (secondary source on myDATA): testing.md | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/docs/testing.md |
| firebed-src-Actions-GenerateUid.php.txt | firebed/aade-mydata client source (secondary source on myDATA endpoints): Actions GenerateUid.php | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/src/Actions/GenerateUid.php |
| firebed-src-Http-Channel.php.txt | firebed/aade-mydata client source (secondary source on myDATA endpoints): Http Channel.php | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/src/Http/Channel.php |
| firebed-src-Http-Connection.php.txt | firebed/aade-mydata client source (secondary source on myDATA endpoints): Http Connection.php | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/src/Http/Connection.php |
| firebed-src-Http-Environment.php.txt | firebed/aade-mydata client source (secondary source on myDATA endpoints): Http Environment.php | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/src/Http/Environment.php |
| firebed-src-Http-MyDataGetRequest.php.txt | firebed/aade-mydata client source (secondary source on myDATA endpoints): Http MyDataGetRequest.php | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/src/Http/MyDataGetRequest.php |
| firebed-src-Http-MyDataRequest.php.txt | firebed/aade-mydata client source (secondary source on myDATA endpoints): Http MyDataRequest.php | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/src/Http/MyDataRequest.php |
| firebed-src-Http-MyDataXmlRequest.php.txt | firebed/aade-mydata client source (secondary source on myDATA endpoints): Http MyDataXmlRequest.php | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/src/Http/MyDataXmlRequest.php |
| firebed-src-Http-RequestDocs.php.txt | firebed/aade-mydata client source (secondary source on myDATA endpoints): Http RequestDocs.php | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/src/Http/RequestDocs.php |
| firebed-src-Http-SendExpensesClassification.php.txt | firebed/aade-mydata client source (secondary source on myDATA endpoints): Http SendExpensesClassification.php | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/src/Http/SendExpensesClassification.php |
| firebed-src-Http-SendIncomeClassification.php.txt | firebed/aade-mydata client source (secondary source on myDATA endpoints): Http SendIncomeClassification.php | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/src/Http/SendIncomeClassification.php |
| firebed-src-Http-SendInvoices.php.txt | firebed/aade-mydata client source (secondary source on myDATA endpoints): Http SendInvoices.php | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/src/Http/SendInvoices.php |
| firebed-stubs-request-doc-response.xml.txt | firebed/aade-mydata sample myDATA answer: request doc response.xml | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/stubs/request-doc-response.xml |
| gobl-addon-gr-mydata-bill_charges.go.txt | GOBL gr-mydata-v1 addon source: gr mydata bill charges.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/addons/gr/mydata/bill_charges.go |
| gobl-addon-gr-mydata-bill_invoices.go.txt | GOBL gr-mydata-v1 addon source: gr mydata bill invoices.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/addons/gr/mydata/bill_invoices.go |
| gobl-addon-gr-mydata-bill_invoices_test.go.txt | GOBL gr-mydata-v1 addon source: gr mydata bill invoices test.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/addons/gr/mydata/bill_invoices_test.go |
| gobl-addon-gr-mydata-extensions.go.txt | GOBL gr-mydata-v1 addon source: gr mydata extensions.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/addons/gr/mydata/extensions.go |
| gobl-addon-gr-mydata-mydata.go.txt | GOBL gr-mydata-v1 addon source: gr mydata mydata.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/addons/gr/mydata/mydata.go |
| gobl-addon-gr-mydata-pay.go.txt | GOBL gr-mydata-v1 addon source: gr mydata pay.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/addons/gr/mydata/pay.go |
| gobl-addon-gr-mydata-scenarios.go.txt | GOBL gr-mydata-v1 addon source: gr mydata scenarios.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/addons/gr/mydata/scenarios.go |
| gobl-addon-gr-mydata-tax_combo.go.txt | GOBL gr-mydata-v1 addon source: gr mydata tax combo.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/addons/gr/mydata/tax_combo.go |
| gobl-docs-addon-gr-mydata-v1.txt | GOBL documentation: addon gr mydata v1 | draft-0 | 2026-12-31 | https://docs.gobl.org/addons/gr-mydata-v1.md |
| gobl-docs-bill-charge.txt | GOBL documentation: bill charge | draft-0 | 2026-12-31 | https://docs.gobl.org/draft-0/bill/charge.md |
| gobl-docs-bill-correction-options.txt | GOBL documentation: bill correction options | draft-0 | 2026-12-31 | https://docs.gobl.org/draft-0/bill/correction_options.md |
| gobl-docs-bill-discount.txt | GOBL documentation: bill discount | draft-0 | 2026-12-31 | https://docs.gobl.org/draft-0/bill/discount.md |
| gobl-docs-bill-invoice.txt | GOBL documentation: bill invoice | draft-0 | 2026-12-31 | https://docs.gobl.org/draft-0/bill/invoice.md |
| gobl-docs-bill-line-discount.txt | GOBL documentation: bill line discount | draft-0 | 2026-12-31 | https://docs.gobl.org/draft-0/bill/line_discount.md |
| gobl-docs-bill-line.txt | GOBL documentation: bill line | draft-0 | 2026-12-31 | https://docs.gobl.org/draft-0/bill/line.md |
| gobl-docs-bill-payment-details.txt | GOBL documentation: bill payment details | draft-0 | 2026-12-31 | https://docs.gobl.org/draft-0/bill/payment_details.md |
| gobl-docs-bill-tax.txt | GOBL documentation: bill tax | draft-0 | 2026-12-31 | https://docs.gobl.org/draft-0/bill/tax.md |
| gobl-docs-head-stamp.txt | GOBL documentation: head stamp | draft-0 | 2026-12-31 | https://docs.gobl.org/draft-0/head/stamp.md |
| gobl-docs-llms-index.txt | GOBL documentation: llms index | draft-0 | 2026-12-31 | https://docs.gobl.org/llms.txt |
| gobl-docs-num-amount.txt | GOBL documentation: num amount | draft-0 | 2026-12-31 | https://docs.gobl.org/draft-0/num/amount.md |
| gobl-docs-org-document-ref.txt | GOBL documentation: org document ref | draft-0 | 2026-12-31 | https://docs.gobl.org/draft-0/org/document_ref.md |
| gobl-docs-pay-instructions.txt | GOBL documentation: pay instructions | draft-0 | 2026-12-31 | https://docs.gobl.org/draft-0/pay/instructions.md |
| gobl-docs-pay-terms.txt | GOBL documentation: pay terms | draft-0 | 2026-12-31 | https://docs.gobl.org/draft-0/pay/terms.md |
| gobl-docs-regime-el.txt | GOBL documentation: regime el | draft-0 | 2026-12-31 | https://docs.gobl.org/regimes/el.md |
| gobl-docs-tax-combo.txt | GOBL documentation: tax combo | draft-0 | 2026-12-31 | https://docs.gobl.org/draft-0/tax/combo.md |
| gobl-example-gr-credit-note.yaml.txt | GOBL Greek example: gr credit note.yaml | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/examples/gr/credit-note.yaml |
| gobl-example-gr-invoice-b2c.yaml.txt | GOBL Greek example: gr invoice b2c.yaml | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/examples/gr/invoice-b2c.yaml |
| gobl-example-gr-invoice-el-el.yaml.txt | GOBL Greek example: gr invoice el el.yaml | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/examples/gr/invoice-el-el.yaml |
| gobl-example-gr-out-credit-note.json.txt | GOBL Greek example: gr out credit note.json | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/examples/gr/out/credit-note.json |
| gobl-example-gr-out-invoice-b2c.json.txt | GOBL Greek example: gr out invoice b2c.json | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/examples/gr/out/invoice-b2c.json |
| gobl-example-gr-out-invoice-branch.json.txt | GOBL Greek example: gr out invoice branch.json | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/examples/gr/out/invoice-branch.json |
| gobl-example-gr-out-invoice-climate.json.txt | GOBL Greek example: gr out invoice climate.json | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/examples/gr/out/invoice-climate.json |
| gobl-example-gr-out-invoice-el-el.json.txt | GOBL Greek example: gr out invoice el el.json | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/examples/gr/out/invoice-el-el.json |
| gobl-example-gr-out-invoice-fee.json.txt | GOBL Greek example: gr out invoice fee.json | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/examples/gr/out/invoice-fee.json |
| gobl-example-gr-out-invoice-islands.json.txt | GOBL Greek example: gr out invoice islands.json | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/examples/gr/out/invoice-islands.json |
| gobl-html-example-gr-mydata-invoice.json.txt | gobl.html Greek example or IAPR footer component: example gr mydata invoice.json | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl.html/main/examples/gr-mydata-invoice.json |
| gobl-html-example-gr-mydata-other-rents-income.json.txt | gobl.html Greek example or IAPR footer component: example gr mydata other rents income.json | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl.html/main/examples/gr-mydata-other-rents-income.json |
| gobl-html-regimes-gr-gr.go.txt | gobl.html Greek example or IAPR footer component: regimes gr gr.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl.html/main/components/regimes/gr/gr.go |
| gobl-html-regimes-gr-iapr.templ.txt | gobl.html Greek example or IAPR footer component: regimes gr iapr.templ | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl.html/main/components/regimes/gr/iapr.templ |
| gobl-regime-gr-corrections.go.txt | GOBL EL regime source: gr corrections.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/regimes/gr/corrections.go |
| gobl-regime-gr-gr.go.txt | GOBL EL regime source: gr gr.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/regimes/gr/gr.go |
| gobl-regime-gr-scenarios.go.txt | GOBL EL regime source: gr scenarios.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/regimes/gr/scenarios.go |
| gobl-regime-gr-stamps.go.txt | GOBL EL regime source: gr stamps.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/regimes/gr/stamps.go |
| gobl-regime-gr-tax_categories.go.txt | GOBL EL regime source: gr tax categories.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/regimes/gr/tax_categories.go |
| gobl-regime-gr-tax_identity.go.txt | GOBL EL regime source: gr tax identity.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/regimes/gr/tax_identity.go |
| gobl-tax-extensions.go.txt | GOBL tax extensions source: extensions.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/gobl/main/tax/extensions.go |
| invopop-agents-md.txt | Invopop documentation: agents md | as published | 2026-12-31 | https://docs.invopop.com/AGENTS.md |
| invopop-api-access-workspace-fetch.txt | Invopop API reference: access workspace fetch | as published | 2026-12-31 | https://docs.invopop.com/api-ref/access/workspace/fetch.md |
| invopop-api-authentication.txt | Invopop API reference: authentication | as published | 2026-12-31 | https://docs.invopop.com/api-ref/authentication.md |
| invopop-api-glossary.txt | Invopop API reference: glossary | as published | 2026-12-31 | https://docs.invopop.com/api-ref/glossary.md |
| invopop-api-idempotency.txt | Invopop API reference: idempotency | as published | 2026-12-31 | https://docs.invopop.com/api-ref/idempotency.md |
| invopop-api-introduction.txt | Invopop API reference: introduction | as published | 2026-12-31 | https://docs.invopop.com/api-ref/introduction.md |
| invopop-api-silo-entries-create-post.txt | Invopop API reference: silo entries create post | as published | 2026-12-31 | https://docs.invopop.com/api-ref/silo/entries/create-an-entry-post.md |
| invopop-api-silo-entries-create-put.txt | Invopop API reference: silo entries create put | as published | 2026-12-31 | https://docs.invopop.com/api-ref/silo/entries/create-an-entry-put.md |
| invopop-api-silo-entries-fetch.txt | Invopop API reference: silo entries fetch | as published | 2026-12-31 | https://docs.invopop.com/api-ref/silo/entries/fetch-an-entry.md |
| invopop-api-silo-entries-update.txt | Invopop API reference: silo entries update | as published | 2026-12-31 | https://docs.invopop.com/api-ref/silo/entries/update-an-entry.md |
| invopop-api-transform-jobs-create-post.txt | Invopop API reference: transform jobs create post | as published | 2026-12-31 | https://docs.invopop.com/api-ref/transform/jobs/create-a-job-post.md |
| invopop-api-transform-jobs-create-put.txt | Invopop API reference: transform jobs create put | as published | 2026-12-31 | https://docs.invopop.com/api-ref/transform/jobs/create-a-job-put.md |
| invopop-api-transform-jobs-fetch-by-key.txt | Invopop API reference: transform jobs fetch by key | as published | 2026-12-31 | https://docs.invopop.com/api-ref/transform/jobs/fetch-a-job-by-key.md |
| invopop-api-transform-jobs-fetch.txt | Invopop API reference: transform jobs fetch | as published | 2026-12-31 | https://docs.invopop.com/api-ref/transform/jobs/fetch-a-job.md |
| invopop-api-transform-workflows-fetch-all.txt | Invopop API reference: transform workflows fetch all | as published | 2026-12-31 | https://docs.invopop.com/api-ref/transform/workflows/fetch-all-workflows.md |
| invopop-api-versioning.txt | Invopop API reference: versioning | as published | 2026-12-31 | https://docs.invopop.com/api-ref/versioning.md |
| invopop-app-ilyda-greece.txt | Invopop documentation: app ilyda greece | as published | 2026-12-31 | https://docs.invopop.com/apps/ilyda-greece.md |
| invopop-build-with-llms.txt | Invopop documentation: build with llms | as published | 2026-12-31 | https://docs.invopop.com/llms.md |
| invopop-client-go-access_workspace.go.txt | Invopop Go client source: access workspace.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/client.go/main/invopop/access_workspace.go |
| invopop-client-go-errors.go.txt | Invopop Go client source: errors.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/client.go/main/invopop/errors.go |
| invopop-client-go-invopop.go.txt | Invopop Go client source: invopop.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/client.go/main/invopop/invopop.go |
| invopop-client-go-silo_entries.go.txt | Invopop Go client source: silo entries.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/client.go/main/invopop/silo_entries.go |
| invopop-client-go-transform_jobs.go.txt | Invopop Go client source: transform jobs.go | main branch | 2026-12-31 | https://raw.githubusercontent.com/invopop/client.go/main/invopop/transform_jobs.go |
| invopop-compliance-glossary.txt | Invopop documentation: compliance glossary | as published | 2026-12-31 | https://docs.invopop.com/compliance/glossary.md |
| invopop-compliance-greece.txt | Invopop documentation: compliance greece | as published | 2026-12-31 | https://docs.invopop.com/compliance/greece.md |
| invopop-console-doc-states.txt | Invopop documentation: console doc states | as published | 2026-12-31 | https://docs.invopop.com/console/doc-states.md |
| invopop-console-workflow-conditions.txt | Invopop documentation: console workflow conditions | as published | 2026-12-31 | https://docs.invopop.com/console/workflow-conditions.md |
| invopop-console-workflow-history.txt | Invopop documentation: console workflow history | as published | 2026-12-31 | https://docs.invopop.com/console/workflow-history.md |
| invopop-console-workflow-run.txt | Invopop documentation: console workflow run | as published | 2026-12-31 | https://docs.invopop.com/console/workflow-run.md |
| invopop-docs-asset-pdf-greece-gr-transcription.txt | Invopop sample Greek PDF, transcription of the image: pdf greece gr transcription | as published | 2026-12-31 | https://raw.githubusercontent.com/invopop/docs.invopop.com/main/assets/guides/pdf-greece-gr.png |
| invopop-docs-llms-index.txt | Invopop documentation: docs llms index | as published | 2026-12-31 | https://docs.invopop.com/llms.txt |
| invopop-faq-greece.txt | Invopop documentation: faq greece | as published | 2026-12-31 | https://docs.invopop.com/faq/greece.md |
| invopop-guide-gr-iapr-issuing.txt | Invopop documentation: guide gr iapr issuing | as published | 2026-12-31 | https://docs.invopop.com/guides/gr-iapr.md |
| invopop-guide-gr-iapr-supplier.txt | Invopop documentation: guide gr iapr supplier | as published | 2026-12-31 | https://docs.invopop.com/guides/gr-iapr-supplier.md |
| invopop-guide-webhooks.txt | Invopop documentation: guide webhooks | as published | 2026-12-31 | https://docs.invopop.com/guides/webhooks.md |
| invopop-openapi-ilyda_v1.yaml.txt | Invopop OpenAPI definition: ilyda v1.yaml | as published | 2026-12-31 | https://docs.invopop.com/openapi/apps/ilyda_v1.yaml |
| invopop-openapi-silo_v1.yaml.txt | Invopop OpenAPI definition: silo v1.yaml | as published | 2026-12-31 | https://docs.invopop.com/openapi/silo_v1.yaml |
| invopop-openapi-transform_v1.yaml.txt | Invopop OpenAPI definition: transform v1.yaml | as published | 2026-12-31 | https://docs.invopop.com/openapi/transform_v1.yaml |
| invopop-openapi-utils_v1.yaml.txt | Invopop OpenAPI definition: utils v1.yaml | as published | 2026-12-31 | https://docs.invopop.com/openapi/utils_v1.yaml |
| invopop-quickstart.txt | Invopop documentation: quickstart | as published | 2026-12-31 | https://docs.invopop.com/get-started/quickstart.md |
| invopop-workspace-sandbox-to-live.txt | Invopop documentation: workspace sandbox to live | as published | 2026-12-31 | https://docs.invopop.com/workspace/sandbox-to-live.md |
| stubs/cancel-invoice-response.xml | firebed/aade-mydata sample myDATA answer: cancel invoice response | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/stubs/cancel-invoice-response.xml |
| stubs/request-doc-response.xml | firebed/aade-mydata sample myDATA answer: request doc response | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/stubs/request-doc-response.xml |
| stubs/requested-doc-with-continuation-token.xml | firebed/aade-mydata sample myDATA answer: requested doc with continuation token | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/stubs/requested-doc-with-continuation-token.xml |
| stubs/requested-doc-with-unknown-types.xml | firebed/aade-mydata sample myDATA answer: requested doc with unknown types | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/stubs/requested-doc-with-unknown-types.xml |
| stubs/response-doc-duplicate.xml | firebed/aade-mydata sample myDATA answer: response doc duplicate | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/stubs/response-doc-duplicate.xml |
| stubs/response-doc-with-errors.xml | firebed/aade-mydata sample myDATA answer: response doc with errors | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/stubs/response-doc-with-errors.xml |
| stubs/response-doc-with-reception-emails.xml | firebed/aade-mydata sample myDATA answer: response doc with reception emails | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/stubs/response-doc-with-reception-emails.xml |
| stubs/send-invoices-multiple-responses.xml | firebed/aade-mydata sample myDATA answer: send invoices multiple responses | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/stubs/send-invoices-multiple-responses.xml |
| stubs/send-invoices-provider-response.xml | firebed/aade-mydata sample myDATA answer: send invoices provider response | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/stubs/send-invoices-provider-response.xml |
| stubs/send-invoices-single-response.xml | firebed/aade-mydata sample myDATA answer: send invoices single response | 6.x branch | 2026-12-31 | https://raw.githubusercontent.com/firebed/aade-mydata/6.x/stubs/send-invoices-single-response.xml |
| TransportTypes-v2.0.2.xsd | AADE myDATA transport types schema (`ResponseDoc`, `RequestedDoc`), mirror copy of AADE's file | myDATA v2.0.2 | 2026-12-31 | https://github.com/firebed/aade-mydata/tree/6.x/xsd |
| paymentMethods-v2.0.2.xsd | AADE myDATA payment methods schema, mirror copy of AADE's file | myDATA v2.0.2 | 2026-12-31 | https://github.com/firebed/aade-mydata/tree/6.x/xsd |
| requestedInvoicesDoc-v2.0.2.xsd | AADE myDATA requested documents schema (`RequestedDoc`), mirror copy of AADE's file | myDATA v2.0.2 | 2026-12-31 | https://github.com/firebed/aade-mydata/tree/6.x/xsd |
| response-v2.0.2.xsd | AADE myDATA response schema (`ResponseDoc`), mirror copy of AADE's file | myDATA v2.0.2 | 2026-12-31 | https://github.com/firebed/aade-mydata/tree/6.x/xsd |
| incomeClassification-v2.0.2.xsd | AADE myDATA income classification schema (`IncomeClassificationsDoc`), mirror copy of AADE's file | myDATA v2.0.2 | 2026-12-31 | https://github.com/firebed/aade-mydata/tree/6.x/xsd |
| expensesClassification-v2.0.2.xsd | AADE myDATA expenses classification schema (`ExpensesClassificationsDoc`), mirror copy of AADE's file | myDATA v2.0.2 | 2026-12-31 | https://github.com/firebed/aade-mydata/tree/6.x/xsd |

What these settle:

- The Invopop calls: the workspace check, the workflow list, `PUT /silo/v1/entries/{id}`, `PUT /transform/v1/jobs/{id}`, reading the job until `completed_at`, the 409 and 422 answers, and the `iapr-mark`, `iapr-uid`, `iapr-hash`, `iapr-qr` and `iapr-provider` stamps the IAPR workflow returns.
- The GOBL document: the `EL` regime, the `gr-mydata-v1` addon, its tags, invoice type, VAT rate, exemption, income classification, payment means and branch extensions, and the `iapr-mark` stamp a credit note cites.
- The myDATA ERP channel: `aade-user-id` and `ocp-apim-subscription-key` headers, `https://mydataapidev.aade.gr/` for tests and `https://mydatapi.aade.gr/myDATA/` for live, `SendIncomeClassification`, `SendExpensesClassification` with `transactionMode` 1 to refuse an invoice, and `RequestDocs` with its continuation keys.

## Test samples

AADE's own sample InvoicesDoc files are on aade.gr, which answers automated downloads with HTTP 403, so none could be added. The myDATA answers in `ArgoBooks.Tests/Fixtures/EInvoicing/Greece/MyData/` are the firebed/aade-mydata stubs listed above, which copy the answers AADE's documentation shows: `request-doc-response.xml` is the RequestDocs answer the reader and end-to-end tests read, `requested-doc-with-continuation-token.xml` the paged answer, and `response-doc-duplicate.xml`, `response-doc-with-errors.xml` and `send-invoices-single-response.xml` the ResponseDoc answers, read on 2026-12-31. The first invoice in `request-doc-response.xml` states a gross value of 6000.00 where its net 5000.00, VAT 1200.00, withheld 100.00, fees 50.00, stamp duty 10.00 and deductions 40.00 give 6120.00, so the tests check each figure as the file gives it.
