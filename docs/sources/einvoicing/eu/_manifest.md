# EN 16931 and Peppol code list sources

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| cen-en16931-ubl-codes-1.3.17.sch | CEN/TC 434 EN 16931 validation artefacts, UBL code list Schematron (BR-CL rules) | validation-1.3.17, released 2026-10-12 | 2026-12-31 | https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/download/validation-1.3.17/en16931-ubl-1.3.17.zip |
| peppol-bis3-codelist-vatex.txt | OpenPeppol, Peppol BIS Billing 3.0 code list: VATEX (names and descriptions of each code) | May 2026 release | 2026-12-31 | https://docs.peppol.eu/poacc/billing/3.0/codelist/vatex/ |
| peppol-bis3-codelist-unece-rec20.txt | OpenPeppol, Peppol BIS Billing 3.0 code list: UN/ECE Recommendation 20 with Rec 21 (unit codes and names) | May 2026 release | 2026-12-31 | https://docs.peppol.eu/poacc/billing/3.0/codelist/UNECERec20/ |

What each file settles:

- BR-CL-17 and BR-CL-18 in the Schematron are the closed list of VAT category codes (UNCL5305): AE, L, M, E, S, Z, G, O, K, B.
- BR-CL-22 is the closed list of VATEX codes the app accepts, including VATEX-EU-135-1, the only article 135 code.
- BR-CL-23 is the closed list of unit codes, which the app's unit code list is checked against.
- The two Peppol pages give the plain names shown in the tax code window and the product window's unit code picker.
# Manifest: EN 16931 and Peppol BIS Billing 3.0

Sources for the core e-invoice checks in `ArgoBooks.Core/EInvoicing/Checks/` (`En16931Rules.cs`, `PeppolRules.cs`, `EInvoiceCodeLists.cs`, `EInvoiceRuleTexts.cs`) and for the UBL and CII writers and readers in `ArgoBooks.Core/EInvoicing/Syntax/`. Each file is the Schematron as published, saved unchanged. The rule wording shown to users comes from the `assert` texts in these files.

| File | Title | Version | URL | Read |
|---|---|---|---|---|
| cen-en16931-1.3.17-abstract-model.sch | CEN/TC 434 EN 16931 validation artefacts, abstract business rules (BR, BR-CO, BR-S..BR-O) | 1.3.17 | https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/download/validation-1.3.17/en16931-ubl-1.3.17.zip | 2026-12-31 |
| cen-en16931-1.3.17-abstract-syntax.sch | EN 16931 abstract syntax rules | 1.3.17 | https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/download/validation-1.3.17/en16931-ubl-1.3.17.zip | 2026-12-31 |
| cen-en16931-1.3.17-ubl-model.sch | EN 16931 business rules bound to UBL 2.1 | 1.3.17 | https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/download/validation-1.3.17/en16931-ubl-1.3.17.zip | 2026-12-31 |
| cen-en16931-1.3.17-ubl-syntax.sch | EN 16931 UBL syntax rules | 1.3.17 | https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/download/validation-1.3.17/en16931-ubl-1.3.17.zip | 2026-12-31 |
| cen-en16931-1.3.17-ubl-codes.sch | EN 16931 code lists (BR-CL) for UBL | 1.3.17 | https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/download/validation-1.3.17/en16931-ubl-1.3.17.zip | 2026-12-31 |
| cen-en16931-1.3.17-cii-model.sch | EN 16931 business rules bound to UN/CEFACT CII D16B | 1.3.17 | https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/download/validation-1.3.17/en16931-cii-1.3.17.zip | 2026-12-31 |
| cen-en16931-1.3.17-cii-syntax.sch | EN 16931 CII syntax rules | 1.3.17 | https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/download/validation-1.3.17/en16931-cii-1.3.17.zip | 2026-12-31 |
| cen-en16931-1.3.17-cii-codes.sch | EN 16931 code lists (BR-CL) for CII | 1.3.17 | https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/download/validation-1.3.17/en16931-cii-1.3.17.zip | 2026-12-31 |
| peppol-bis-billing-3.0.22-ubl.sch | Peppol BIS Billing 3.0 rules (PEPPOL-EN16931-R, PEPPOL-COMMON, national rules) | 3.0.22 | https://docs.peppol.eu/poacc/billing/3.0/files/PEPPOL-EN16931-UBL.sch | 2026-12-31 |

## Test samples

The files in `ArgoBooks.Tests/Fixtures/EInvoicing/Cen/` are the `examples` folders of the two 1.3.17 archives above. The files in `ArgoBooks.Tests/Fixtures/EInvoicing/Peppol/` are from https://github.com/OpenPEPPOL/peppol-bis-invoice-3/tree/master/rules/examples, read on 2026-12-31.
