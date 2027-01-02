# Poland e-invoice sources

The saved copies are in `C:\Users\evand\Desktop\Tax sources\E-invoicing sources\pl\`, not in git. Read `docs/sources/einvoicing/pl/` in the paths below as that folder, and copy this manifest there again when you change it.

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

## KSeF API 2.0 documentation (Ministerstwo Finansów, CIRFMF/ksef-docs, commit ac7de0f, 22 Dec 2026)
- URL: https://github.com/CIRFMF/ksef-docs/tree/ac7de0f
- Date read: 2026-12-31
- Saved as: ksef-api-2-open-api.json (`open-api.json`), ksef-docs-uwierzytelnianie.md (`uwierzytelnianie.md`), ksef-docs-tokeny-ksef.md (`tokeny-ksef.md`), ksef-docs-sesja-interaktywna.md (`sesja-interaktywna.md`), ksef-docs-sesja-stan-upo.md (`faktury/sesje/sesja-sprawdzenie-stanu-i-pobranie-upo.md`), ksef-docs-pobieranie-faktur.md (`pobieranie-faktur/pobieranie-faktur.md`), ksef-docs-kody-qr.md (`kody-qr.md`), ksef-docs-tryby-offline.md (`tryby-offline.md`), ksef-docs-srodowiska.md (`srodowiska.md`), upo-v4-3.xsd (`faktury/upo/schemy/upo-v4-3.xsd`), and the shared types the FA(3) schema imports: StrukturyDanych_v10-0E.xsd, ElementarneTypyDanych_v10-0E.xsd, KodyKrajow_v10-0E.xsd (`faktury/schemy/FA/bazowe/`)
- Relied on for: the TEST, DEMO and PROD addresses (srodowiska.md); sign-in by challenge, KSeF token encrypted with RSA-OAEP SHA-256 as `token|timestampMs` or an XAdES-signed AuthTokenRequest, the status codes 100 to 550 and their details, and redeeming and refreshing the access token (uwierzytelnianie.md, tokeny-ksef.md); the online session with an AES-256-CBC key encrypted for the Ministry's SymmetricKeyEncryption key, the invoice upload fields and the invoice status codes 100 to 550 with 440's original KSeF number (sesja-interaktywna.md, sesja-sprawdzenie-stanu-i-pobranie-upo.md); the UPO download by KSeF number; fetching received invoices as Subject2 by PermanentStorage date with the high-water mark, page sizes 10 to 250 and error 21183 (pobieranie-faktur.md); QR code I and QR code II with their labels and the RSA-PSS or ECDSA P-256 signature over the link without https:// (kody-qr.md); offline24 and `offlineMode` (tryby-offline.md); every exception code the route explains (open-api.json).
- Key text: offline24 is sent "do następnego dnia roboczego po dacie wystawienia" (tryby-offline.md, table of offline modes); QR code I carries the "daty wystawienia faktury (pole `P_1`) w formacie DD-MM-RRRR" and the example link "https://qr-test.ksef.mf.gov.pl/invoice/1111111111/01-02-2026/UtQp9Gpc51y-u3xApZjIjgkpZ01js-J8KflSPW8WzIE" (kody-qr.md)

## KSeF reference client (Ministerstwo Finansów, CIRFMF/ksef-client-csharp, commit 8134ea2, 22 Dec 2026)
- URL: https://github.com/CIRFMF/ksef-client-csharp/tree/8134ea2
- Date read: 2026-12-31
- Licence: MIT, copied with its attribution to `ArgoBooks.Core/EInvoicing/Countries/Poland/Ksef/LICENCE-ksef-client-csharp.txt`
- Relied on for: the XAdES signature on the sign-in request (`SignatureService`, adapted in `KsefXadesSigner`), the self-signed seal certificate KSeF's TEST system accepts (`SelfSignedCertificateForSealBuilder`: organizationIdentifier VATPL-{NIP}, RSA 2048 with PSS), and the order of calls in its end-to-end tests for sign-in, online sessions, UPO and incremental invoice retrieval.
- Saved as: not copied; the licence file names the commit.

## Printed copy (P14)

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| ksef-docs-kody-qr.md | KSeF API 2.0 documentation, kody-qr.md (Kody weryfikujące QR), as above | commit ac7de0f | 2026-12-31 | https://github.com/CIRFMF/ksef-docs/blob/main/kody-qr.md |
| ustawa-vat-art-106gb-106j-106nda.txt | Ustawa o podatku od towarów i usług, art. 106gb, 106j and 106nda (excerpt) | Dz.U. 2026 poz. 1263 | 2026-12-31 | https://api.sejm.gov.pl/eli/acts/DU/2026/1263/text.pdf |

What each settles:

- kody-qr.md: an online invoice shows one code (KOD I) and an offline one two (KOD I and KOD II); under KOD I goes the KSeF number once known, else "OFFLINE" ("dotyczy faktur offline przed przesłaniem lub online oczekujących na numer"); KOD II is labelled "CERTYFIKAT". This is what `EInvoicePrint` prints.
- Art. 106gb ust. 5 and art. 106nda: a structured invoice given to the buyer outside KSeF carries the verification codes that let the buyer reach it in KSeF.
- Art. 106j: a corrective invoice refers to the invoice it corrects, which the printed corrective document shows with that invoice's KSeF number.

## Test samples

The files in `ArgoBooks.Tests/Fixtures/EInvoicing/Poland/Samples/` are the Ministry of Finance's 26 sample invoices for the FA(3) structure, "Przykładowe pliki dla struktury logicznej e-Faktury FA(3)", from https://ksef.podatki.gov.pl/media/e5cia0ey/przykladowe-pliki-dla-struktury-logicznej-e-faktury-fa-3.zip as listed on https://ksef.podatki.gov.pl/pliki-do-pobrania-ksef-20/, read on 2026-12-31. Each `FA_3_Przykład_N.xml` is saved unchanged as `FA3-Przyklad-NN.xml`; the zip's "Opisy przykładów dla struktury logicznej FA(3)" PDF describes what each one shows.
