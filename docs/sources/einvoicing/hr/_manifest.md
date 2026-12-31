# Croatia e-invoice sources

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| hr-cius-spec-1.8-2026-03-12.txt | Ministarstvo financija, Specifikacija osnovne uporabe eRačuna s proširenjima (HR-CIUS with extensions), text extracted with pdftotext | Verzija 1.8, 12. 3. 2026 | 2026-12-31 | https://porezna.gov.hr/fiskalizacija/api/dokumenti/196 |
| hr-cius-spec-1.8-table-hr-tb-2.txt | Same document, PDF pages 131 and 132 (table HR-TB-2, "Tablica 56 HR oznaka kategorije PDV-a") extracted in reading order, because the layout text scrambles that table | Verzija 1.8 | 2026-12-31 | https://porezna.gov.hr/fiskalizacija/api/dokumenti/196 |
| HR-CIUS-EXT-EN16931-UBL-21122026.sch | Porezna uprava, HR UBL Schematron, main rules | HRUBLSchematron-21122026, for use from 1. 1. 2027 | 2026-12-31 | https://porezna.gov.hr/fiskalizacija/api/dokumenti/225 |
| HR-CIUS-EXT-EN16931-UBL-codes-21122026.sch | Same package, code list rules | HRUBLSchematron-21122026 | 2026-12-31 | https://porezna.gov.hr/fiskalizacija/api/dokumenti/225 |
| example-*.xml | Porezna uprava, Primjeri eRačuna (official example invoices): nije u sustavu PDV, neoporezivi račun, oslobođeno PDV, PDV0, PDV5, prijenos porezne obveze, PDV25 i neoporeziva naknada | Archive dated 11. 12. 2025 | 2026-12-31 | https://porezna.gov.hr/fiskalizacija/api/dokumenti/158 |

What each file settles for `hrCategoryName` (HR-BT-12) and the category:

- Table HR-TB-2 is the closed list of names: HR:PDV25, HR:PDV13 and HR:PDV5 (category S), HR:Z, HR:K, HR:G, HR:AE, HR:E, HR:O, and HR:POVNAK, HR:PP, HR:PPMV and HR:N (EN category E, HR category O, for items outside the tax base listed beside taxed ones). Rule HR-BR-CL-1 in the code list schematron accepts exactly these values.
- Rule HR-BR-16 makes the name mandatory on E and O lines only. Every official example also carries one on S, Z and AE lines, and no rule ties the name to the rate.
- Rule HR-BR-36: an E or O line needs a reason text (HR-BT-13) or a VATEX code (HR-BT-14).
- The example for a seller outside the VAT system (tax scheme FRE) uses category E with HR:E and a reason text, which settled the article 90 small taxpayer code. The example "neoporezivi račun" uses O with HR:O for an invoice wholly outside VAT.

The VAT Act already saved on disk (`Tax sources/Sales tax sources/HR/zpdv.txt`) gave article 39(1) points b), c), i) and j), which match Directive 2006/112/EC art. 132(1)(b), (c), (i) and (j), and article 40(1) for finance, insurance, land and letting.
