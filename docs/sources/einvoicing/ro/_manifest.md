# Romania e-invoice sources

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
