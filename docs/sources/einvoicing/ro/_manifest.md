# Romania e-invoice sources

The saved copies are in `C:\Users\evand\Desktop\Tax sources\E-invoicing sources\ro\`, not in git. Read `docs/sources/einvoicing/ro/` in the paths below as that folder, and copy this manifest there again when you change it.

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| mf-ghid-coduri-facturi-v2.9.txt | Ministerul Finanțelor, Ghid de utilizare a codurilor dedicate tipurilor de facturi, a diverselor categorii de TVA, precum și a altor reguli, în sistemul național privind factura electronică RO e-Factura, text extracted with pdftotext | v2.9 (no date printed; its examples are dated November 2024) | 2026-12-31 | https://static.anaf.ro/static/10/Anaf/Informatii_R/Ghid%20cod%20facturi_final%20v2.9.pdf |
| omf-1366-2021-cius-ro.txt | Ordinul ministrului finanțelor nr. 1366/2021, RO_CIUS technical specifications and national rules | 5 noiembrie 2021 | 2026-12-31 | https://static.anaf.ro/static/10/Anaf/legislatie/OMF_1366_2021.pdf |
| omf-4092-2022-cius-ro-1.0.1.txt | Ordinul ministrului finanțelor nr. 4092/2022, amending RO_CIUS (version 1.0.1) | 14 noiembrie 2022 | 2026-12-31 | https://static.anaf.ro/static/10/Anaf/legislatie/OMF_4092_2022.pdf |

What each file settles:

- The guide, section 3.4: category O "este utilizat exclusiv de către persoane impozabile neînregistrate în scopuri de TVA" (used only by taxable persons not registered for VAT), with VATEX-EU-O in BT-121. This settled the art. 310 small enterprise code as O.
- The guide, section 3.2: category E covers exempt supplies and also amounts outside the tax base or the scope of VAT (penalties, late interest, deposit guarantees), with BT-120 or BT-121. Section 3.3: AE with "taxare inversă" or VATEX-EU-AE.
- The two orders set the BR-RO rules. None of them restricts the VAT category list beyond EN 16931, so K and G stay available.

The Fiscal Code already saved on disk (`Tax sources/Sales tax sources/RO/Cod_fiscal_norme_2023.txt`) gave art. 292(1)(a) (hospital and medical care, Directive 2006/112/EC art. 132(1)(b)), art. 292(1)(f) (education, art. 132(1)(i)), art. 292(2)(a), (b), (e) and (f) (finance, insurance, letting, buildings and land) and art. 294 (exports and intra-Community supplies).

The Ministry of Finance technical page (mfinante.gov.ro/ro/web/efactura/informatii-tehnice) reset the connection from this machine, so the CIUS-RO schematron package itself was not read.
# E-invoicing sources: Romania

## Ordonanţa de urgenţă a Guvernului nr. 89 din 23 decembrie 2025 (Monitorul Oficial nr. 1.203 din 24 decembrie 2025)
- URL: https://static.anaf.ro/static/10/Anaf/legislatie/OUG_89_2025.pdf
- Date read: 2026-12-31
- Relied on for: RO e-Factura upload deadline of 5 working days from the issue date, and no later than 5 working days from the issue deadline in Fiscal Code art. 319(16), for B2B (OUG 120/2021 art. 10(7)) and B2C (new art. 10^1(2^1)), in force 1 January 2026. The ordinance amends OUG 120/2021; it does not amend art. 319(16) itself, it only refers to it.
- Saved as: oug-89-2025.txt
- Key text: "(7) Termenul-limită pentru transmiterea facturilor în sistemul naţional privind factura electronică RO eFactura este de 5 zile lucrătoare de la data emiterii facturii, dar nu mai târziu de 5 zile lucrătoare de la data-limită pentru emiterea facturii prevăzută la art. 319 alin. (16) din Legea nr. 227/2015" (Art. X pct. 2); "Prevederile art. X pct. 1 - 3, art. XII şi art. XIII intră în vigoare la data de 1 ianuarie 2026." (Art. XIV (1))
# Manifest: Romania CIUS-RO

Sources for the CIUS-RO checks in `ArgoBooks.Core/EInvoicing/Checks/NationalRules.cs` (`CiusRoRules`, BR-RO rules) and the CIUS-RO specification identifier in `EInvoiceProfile.cs`. Each PDF was converted to text and saved unchanged.

| File | Title | Version | URL | Read |
|---|---|---|---|---|
| omf-4092-2022-cius-ro-1.0.1.txt | Ordinul ministrului finanțelor nr. 4.092/2022, Anexa: specificația CIUS-RO and the national business rules BR-RO | CIUS-RO 1.0.1 | https://static.anaf.ro/static/10/Anaf/legislatie/OMF_4092_2022.pdf | 2026-12-31 |
| anaf-ghid-cod-facturi-v2.9.txt | Ministerul Finanțelor, Ghid de utilizare a codurilor dedicate tipurilor de facturi, a diverselor categorii de TVA, precum și a altor reguli, în sistemul național privind factura electronică RO e-Factura | 2.9 | https://static.anaf.ro/static/10/Anaf/Informatii_R/Ghid%20cod%20facturi_final%20v2.9.pdf | 2026-12-31 |

# Romania: ANAF transport, lookup and consumers

Sources for `ArgoBooks.Core/EInvoicing/Countries/Romania/` (the ANAF client, routes, CUI lookup and the thirteen zero buyer code).

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| anaf-url-efactura.txt | ANAF, Servicii WEB sincron: e-Factura upload, stareMesaj, listaMesajeFactura and descarcare on the certificate host, production and test | page as served | 2026-12-31 | https://static.anaf.ro/static/10/Anaf/Informatii_R/Servicii_web/url_eFactura.html |
| anaf-servicii-sincron.txt | ANAF, Servicii WEB sincron: index of the public services, with PlatitorTvaRest v9 and the RO e-Factura register | page as served | 2026-12-31 | https://static.anaf.ro/static/10/Anaf/Informatii_R/Servicii_web/servicii_sincron.html |
| anaf-doc-ws-v9-platitortva.txt | ANAF, Serviciu web pentru verificarea contribuabililor (PlatitorTvaRest v9): request, limits and response fields | published 04.02.2025 | 2026-12-31 | https://static.anaf.ro/static/10/Anaf/Informatii_R/Servicii_web/doc_WS_V9.txt |
| l-88-2026.txt | Legea nr. 88/2026, art. III pct. 1, rewriting OUG 120/2021 art. 10^1(3) and (4), text extracted with pdftotext | 2026 | 2026-12-31 | https://static.anaf.ro/static/10/Anaf/legislatie/L_88_2026.pdf |

What each file settles:

- The URL page gives the certificate host `https://webserviceapl.anaf.ro/{prod|test}/FCTEL/rest/` and its four calls. Argo's live route uses it with the business's qualified certificate.
- The v9 document gives the lookup request (a JSON list of `cui` and `data`, at most 100 codes, 1 request a second) and the `date_generale`, `inregistrare_scop_Tva` and `adresa_sediu_social` fields the customer lookup reads.
- Law 88/2026: "Dacă beneficiarul, persoană fizică, nu se identifică prin niciun cod de identificare fiscală, facturile se emit utilizând un cod format din 13 cifre de zero în locul codului de identificare fiscală al beneficiarului."

