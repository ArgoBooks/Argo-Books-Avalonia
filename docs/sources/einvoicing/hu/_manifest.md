# Hungary e-invoice sources

The saved copies are in `C:\Users\evand\Desktop\Tax sources\E-invoicing sources\hu\`, not in git. Read `docs/sources/einvoicing/hu/` in the paths below as that folder, and copy this manifest there again when you change it.

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| invoiceData.xsd | NAV Online Számla invoiceData XML schema (type `VatRateType`, `DetailedReasonType`, `RateType`) | Version v3.0 2020/11/23; last commit 2020-12-01 (74c7052) | 2026-12-31 | https://raw.githubusercontent.com/nav-gov-hu/Online-Invoice/master/src/schemas/nav/gov/hu/OSA/invoiceData.xsd |
| interface-spec-3.0-en-2026-12-14.txt | NAV, The NAV Online Invoice System: Invoice Data Reporting, Description of the REST API Interface and Developer's Documentation (English), text extracted with pdftotext | Interface version 3.0, document of 2026.12.14 | 2026-12-31 | https://raw.githubusercontent.com/nav-gov-hu/Online-Invoice/master/docs/API%20docs/en/EN_Online%20Invoice%20System%203.0%20Interface%20Specification%20(2026.12.14.).pdf |
| interface-spec-3.0-hu-2026-12-14.txt | NAV, NAV Online Számla rendszer: Számlaadat-szolgáltatás REST API interfészleírás és fejlesztői dokumentáció (Hungarian), text extracted with pdftotext | Interface version 3.0, document of 2026.12.14 | 2026-12-31 | https://raw.githubusercontent.com/nav-gov-hu/Online-Invoice/master/docs/API%20docs/hu/Online_Szamla_interfesz%20specifikacio_HU_v3.0%20(2026.12.14).pdf |

What each file settles for `navCase`:

- The schema's `VatRateType` is the choice of `vatPercentage`, `vatContent`, `vatExemption`, `vatOutOfScope`, `vatDomesticReverseCharge` (Áfa tv. 142. §), `marginSchemeIndicator`, `vatAmountMismatch` and `noVatCharge` (Áfa tv. 17. §, contribution in kind); `vatExemption` and `vatOutOfScope` each need a case code and a reason text of up to 200 characters.
- The specification (section 2.2.3.2.1 vatRate, its case table and the Áfa tv. reference table that follows) lists the case codes: vatExemption AAM (chapter XIII, small business), TAM (85. § and 86. §), KBAET (89. §), KBAUK (89. § (2)), EAM (98. to 109. §), NAM (93. to 95. § and 110. to 118. §); vatOutOfScope ATK (2. and 3. §), EUFAD37 (37. § (1) service to a taxable person in another member state), EUFADE, EUE, HO (place of supply outside the EU).
- The specification (error 14 INVALID_VAT_DATA and the 3.24 application version notes) accepts `vatPercentage` 0 for a supply dated 2024-01-01 or later.
- The specification (errors 69 and 70) allows EUFAD37 and EUFADE only with customerVatStatus OTHER, and (errors 50 and 73) `vatDomesticReverseCharge` only with a DOMESTIC buyer and the full Hungarian tax number.

The Áfa tv. already saved on disk (`Tax sources/Sales tax sources/HU/afa-tv-jogtar.txt`, in force 2026-12-01 to 2026-12-31) gave 2. §, 37. § (1), 82. § (4) with annex 3/B (0% for daily newspapers and prescription-only medicines), 85. § (1) b), c), e), i), j) (matched to Directive 2006/112/EC art. 132(1)(b), (c), (e), (i), (j)) and 140. § a).
# E-invoicing sources: Hungary

## 23/2014. (VI. 30.) NGM rendelet a számla és a nyugta adóigazgatási azonosításáról, valamint az elektronikus formában megőrzött számlák adóhatósági ellenőrzéséről
- URL: https://net.jogtar.hu/jogszabaly?docid=a1400023.ngm
- Date read: 2026-12-31
- Relied on for: gapless sequential numbering by the invoicing program (8. § (1) a)); reporting invoice data to NAV immediately at issue (13/A. § (1)); repeating a report NAV could not process, with manual entry required if the fault is not fixed within 3 working days of detection (13/A. § (4), (7)); 24-hour catch-up after NAV or own-system outages (13/B. § (3)-(5)).
- Saved as: ngm-decree-23-2014.txt
- Key text: "a számlázó program (…) kihagyás és ismétlés nélküli, folyamatos sorszámozást biztosítson" (8. § (1) a)); "Ha a (4)–(5) bekezdés szerinti hibás adatszolgáltatás észlelésének napjától számított 3 munkanapon belül a hiba elhárítása nem történt meg, akkor az adatszolgáltatásra kötelezett adóalany az adatszolgáltatást a hiba elhárulásáig a (6) bekezdésben foglaltak szerint köteles teljesíteni." (13/A. § (7))

## NAV Online Számla interface schemas: invoiceApi.xsd, invoiceBase.xsd, invoiceAnnulment.xsd and catalog.xml
- URL: https://raw.githubusercontent.com/nav-gov-hu/Online-Invoice/master/src/schemas/nav/gov/hu/OSA/invoiceApi.xsd (and invoiceBase.xsd, invoiceAnnulment.xsd, catalog.xml in the same folder)
- Date read: 2026-12-31
- Relied on for: the request and response envelopes, every operation's elements and their order, base types (tax number, addresses, dates), the technical annulment document; the tests validate Argo's requests and NAV's documented answers against them.
- Saved as: invoiceApi.xsd, invoiceBase.xsd, invoiceAnnulment.xsd, catalog.xml (copies of the schemas also in ArgoBooks.Tests/Fixtures/EInvoicing/Hungary/Schemas)

## NAV NTCA common schema common.xsd, tag common-1.0.0
- URL: https://raw.githubusercontent.com/nav-gov-hu/Common/common-1.0.0/schemas/src/main/resources/xsd/hu/gov/nav/schemas/NTCA/1.0/common/common.xsd
- Date read: 2026-12-31
- Relied on for: the header, user, passwordHash and requestSignature elements, funcCode, GeneralErrorResponse and GeneralExceptionResponse, and the technical validation message type.
- Saved as: common.xsd

## NAV Online Invoice CHANGELOG_3.0.md
- URL: https://raw.githubusercontent.com/nav-gov-hu/Online-Invoice/master/CHANGELOG_3.0.md
- Date read: 2026-12-31
- Relied on for: the 3.0 changes still in force: the token validity, the SHA3-512 requestSignature and SHA-512 password hash, and the dates of the business validation changes.
- Saved as: CHANGELOG_3.0.md

## NAV Online Invoice message and validation texts (messages_hu/en_public.properties, validations_hu/en_public.properties)
- URL: https://raw.githubusercontent.com/nav-gov-hu/Online-Invoice/master/src/i18n/messages_en_public.properties (and messages_hu_public.properties, validations_en_public.properties, validations_hu_public.properties)
- Date read: 2026-12-31
- Relied on for: the list of error and validation codes NAV returns, for the plain-language texts in NavMessages.
- Saved as: messages_en_public.properties, messages_hu_public.properties, validations_en_public.properties, validations_hu_public.properties

## NAV Online Invoice API samples (sample/API sample)
- URL: https://raw.githubusercontent.com/nav-gov-hu/Online-Invoice/master/sample/API%20sample/manageInvoice.xml (and the other 10 files in that folder)
- Date read: 2026-12-31
- Relied on for: the shape of each request, and the worked requestSignature values the tests recompute from each sample's signing key.
- Saved as: api-samples/ (copies also in ArgoBooks.Tests/Fixtures/EInvoicing/Hungary/Api)

## NAV Online Invoice invoiceData samples (sample/Data sample)
- URL: https://raw.githubusercontent.com/nav-gov-hu/Online-Invoice/master/sample/Data%20sample/Belfoldi%20termekertekesites.xml (and the other 29 files in that folder)
- Date read: 2026-12-31
- Relied on for: real invoiceData documents for creates, modifications, storno, advance and final invoices, foreign currency, exports and product fees; the tests check each one against the schemas and read it with NavInvoiceDataReader.
- Saved as: data-samples/ (copies also in ArgoBooks.Tests/Fixtures/EInvoicing/Hungary/Data)

## Customer lookup (P14)

The lookup uses the interface specification listed at the top, section 1.8.9 /queryTaxpayer (read 2026-12-31). What it settles:

- Rule 1: taxpayerValidity is "true" only if the tax number exists; false means invalid or unknown, so the lookup says nothing was found.
- Rule 2: taxpayerData comes only when the number exists, and the full name is always given; rule 3 says taxpayerShortName is not yet returned, so the short name is only a fallback.
- Rule 7: taxNumberDetail holds the full tax number in the invoiceData format, which fills the customer's tax number.
- Rule 8: a taxpayer can have several addresses (HQ registered seat, SITE, BRANCH); the registered seat fills the customer's address.
- The vatCode digit is not mapped to a VAT status: the specification gives its type but not what each value means for a customer.

## Printed copy (P14)

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| afa-tv-2027-168-170.txt | 2007. évi CXXVII. törvény az általános forgalmi adóról, 168. § to 170. § (excerpt) | "Hatály: 2027.I.1. - 2027.VI.30." | 2026-12-31 | https://net.jogtar.hu/jogszabaly?docid=a0700127.tv&timeshift=20270101 |
| ngm-decree-23-2014.txt | 23/2014. (VI. 30.) NGM rendelet, as above | as above | 2026-12-31 | as above |

What each settles:

- Áfa tv. 169. § lists what an invoice holds and none of it is a NAV mark, and the decree sets no NAV identifier or code on the copy: a Hungarian invoice prints as before.
- Áfa tv. 170. §: a modifying document shows its own date and number, refers to the invoice it changes and shows what changed, which the printed corrective document does with "Corrects invoice", the NAV reference and its lines.
