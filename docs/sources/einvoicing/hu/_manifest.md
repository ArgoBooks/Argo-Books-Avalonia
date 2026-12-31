# Hungary e-invoice sources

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
