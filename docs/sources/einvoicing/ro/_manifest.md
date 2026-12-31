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
