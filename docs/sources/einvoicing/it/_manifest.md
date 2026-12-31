# Italy e-invoice sources

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| allegato-a-specifiche-tecniche-v1.10.txt | Agenzia delle Entrate, Allegato A, Specifiche tecniche (FatturaPA), text extracted with pdftotext from the copy saved at `Tax sources/Sales tax sources/IT/AdE-fattura-elettronica-Allegato-A-specifiche-tecniche-v1.10-2026-11.pdf` | Versione 1.10 of 2026-11-20 (files replaced 2026-11-24), usable from 2027-01-11 | 2026-12-31 | https://www.agenziaentrate.gov.it/portale/documents/d/guest/allegato-a-specifiche-tecniche-vers-1-10_ |
| Schema_VFPR12_v1.2.4.xsd | Agenzia delle Entrate, FatturaPA ordinary invoice schema (type `NaturaType`, `RegimeFiscaleType`) | version="1.2.4", file of 2026-11-24 | 2026-12-31 | https://www.agenziaentrate.gov.it/portale/documents/d/guest/schema_vfpr12_v1-2-4_24112026 |
| guida-compilazione-FE-esterometro-v1.9-2024-03-05.txt | Agenzia delle Entrate, Guida alla compilazione delle fatture elettroniche e dell'esterometro, text extracted with pdftotext | Versione 1.9 of 2024-03-05 (still cites DPR 633/1972) | 2026-12-31 | https://www.agenziaentrate.gov.it/portale/documents/20143/451259/Guida_compilazione-FE-Esterometro-V1.9_2024-03-05.pdf/67fe4c2d-1174-e8de-f1ee-cea77b7f5203 |

What each file settles for `italyNatura`:

- The schema's `NaturaType` and the specification (sections 2.2.1 and 2.2.2) are the closed list: N1 (art. 29 D.Lgs. 10/2026), N2.1 (art. 2 c.1, art. 15, arts 17 to 20, art. 22), N2.2, N3.1 to N3.6, N4, N5, N6.1 to N6.9 and N7. The generic N2, N3 and N6 are still in the schema but rejected with error 00445.
- The specification says a line with Natura has rate 0 (errors 00400 and 00401), that `RiferimentoNormativo` holds up to 100 characters, and that N3.5 needs a valid dichiarazione d'intento (error 00477).
- The specification's RF19 entry is "Regime forfetario (Artt. 232-243, D.Lgs. 117/2026)".
- The guide ("Corretto utilizzo dei codici natura IVA") gives the use of each code: N2.1 for lack of territoriality, N2.2 for other non-subject operations and for the forfettario or vantaggio regime, N3.2 for intra-EU supplies, N6.3 for construction subcontracting (art. 17 c.6 a), N6.7 for cleaning, demolition, installation and completion services relating to buildings (art. 17 c.6 a-ter), and N6.9 for reverse charge cases not listed in the other N6 codes, never for services to an EU business.

The Testo unico IVA already saved on disk (`Tax sources/Sales tax sources/IT/DLgs-10-2026-Testo-unico-IVA-normattiva.txt`, D.Lgs. 10/2026, Normattiva update of 2026-12-07) gave art. 1 (taxable operations), art. 29 (exclusions from the taxable base) and art. 64 c.6 a) and c), which carry the DPR 633/1972 art. 17 c.6 a) and a-ter) cases the guide describes.