Not reached from this machine: the Ministry of Finance e-Factura pages (mfinante.gov.ro reset the connection), so the official swagger files and the CIUS-RO schematron package were not read. The parameters of `upload` and `uploadb2c` (`standard`, `cif`, `extern`), the `validare/{FACT1|FCN}` validator, the answers of `upload`, `stareMesaj`, `listaMesajeFactura` and `descarcare`, and the call limits come from the research notes, which cite the anafpy reference (https://anafpy.readthedocs.io/en/latest/anaf-reference/efactura/api/) as a secondary source quoting the Ministry's swagger. The tests replay those documented answers. The CIUS-RO checks Argo adds rest on the two orders and the code guide above.

## Printed copy (P14)

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| cod-fiscal-art-319.txt | Legea nr. 227/2015 privind Codul fiscal, art. 319 Facturarea (excerpt of the ANAF annotated edition) | Last updated by Legea nr. 204/2026 | 2026-12-31 | https://static.anaf.ro/static/10/Anaf/legislatie/Cod_fiscal_norme_2023.htm |

What it settles: art. 319 lists the content of an invoice and asks for no e-Factura mark on a copy given to the customer (between Romanian businesses the invoice is the XML sent through RO e-Factura, alin. (1^1)). A Romanian invoice prints as before; a printed corrective document refers to the invoice it corrects and what it changes (art. 319 alin. (2), and alin. (21) e) for a simplified invoice).

## Test samples

The files in `ArgoBooks.Tests/Fixtures/EInvoicing/Romania/` are the Ministry of Finance's CIUS-RO UBL examples, eInvoice_ex.xml and creditNote_ex.xml, unchanged from exemple_Invoice_CreditNote.zip ("Exemple pentru factura electronică si nota de creditare, sintaxa UBL - actualizat la data de 21.10.2022", licensed under EUPL 1.2), https://mfinante.gov.ro/static/10/eFactura/exemple_Invoice_CreditNote.zip, read on 2026-12-31 from the Internet Archive's copy of 2026-09-03 (https://web.archive.org/web/20260903075903id_/https://mfinante.gov.ro/static/10/eFactura/exemple_Invoice_CreditNote.zip), since mfinante.gov.ro reset the connection. The invoice uses the 2022 rates (5, 9 and 19 %) and line charges with negative amounts; the credit note is in SEK with its VAT also given in RON. The Ministry's CII examples (eFactura_CII_exempleXML.zip, 12.11.2021) are the CEN examples with the CIUS-RO identifier put in, which `Cen/` already holds, so they are not copied.
