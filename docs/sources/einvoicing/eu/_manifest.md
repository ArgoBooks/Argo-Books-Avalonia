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
