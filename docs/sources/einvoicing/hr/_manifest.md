# Croatia e-invoice sources

The saved copies are in `C:\Users\evand\Desktop\Tax sources\E-invoicing sources\hr\`, not in git. Read `docs/sources/einvoicing/hr/` in the paths below as that folder, and copy this manifest there again when you change it.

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
# E-invoicing sources: Croatia

## Zakon o fiskalizaciji (Narodne novine 89/2025, 13.6.2025., dokument 1233)
- URL: https://narodne-novine.nn.hr/clanci/sluzbeni/full/2025_06_89_1233.html
- Date read: 2026-12-31
- Relied on for: invoice number in three parts (numeric number, business premises mark, issuing device number), gapless per premises or per device, rules fixed in an internal act (čl. 9, applied to eRačun issuers by čl. 48 st. 5); fiscalising an issued eRačun at the moment of issue, received ones within 5 working days (čl. 48 st. 3-4); 5 working days to catch up after a technical fault or internet outage (čl. 49 st. 1). eRačun articles 47 to 57 apply from 1 January 2026 (čl. 80).
- Saved as: zakon-o-fiskalizaciji-nn-89-2025.txt
- Key text: "Fiskalizaciju eRačuna za izdani eRačun izdavatelj eRačuna dužan je provoditi odvojeno od postupka razmjene eRačuna u trenutku izdavanja eRačuna" (čl. 48 st. 3); "ako zbog tehničkih razloga ili prekida internetskih veza nije moguća fiskalizacija eRačuna, obveznici fiskalizacije dužni su najkasnije u roku od pet radnih dana, računajući od dana kada je došlo do tehničke nemogućnosti ili prekida internetske veze, provesti postupak fiskalizacije eRačuna." (čl. 49 st. 1)
# Manifest: Croatia HR-CIUS and HR extension

Sources for the Croatian checks in `ArgoBooks.Core/EInvoicing/Checks/NationalRules.cs` (`HrCiusRules`, HR-BR rules and the OIB check), and for the HR-CIUS parts of the UBL writer and reader: the operator contact, IssueTime, the HR VAT category names and the HRFISK20Data extension. The specification PDF was converted to text; the Schematron files are saved unchanged.

| File | Title | Version | URL | Read |
|---|---|---|---|---|
| hr-cius-specifikacija-1.8.txt | Ministarstvo financija, Specifikacija osnovne uporabe eRačuna s proširenjima (HR-CIUS 2025 with the HR extension) | 1.8 | https://porezna.gov.hr/fiskalizacija/api/dokumenti/196 | 2026-12-31 |
| hr-ubl-schematron-21122026.sch | Porezna uprava, HR UBL Schematron, business rules HR-BR | 21 December 2026 | https://porezna.gov.hr/fiskalizacija/api/dokumenti/225 | 2026-12-31 |
| hr-ubl-schematron-21122026-codes.sch | Porezna uprava, HR UBL Schematron, code lists | 21 December 2026 | https://porezna.gov.hr/fiskalizacija/api/dokumenti/225 | 2026-12-31 |
| hr-ubl-schematron-21122026-izmjene.txt | Porezna uprava, change notes shipped with the 21 December 2026 Schematron | 21 December 2026 | https://porezna.gov.hr/fiskalizacija/api/dokumenti/225 | 2026-12-31 |

## Test samples

The files in `ArgoBooks.Tests/Fixtures/EInvoicing/Croatia/` are from Porezna uprava, Primjeri eRačuna, https://porezna.gov.hr/fiskalizacija/api/dokumenti/158, read on 2026-12-31, with spaces in the file names replaced by hyphens. They use the made-up OIB 12345678901, which fails the check digit (HR-BR-9, HR-BR-53), and issue dates before 2026 (HR-BR-40). The leasing sample, Racun-za-leasing-PDV-PPMV-aktivacija.xml, has no KPD code, which this Schematron requires (HR-BR-25).

# Croatia fiscalisation and FINA e-Račun sources

Sources for `ArgoBooks.Core/EInvoicing/Countries/Croatia/`: CIS fiscalisation of consumer invoices (ZKI, RacunZahtjev, JIR, late delivery), fiscalisation of issued and received eRačuns, the eIzvještavanje payment and rejection reports, the FINA e-Račun web services, and the KPD 2025 code list. PDFs were converted to text; schemas, WSDLs and samples are saved unchanged.

| File | Title | Version | URL | Read |
|---|---|---|---|---|
| cis-b2c-tehnicka-specifikacija-2.7.txt | Porezna uprava, Fiskalizacija: Tehnička specifikacija za korisnike (RacunZahtjev, ZKI in chapter 12 with its worked example, signing, error codes s001 to s006, endpoints, QR code) | 2.7, 21. 7. 2026 | https://porezna-uprava.gov.hr/UserDocsImages/Fiskalizacija/Tehni%C4%8Dke%20specifikacije/Fiskalizacija%20-%20Tehnicka%20specifikacija%20za%20korisnike_v2.7%20(21.07.2026.).pdf | 2026-12-31 |
| cis-b2c-FiskalizacijaSchema-1.10.xsd, cis-b2c-FiskalizacijaService-1.10.wsdl | Porezna uprava, Fiskalizacija WSDL PROD (element order of RacunType, SOAP actions) | 1.10 | https://porezna-uprava.gov.hr/UserDocsImages/Fiskalizacija/Tehni%C4%8Dke%20specifikacije/Fiskalizacija-WSDL-PROD_v1.10.zip | 2026-12-31 |
| fiskalizacija-eracuna-specifikacija-1.17.txt | Porezna uprava, Tehnička specifikacija fiskalizacije eRačuna i eIzvještavanja (EvidentirajERacun I and U, EvidentirajNaplatu, EvidentirajOdbijanje, error codes S008 and S010, XAdES signing, endpoints on port 8509) | 1.17 | https://porezna.gov.hr/fiskalizacija/api/dokumenti/222 | 2026-12-31 |
| eFiskalizacijaSchema.xsd, eFiskalizacijaService.wsdl | Porezna uprava, eFiskalizacija schema and WSDL | as published | https://porezna.gov.hr/fiskalizacija/api/dokumenti/175 | 2026-12-31 |
| eIzvjestavanjeSchema.xsd, eIzvjestavanjeService.wsdl | Porezna uprava, eIzvještavanje schema and WSDL | as published | https://porezna.gov.hr/fiskalizacija/api/dokumenti/187 | 2026-12-31 |
| primjer-signed-EvidentirajERacunZahtjev-PDV25.xml | Porezna uprava, signed sample EvidentirajERacunZahtjev (where the XAdES signature sits and what it covers) | as published | https://porezna.gov.hr/fiskalizacija/api/dokumenti/109 | 2026-12-31 |
| primjer-*.txt (eIzvještavanje) | Porezna uprava, Primjeri poruka eIzvještavanja: payment and rejection requests and their accepted and refused answers | as published | https://porezna.gov.hr/fiskalizacija/api/dokumenti/110 | 2026-12-31 |
| fina-ws-slanje-racuna.txt, fina-send-wsdl/ | FINA, Technical specifications: invoicing for web services (SendB2BOutgoingInvoicePKIWebService: Echo, SendB2BOutgoingInvoice, GetB2BOutgoingInvoiceStatus) with its WSDL and schemas | as published | https://www.fina.hr/digitalizacija-poslovanja/e-racun/tehnicka-specifikacija/technical-specifications-invoicing-for-web-services (WSDL https://www.fina.hr/ngsite/content/download/13358/204205/1) | 2026-12-31 |
| fina-ws-zaprimanje-sinkrono.txt, fina-sync-wsdl/ | FINA, Technical specification: web service for e-invoice for business users with synchronized processing (B2BFinaInvoiceWebService: incoming list, get, change status) with its WSDL and schemas | as published | https://info.fina.hr/digitalizacija-poslovanja/e-racun/tehnicka-specifikacija/technical-specification-web-service-for-e-invoice-for-business-users-with-synchronized-processing (WSDL https://info.fina.hr/ngsite/content/download/13352/204174/1) | 2026-12-31 |
| fina-integracija-vodic.txt | FINA, Integracija računovodstvenog programa s Fina e-Računom i testiranje na demookolini (two-way TLS with the FINA application certificate, demo environment; the service addresses come with the contract) | as published | https://www.fina.hr/digitalizacija-poslovanja/e-racun/vodici-za-integraciju-racunovodstvenog-programa-sa-servisom-fina-e-racun/integracija-racunovodstvenog-programa-s-fina-e-racunom-i-testiranje-na-demookolini | 2026-12-31 |
| kpd-2025-dzs.json | Državni zavod za statistiku, KPD 2025 classification items (source of `ArgoBooks.Core/Resources/EInvoicing/kpd-2025.tsv.gz`, 3359 six digit codes with Croatian and English names) | valid 1. 1. 2025 to 31. 12. 2026 | https://web.dzs.hr/App/klasus/Download/GenericFillerFrm.aspx?id=17294173&parent=ClassificationVersion&content=ClassificationItems&action=downloadJson (listed at https://data.gov.hr/ckan/en/dataset/kpd-2025) | 2026-12-31 |

## Printed copy (P14)

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| zakon-o-fiskalizaciji-nn-89-2025.txt | Zakon o fiskalizaciji, as above | NN 89/2025 | 2026-12-31 | https://narodne-novine.nn.hr/clanci/sluzbeni/full/2025_06_89_1233.html |
| cis-b2c-tehnicka-specifikacija-2.7.txt | Porezna uprava, Fiskalizacija: Tehnička specifikacija za korisnike, as above | 2.7, 21. 7. 2026 | 2026-12-31 | as above |

What each settles:

- Čl. 7 st. 1: a fiscalised receipt shows the time of issue (hour and minute), the operator's mark, the payment method "novčanice, kartica, transakcijski račun, ostalo", the JIR, the ZKI and the QR code. The payment words print as the Act gives them.
- Čl. 8: the operator's mark is the mark of the person who issued it, tied to their OIB in an internal act; Argo prints the operator's name from settings, or the OIB when there is no name.
- Čl. 15 st. 5 and čl. 21 st. 1: the JIR and ZKI print on the receipt; while the Tax Administration can't be reached the receipt is issued without the JIR.
- Čl. 29: a document issued before the invoice that shows payment details must say «OVO NIJE FISKALIZIRANI RAČUN», which a Croatian quote with the company's IBAN prints.
- Specification 2.7, the QR code chapter: at least 2 x 2 cm with a 2 mm quiet zone and error correction of at least L, which the printed 120 px code (about 3 cm, correction M) meets.
