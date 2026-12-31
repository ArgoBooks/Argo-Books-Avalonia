# Slovakia e-invoice sources

The saved copies are in `C:\Users\evand\Desktop\Tax sources\E-invoicing sources\sk\`, not in git. Read `docs/sources/einvoicing/sk/` in the paths below as that folder, and copy this manifest there again when you change it.

Slovakia has no national CIUS: e-invoices are Peppol BIS Billing 3.0, so the Peppol code lists decide the category and VATEX values.

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| peppol-bis3-codelist-UNCL5305.txt | OpenPeppol, Peppol BIS Billing 3.0, code list "Duty or tax or fee category code (Subset of UNCL5305)" | May 2026 release | 2026-12-31 | https://docs.peppol.eu/poacc/billing/3.0/codelist/UNCL5305/ |
| peppol-bis3-codelist-vatex.txt | OpenPeppol, Peppol BIS Billing 3.0, VATEX exemption reason code list | May 2026 release | 2026-12-31 | https://docs.peppol.eu/poacc/billing/3.0/codelist/vatex/ |
| peppol-bis3-release-notes.txt | OpenPeppol, release notes for Peppol BIS Billing 3.0 | Up to 3.0.22-hotfix of 2026-10-28 (EN 16931 artefacts 1.3.16) | 2026-12-31 | https://docs.peppol.eu/poacc/billing/3.0/release-notes/ |
| peppol-sk-solution-architecture-v1.2.2.txt | OpenPeppol, Slovakia Solution Reference Architecture | V1.2.2, final, 2026-12-11 | 2026-12-31 | https://openpeppol.atlassian.net/wiki/download/attachments/5845811201/Slovakia%20-%20Solution%20Architecture%20v1.2.2.pdf |
| b2brouter-developer-guides.txt | B2Brouter developer documentation: environments, sandbox, errors, transactions, sending, receiving, downloads and the Slovakia guide | As published 2026-12-31 | 2026-12-31 | https://docs.b2brouter.net/_llms-txt/developers.txt |
| b2brouter-api-import-invoice.txt | B2Brouter API reference, Import an invoice from a file | API version 2026-06-26 | 2026-12-31 | https://b2brouter.readme.io/reference/import-invoice.md |
| b2brouter-api-send-invoice.txt | B2Brouter API reference, Send invoice | API version 2026-06-26 | 2026-12-31 | https://b2brouter.readme.io/reference/send-invoice.md |
| b2brouter-api-get-invoice.txt | B2Brouter API reference, Get an invoice | API version 2026-06-26 | 2026-12-31 | https://b2brouter.readme.io/reference/get-invoice.md |
| b2brouter-api-get-invoices.txt | B2Brouter API reference, List of invoices | API version 2026-06-26 | 2026-12-31 | https://b2brouter.readme.io/reference/get-invoices.md |
| b2brouter-api-get-invoice-states.txt | B2Brouter API reference, List of available invoice status | API version 2026-06-26 | 2026-12-31 | https://b2brouter.readme.io/reference/get-invoice-states.md |
| b2brouter-api-get-invoice-with-document-type.txt | B2Brouter API reference, Get an invoice with a specific document type | API version 2026-06-26 | 2026-12-31 | https://b2brouter.readme.io/reference/get-invoice-with-document-type.md |
| b2brouter-api-delete-invoice.txt | B2Brouter API reference, Delete an invoice | API version 2026-06-26 | 2026-12-31 | https://b2brouter.readme.io/reference/delete-invoice.md |
| b2brouter-api-mark-as-invoice.txt | B2Brouter API reference, Switch invoice state | API version 2026-06-26 | 2026-12-31 | https://b2brouter.readme.io/reference/mark-as-invoice.md |
| b2brouter-api-ack-invoice.txt | B2Brouter API reference, Mark an invoice as acknowledged | API version 2026-06-26 | 2026-12-31 | https://b2brouter.readme.io/reference/ack-invoice.md |
| b2brouter-api-get-accounts.txt | B2Brouter API reference, List accounts | API version 2026-06-26 | 2026-12-31 | https://b2brouter.readme.io/reference/get-accounts.md |
| b2brouter-api-get-account.txt | B2Brouter API reference, Get an account | API version 2026-06-26 | 2026-12-31 | https://b2brouter.readme.io/reference/get-account.md |
| b2brouter-api-get-tax-report.txt | B2Brouter API reference, Get a tax report | API version 2026-06-26 | 2026-12-31 | https://b2brouter.readme.io/reference/get-tax-report.md |

What each file settles:

- The category list allows AE, B, E, G, K, L, M, O, S and Z. Z means "zero rated goods", a rate of 0 percent.
- The VATEX list holds VATEX-EU-132, VATEX-EU-132-1I, VATEX-EU-135-1, VATEX-EU-IC, VATEX-EU-G, VATEX-EU-AE and VATEX-EU-O.
- The release notes show the only Slovak additions: scheme 0245 for the DIČ, and invoice type 384 between two Slovak parties.

The VAT Act already saved on disk (`Tax sources/Sales tax sources/SK/zz-222-2004-20270101.txt`, version in force from 1.1.2027) gave § 27 (only the rates 23, 19 and 5 percent, so no domestic zero rate), § 74(1)(h) (an exemption is shown by the legal reference or the words "dodanie je oslobodené od dane"), § 29 (health care, which spans Directive 2006/112/EC art. 132(1)(b), (c), (d), (e) and (p)), § 31 (education, art. 132(1)(i)), § 37, § 38 and § 39.

## Printed copy (P14)

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| zz-222-2004-20270101-par-71-74.txt | Zákon č. 222/2004 Z. z. o dani z pridanej hodnoty, § 71 to § 74 (excerpt) | Časová verzia účinná od 1.1.2027 | 2026-12-31 | https://www.slov-lex.sk/static/pdf/2004/222/ZZ_2004_222_20270101.pdf |

What it settles: § 74 lists what an invoice holds and asks for no system mark or code on a copy given to the customer, so a Slovak invoice prints as before; § 71 ods. 2 treats a document that changes an invoice and refers to it specifically and clearly as an invoice, which the printed corrective document does by citing the invoice it corrects.

What the Solution Architecture and the B2Brouter texts settle:

- Every Slovak participant is addressed as 0245 and its ten-digit DIČ (SA section 9). B2Brouter adds that the ten digits of an IČ DPH are the DIČ, and that 9950 (the IČ DPH) is not a valid Peppol identifier in Slovakia.
- The invoice UUID is a version 5 UUID of BT-34's scheme, BT-34, BT-3, BT-1 and BT-2 (YYYY-MM-DD) joined with single spaces, under the namespace e0bc4ac8-b025-46e5-a76d-0c893fc3027e. The SA's example: "0088 5060012349998 380 33445566 2026-01-13" gives 1780de4f-a87c-50cc-9d8a-f982abe36912 (SA section 9.2.3, ID-BDID-01). It is not written in the invoice.
- The sandbox and live systems share https://api.b2brouter.net and the key decides which one answers: test_ keys reach the sandbox, prod_ keys or keys without a prefix are live, stag_ keys go to https://api-staging.b2brouter.net. Every call carries X-B2B-API-Key and X-B2B-API-Version.
- The issued invoice states: new, sending, sent (the buyer's access point has it), registered (it confirmed the delivery), refused (the buyer refused it) and error. A buyer that isn't on Peppol gives error with PEPPOL_NO_RECEIVER in the sandbox.
- The sandbox test buyers: 0245:2099999902 (registered, TDD registered), 0245:2099999803 (TDD refused, rule ibr-tdd-01), 0245:2099999704 (invoice refused), 0245:2099999605 (TDD error SK_C5_UNREACHABLE), and the GLN buyers 9508397101047, 9506215594996 and 9500047420799 for registered, refused and no receiver.
- Importing with send_after_import=false and listing, reading, downloading the original, acknowledging and changing a state cost no transaction; sending does.
- B2Brouter makes the Tax Data Document only after the Peppol send succeeds, and lists its id in tax_report_ids. Type 384 and wholly exempt invoices have none.
