# Poland e-invoice sources

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| schemat_FA3_v1-0E.xsd | Ministry of Finance, KSeF structured invoice schema FA(3), namespace http://crd.gov.pl/wzor/2025/06/25/13775/ (MF's own GitHub mirror of the crd.gov.pl file) | kodSystemowy "FA (3)", wersjaSchemy 1-0E, WariantFormularza 3; last commit 2025-12-01 (23e1ce5) | 2026-12-31 | https://raw.githubusercontent.com/CIRFMF/ksef-api/main/faktury/schemy/FA/schemat_FA(3)_v1-0E.xsd |
| information-sheet-fa3-2026-08.txt | Ministry of Finance, Information sheet on the FA(3) logical structure (English), text extracted with pdftotext | Warsaw, August 2026 | 2026-12-31 | https://ksef.podatki.gov.pl/media/f2hnwjk2/information-sheet-on-the-fa-3-logical-structure.pdf |

What each file settles for `ksefP12`:

- The schema's type `TStawkaPodatku` is the closed list of `P_12` values: 23, 22, 8, 7, 5, 4, 3, 0 KR, 0 WDT, 0 EX, zw, oo, np I, np II.
- The schema's `Zwolnienie` element and the information sheet (table 30) say an exemption under art. 43 ust. 1 or art. 113 ust. 1 and 9 sets `P_19` to 1 with the legal basis in `P_19A`, `P_19B` or `P_19C`.
- The information sheet (notes to `P_12` and `P_12Z`) says `oo` is only for reverse charge in domestic trade, and that a supply taxed abroad where the foreign buyer owes the tax uses `np I` or `np II`, with `np II` for the services of art. 100 ust. 1 pkt 4.

The VAT Act already saved on disk (`Tax sources/Sales tax sources/PL/PL-ustawa-vat-tj-DU2026-1263.txt`, Dz.U. 2026 poz. 1263) gave art. 100 ust. 1 pkt 4 (art. 28b services to an EU taxable person who owes the tax), art. 43 ust. 1 pkt 19 and 26 (matched to Directive 2006/112/EC art. 132(1)(c) and (i)) and art. 17 ust. 1 pkt 7 and 8 (repealed).
# E-invoicing sources: Poland

## Podręcznik KSeF 2.0, Cz. II: Wystawianie i otrzymywanie faktur w KSeF (Ministerstwo Finansów, sierpień 2026)
- URL: https://ksef.podatki.gov.pl/media/rronoxyt/podrecznik-ksef-20-cz-ii-wystawianie-i-otrzymywanie-faktur-w-ksef-06082026.pdf
- Date read: 2026-12-31
- Relied on for: offline24 invoices go to KSeF by the end of the next working day and keep the P_1 date as issue date (sec. 1.4, 1.8); errors are fixed only by a corrective invoice (RodzajFaktury KOR, KOR_ZAL, KOR_ROZ) with its own sequential number in P_2, its own issue date and the KSeF number of the original (sec. 1.6.2, 2.13.1, 4.1.3).
- Saved as: ksef-handbook-part2.txt
- Key text: "faktura ta jest przygotowywana zgodnie z wzorem faktury ustrukturyzowanej i jest przesyłana najpóźniej następnego dnia roboczego po jej wystawieniu do KSeF" (sec. 1.8, art. 106nda ustawy); "Faktura korygująca powinna zawierać: • numer kolejny oraz datę jej wystawienia, • numer KSeF faktury, której dotyczy faktura korygująca (tj. numer KSeF faktury pierwotnej)" (sec. 4.1.3, art. 106j ust. 2 ustawy)
