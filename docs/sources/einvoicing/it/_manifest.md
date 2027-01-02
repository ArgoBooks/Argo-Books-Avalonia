# Italy e-invoice sources

The saved copies are in `C:\Users\evand\Desktop\Tax sources\E-invoicing sources\it\`, not in git. Read `docs/sources/einvoicing/it/` in the paths below as that folder, and copy this manifest there again when you change it.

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
# E-invoicing sources: Italy

## Agenzia delle Entrate, Circolare n. 13/E del 2 luglio 2018: Ulteriori chiarimenti in tema di fatturazione elettronica
- URL: https://www.agenziaentrate.gov.it/portale/documents/20143/297470/Circolare+n+13+del+02+luglio+2018_Circolare_13_02072018.pdf/da0b0db7-64eb-ac7b-c925-4fdbc776279d
- Date read: 2026-12-31
- Relied on for: an invoice rejected by SdI (ricevuta di scarto) counts as not issued and is resent within 5 days of the rejection notice with the original number and date; if that is impossible, a new number and date linked to the rejected one, or a sezionale number such as "1/R" (par. 1.6). The circular says "ricevuta di scarto"; the code NS is not in this text.
- Saved as: circolare-13e-2018.txt
- Key text: "la fattura elettronica, relativa al file scartato dal SdI, vada preferibilmente emessa (ossia nuovamente inviata tramite SdI entro cinque giorni dalla notifica di scarto) con la data ed il numero del documento originario." (par. 1.6)

## P6: FatturaPA files, SdI receipts and the PEC channel

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| allegato-a-specifiche-tecniche-v1.10.txt | Allegato A, as above | Versione 1.10 | 2026-12-31 | as above |
| ade-imposta-di-bollo-fatture-elettroniche-2026-06.txt | Agenzia delle Entrate, L'imposta di bollo sulle fatture elettroniche, text extracted with pdftotext | Giugno 2026 | 2026-12-31 | https://www.agenziaentrate.gov.it/portale/documents/d/guest/l-imposta_di_bollo_sulle_fatture_elettroniche |
| (test fixture) ITHVQWPH73P42H501Y_00023.xml, _X0024.xml, Hash_00022/23/24.txt, _00022_RC/NS/MC/MT_001.xml | Agenzia delle Entrate, Esempi di fattura, hash e ricevute | Samples of 2018 | 2026-12-31 | https://www.agenziaentrate.gov.it/portale/web/guest/esempi-fattura-hash-e-ricevute |
| MessaggiFatturaTypes_v1.0.xsd | Agenzia delle Entrate, schema of SdI's receipts (RicevutaConsegna, RicevutaScarto, RicevutaImpossibilitaRecapito, FileMetadati) | v1.0 | 2026-12-31 | https://www.agenziaentrate.gov.it/portale/documents/20143/288192/ST+Fatturazione+elettronica+-+MessaggiFatturaTypes_MessaggiFatturaTypes_v1.0.xsd/2b799419-1311-d901-80cf-8a64d4e23522 |
| (test fixture) xmldsig-core-schema.xsd | W3C, XML Signature schema the FatturaPA schema imports | REC 2002-02-12 | 2026-12-31 | https://www.w3.org/TR/2002/REC-xmldsig-core-20020212/xmldsig-core-schema.xsd |
| (test fixture) IT01234567890_FPR01.xml to _FPR03.xml | FatturaPA, sample invoices for format 1.2 | v1.2 | 2026-12-31 | https://www.fatturapa.gov.it/export/documenti/fatturapa/v1.2/IT01234567890_FPR01.xml (FPR02, FPR03 alongside) |

What each settles:

- Allegato A 1.2.2: the file name is the country code, the sender's tax id, an underscore and a progressive of up to 5 letters and digits, with .xml or .xml.p7m; a name SdI has seen is refused (00002), and a rejected file's name does not count, so the invoice goes again under a new name.
- Allegato A, PEC channel (section on "Posta Elettronica Certificata"): the first file goes to sdi01@pec.fatturapa.it, and SdI's first answer gives the address to use from then on; the PEC provider's acceptance and delivery receipts prove only that the message reached SdI, not that the invoice was issued.
- Allegato A 1.5.7 and the receipts schema: RC (ricevuta di consegna) accepted and delivered, NS (ricevuta di scarto) rejected with ListaErrori, MC (ricevuta di impossibilita di recapito) accepted and left in the buyer's reserved area, MT the metadata sent with an invoice received; receipt files are named after the invoice file plus _RC_, _NS_, _MC_ or _MT_ and a 3-character progressive, and Hash is the SHA-256 of the file sent.
- Allegato A, Appendix 1 (controls 00001 to 00477): the codes and Italian descriptions behind `SdiErrors`, including 00417 (buyer with neither partita IVA nor codice fiscale), 00421 to 00423 (the one-cent and one-euro rounding tolerances the writer meets), 00445 (generic N2, N3, N6 refused) and 00471 to 00476 (TD17 to TD19 need a foreign seller and the buyer's partita IVA).
- The bollo guide (section "L'elenco B"): EUR 2 is due when the line totals with Natura N2.1, N2.2, N3.5, N3.6 or N4 come to more than EUR 77.47; BolloVirtuale "SI" in DatiBollo declares it.
- The AdE samples: the receipts and hashes are read and checked in tests, and the invoice samples validate against the 1.2.4 schema. The sample receipts lack the schema's `versione` attribute and NS's `Suggerimento`, so the reader takes both as optional; the 2018 batch sample FPR02 carries a ContattiTrasmittente the 1.2.4 schema no longer accepts, so it is read but not validated.

## Settings tab (P12)

The tax regime list on the settings tab is `RegimeFiscaleType` in `Schema_VFPR12_v1.2.4.xsd` (listed above): RF01, RF02 and RF04 to RF21, with no RF03. Each label is the code and the start of the schema's own Italian documentation text; RF21 (art. 86 D.Lgs. 117/2017) is new in version 1.2.4. The PEC first address sdi01@pec.fatturapa.it on the tab is the one Allegato A gives (see above).

## Self-invoices TD17 to TD19 (P14)

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| guida-compilazione-FE-esterometro-v1.9-2024-03-05.txt | Guida alla compilazione delle fatture elettroniche e dell'esterometro, as above | Versione 1.9 of 2024-03-05 | 2026-12-31 | as above |
| (on disk) Tax sources/Sales tax sources/IT/DLgs-10-2026-Testo-unico-IVA-normattiva.txt | D.Lgs. 10/2026, Testo unico IVA, Normattiva text | Update of 2026-12-07 | 2026-12-31 | https://www.normattiva.it/ (D.Lgs. 10/2026) |

What each settles:

- The guide's TD17, TD18 and TD19 entries: TD17 is the integration or self-invoice for services bought from abroad, TD18 for intra-EU goods, TD19 for goods already in Italy bought from a foreign seller (art. 17 c.2 DPR 633/1972); the buyer sends it through SdI and it reaches only the buyer.
- The same entries, field 2.1.1.3 <Data>: the date of receipt of the supplier's invoice, or a date in the month it was received, which is why the self-invoice takes the expense date.
- The same entries, field 2.1.1.4 <Numero>: "consigliabile adoperare una numerazione progressiva ad hoc", which is why self-invoices have their own AF/{YYYY}/{0000} series.
- TU IVA art. 77 c.4 b): data on operations received from sellers not established in Italy go "entro il quindicesimo giorno del mese successivo a quello di ricevimento del documento comprovante l'operazione o di effettuazione dell'operazione", the deadline `EInvoiceDeadlines.SelfInvoice` gives.

## Printed copy (P14)

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| provvedimento-433608-2022-consolidato.txt | Agenzia delle entrate, Provvedimento n. 89757 del 30 aprile 2018 as consolidated by Provvedimento n. 433608 del 24 novembre 2022 (regole tecniche per l'emissione e la ricezione delle fatture elettroniche) | Testo coordinato 2022 | 2026-12-31 | https://www.agenziaentrate.gov.it/portale/documents/20143/4875624/Provvedimento+del+24+novembre+2022+testo+coordinato.pdf |
| guida-fattura-elettronica-dicembre-2025-excerpt.txt | Agenzia delle entrate, guida "La fattura elettronica e i servizi gratuiti dell'Agenzia delle entrate" (excerpt) | Dicembre 2025 | 2026-12-31 | https://www.agenziaentrate.gov.it/portale/documents/d/guest/guida_fattura_elettronica_dicembre_2025 |
| dlgs-10-2026-tu-iva-art-77.txt | D.Lgs. 10/2026, Testo unico IVA, art. 77 (excerpt) | Normattiva, update of 2026-12-07 | 2026-12-31 | https://www.normattiva.it/ (D.Lgs. 10/2026) |

What each settles:

- Provvedimento point 3.4 c): a consumer's invoice goes to their reserved area, and the seller hands them a paper or electronic copy "comunicando contestualmente che il documento è messo a sua disposizione dal SdI nell'area riservata del sito web dell'Agenzia delle entrate". `EInvoicePrint.ItalianReservedArea` says this.
- Points 3.3, 3.4 a) and 3.4 e): the same notice is due when SdI could not deliver (MC, `AcceptedNotDelivered`) and when a business gave neither a codice destinatario nor a PEC; it "può essere effettuata anche mediante la consegna di una copia informatica o analogica della fattura elettronica".
- TU IVA art. 77 c.3: invoices to consumers "sono rese disponibili a questi ultimi dai servizi telematici dell'Agenzia delle entrate; una copia della fattura elettronica ovvero in formato analogico sarà messa a disposizione direttamente da chi emette la fattura".
- A business reached through its code or PEC needs no notice; its copy says it is a courtesy copy (`EInvoicePrint.ItalianCourtesyCopy`), the usual wording, so the paper is not taken for the original. A customer abroad (XXXXXXX) gets the copy as their invoice and it prints as before.
