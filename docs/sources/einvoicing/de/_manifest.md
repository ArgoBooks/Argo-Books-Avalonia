# Germany e-invoice sources

The saved copies are in `C:\Users\evand\Desktop\Tax sources\E-invoicing sources\de\`, not in git. Read `docs/sources/einvoicing/de/` in the paths below as that folder, and copy this manifest there again when you change it.

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| xrechnung-3.0.2-spezifikation.txt | KoSIT, Spezifikation Standard XRechnung, CIUS und Extension, text extracted with pdftotext | Version 3.0.2, published 20.06.2024 (still current; the latest 3.0.2 bundle is dated 2026-08-31) | 2026-12-31 | https://xeinkauf.de/app/uploads/2024/07/XRechnung-v3.0.2.pdf |
| ustg-14.txt | § 14 UStG, Ausstellung von Rechnungen, law text from gesetze-im-internet.de | UStG Stand: zuletzt geändert durch Art. 5 G v. 29.6.2026 I Nr. 197; the site flags the changes by G v. 21.12.2026 I Nr. 408 and I Nr. 432 as not yet fully worked in | 2026-12-31 | https://www.gesetze-im-internet.de/ustg_1980/__14.html |
| ustg-27.txt | § 27 UStG, Allgemeine Übergangsvorschriften, the whole section (Absatz 38 is the e-invoice transition), law text from gesetze-im-internet.de | UStG Stand as for ustg-14.txt | 2026-12-31 | https://www.gesetze-im-internet.de/ustg_1980/__27.html |
| ustdv-33-34-34a.txt | §§ 33 (Kleinbeträge up to 250 Euro), 34 (Fahrausweise) and 34a (Kleinunternehmer) UStDV, law text from gesetze-im-internet.de | UStDV Stand: zuletzt geändert durch Art. 7 V v. 19.12.2025 I Nr. 372; the site flags the changes by G v. 21.12.2026 I Nr. 408 and I Nr. 432 as not yet fully worked in | 2026-12-31 | https://www.gesetze-im-internet.de/ustdv_1980/__33.html, https://www.gesetze-im-internet.de/ustdv_1980/__34.html, https://www.gesetze-im-internet.de/ustdv_1980/__34a.html |
| bmf-2024-10-15-e-rechnung.txt | BMF-Schreiben "Ausstellung von Rechnungen nach § 14 UStG; Einführung der obligatorischen elektronischen Rechnung bei Umsätzen zwischen inländischen Unternehmern ab dem 1. Januar 2025", full text extracted with pdftotext -raw from the copy published by the Bayerisches Landesamt für Steuern | 15 October 2024, GZ III C 2 - S 7287-a/23/10001 :007, DOK 2024/0883282, BStBl I S. 1320 | 2026-12-31 | https://www.lfst.bayern.de/fileadmin/RESSOURCEN/INFORMATIONEN/Steuerinfos/Weitere_Themen/E-Rechnung/2024-10-15-einfuehrung-e-rechnung.pdf |
| bmf-2026-10-15-e-rechnung.txt | BMF-Schreiben "Einführung der obligatorischen elektronischen Rechnung ... Ergänzende Regelungen", the third BMF letter on e-invoicing, full text extracted with pdftotext -raw from the copy published by the Bayerisches Landesamt für Steuern | 15 October 2026, GZ III C 5 - S 7287-a/00019/021/017, DOK COO.7005.100.3.15923106 | 2026-12-31 | https://www.lfst.bayern.de/fileadmin/RESSOURCEN/INFORMATIONEN/Steuerinfos/Weitere_Themen/E-Rechnung/2026-10-15-obligatorische-elektronische-rechnung.pdf |
| factur-x-zugferd-pdf-embedding.txt | FNFE and FeRD, Factur-X specification (English): chapter 5.3, chapter 6 to 6.6.1, chapter 7.7 and the hybrid and German rules of Appendix 4.g, plus the "Codelists for Hybrid" sheet and the official XMP extension schema example. **Non-official host**: the official downloads need an e-mail form, so the text comes from a copy of the official FeRD release package kept in the open-source phive-rules project on GitHub (SHA-256 of the zip and the PDF are in the file header) | Factur-X 1.10 = ZUGFeRD 2.6, dated 8 December 2026, applies from 4 January 2027 | 2026-12-31 | https://raw.githubusercontent.com/phax/phive-rules/master/phive-rules-zugferd/docs/2.6/ZUGFeRD_2.6.0_EN.zip (official page: https://fnfe-mpe.org/factur-x/factur-x_en/) |

What it settles:

- Section 13.3 "Umgang mit der Steuerbefreiung von Kleinunternehmern": a § 19 UStG invoice uses VAT category code E (BT-118) at rate 0 (BT-119) with the reason text "Kein Ausweis von Umsatzsteuer, da Kleinunternehmer gemäß § 19 UStG" (BT-120). BT-121 is not sent, because no VATEX code exists for it.
- The specification gives no special treatment for the § 24 flat rates or the § 12 Abs. 3 zero rate, so the EN 16931 categories apply as written: S for any rate above zero and Z for a zero rate.

The UStG already saved on disk (`Tax sources/Sales tax sources/DE/ustg-full.txt`, official source gesetze-im-internet.de) gave § 19 Abs. 1 (small business sales are "steuerfrei"), § 24 Abs. 1 (the tax is set at 5.5 or 7.8 percent and the invoice states the average rate), § 12 Abs. 3 (the tax falls to 0 percent for solar modules), § 4 Nr. 14 (medical care, Directive 2006/112/EC art. 132(1)(b) and (c)) and § 4 Nr. 21 (schools and private teachers, art. 132(1)(i) and (j)).

What the files added on 2026-12-31 settle:

- § 27 Abs. 38 UStG and BMF 2024 Rn. 63 to 65: a paper or other non-structured invoice is allowed for sales up to the end of 2026; for sales in 2027 only when the issuer's Gesamtumsatz (§ 19 Absatz 2 UStG) of the previous calendar year was at most 800,000 Euro; EDI invoices stay allowed until the end of 2027. Receiving e-invoices has no transition (Rn. 62), and an e-mail inbox is enough to receive them (Rn. 40).
- BMF 2024 Rn. 25 and 30: ZUGFeRD from version 2.0.1 counts as an e-invoice, except the profiles MINIMUM and BASIC-WL. Rn. 31: in a hybrid file the XML is the leading part and wins over the picture.
- BMF 2024 Rn. 49 and BMF 2026 Rn. 20 and 21: a correction of a mandatory e-invoice must itself be an e-invoice using the invoice type for a correction; which type code fits which kind of correction is not yet fixed, so any workable type is accepted for now.
- BMF 2026 Rn. 17: the tax amount is worked out to the cent and rounded commercially (Abschnitt 14.5 Abs. 20 UStAE). Rn. 18 and 19: for gross-price invoices issued up to 31 December 2027, the XML may carry only the totals per rate with an embedded readable line listing.
- Factur-X 1.10 chapter 6.2.2 and 5.3.1: for Germany, /AFRelationship is "Alternative" for BASIC, EN 16931, EXTENDED and XRECHNUNG and "Data" for MINIMUM and BASIC WL; the file is named factur-x.xml (xrechnung.xml for XRECHNUNG). Chapter 6.3.1 and the XMP example: namespace urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#, prefix fx, DocumentType INVOICE, DocumentFileName factur-x.xml, Version 1.0, ConformanceLevel "EN 16931".

Not read:

- bundesfinanzministerium.de answered every request (curl, WebFetch and a real Chrome window) with a security check page (HTTP 503), so both BMF letters were read from the Bayerisches Landesamt für Steuern copies and checked word by word against the lstn.niedersachsen.de and ferd-net.de copies (2024) and the zdh.de copy (2026).
- The second BMF letter, of 15 October 2025 (GZ III C 2 - S 7287-a/00019/007/243, BStBl I S. 1806), which the 2026 letter cites for Rn. 6a, 6b and 35a, was not saved: no official copy outside bundesfinanzministerium.de was found.
- The Factur-X 1.10 specification is not publicly reachable from FNFE or FeRD without an e-mail form, which was not filled in; the last public copy found elsewhere was Factur-X 1.07.2 (German, at easyfirma.net), which was not saved.

# Manifest: XRechnung 3.0 and ZUGFeRD / Factur-X

Sources for the German checks in `ArgoBooks.Core/EInvoicing/Checks/PeppolRules.cs` (`XRechnungRules`, BR-DE and DE-R rules) and for the XRechnung and ZUGFeRD EN 16931 profiles of the UBL and CII writers. The Schematron files are saved unchanged; the FNFE page was read in a browser and its text saved by hand.

| File | Title | Version | URL | Read |
|---|---|---|---|---|
| kosit-xrechnung-3.0.2-schematron-2.6.0-common.sch | KoSIT XRechnung Schematron, rules common to UBL and CII | XRechnung 3.0.2, Schematron 2.6.0 | https://github.com/itplr-kosit/xrechnung-schematron/releases/download/v2.6.0/xrechnung-3.0.2-schematron-2.6.0.zip | 2026-12-31 |
| kosit-xrechnung-3.0.2-schematron-2.6.0-ubl.sch | KoSIT XRechnung Schematron for UBL | XRechnung 3.0.2, Schematron 2.6.0 | https://github.com/itplr-kosit/xrechnung-schematron/releases/download/v2.6.0/xrechnung-3.0.2-schematron-2.6.0.zip | 2026-12-31 |
| kosit-xrechnung-3.0.2-schematron-2.6.0-cii.sch | KoSIT XRechnung Schematron for CII | XRechnung 3.0.2, Schematron 2.6.0 | https://github.com/itplr-kosit/xrechnung-schematron/releases/download/v2.6.0/xrechnung-3.0.2-schematron-2.6.0.zip | 2026-12-31 |
| fnfe-factur-x-1.10-zugferd-2.6.txt | FNFE-MPE, Factur-X 1.10 and ZUGFeRD 2.6 common publication: the profiles (MINIMUM, BASIC WL, BASIC, EN16931, EXTENDED), published 8 December 2026 | Factur-X 1.10, ZUGFeRD 2.6 | https://fnfe-mpe.org/factur-x/factur-x_en/ | 2026-12-31 |

## Test samples

The files in `ArgoBooks.Tests/Fixtures/EInvoicing/XRechnung/` are from the `instances` folder of the KoSIT XRechnung test suite, https://github.com/itplr-kosit/xrechnung-testsuite/releases/download/v2026-08-31/xrechnung-3.0.2-testsuite-2026-08-31.zip, read on 2026-12-31.

The PDFs in `ArgoBooks.Tests/Fixtures/EInvoicing/Germany/` (EN16931_Einfach, EN16931_Gutschrift, EN16931_Rabatte and XRECHNUNG_Einfach) are FeRD's ZUGFeRD 2.2 example invoices of the EN 16931 and XRECHNUNG profiles, as the ZUGFeRD organisation keeps them free to download in https://github.com/ZUGFeRD/corpus/tree/master/XML-Rechnung/FX (Apache 2.0; FeRD's own download at https://www.ferd-net.de/faqs/zugferd-beispielrechnungen asks for a form). The `.cii.xml` files beside them are the invoice XML the corpus extracted from each PDF with Mustang, https://github.com/ZUGFeRD/corpus/tree/master/XML-Rechnung/CII; the corpus's XRECHNUNG_Einfach.cii.xml is a later revision of that invoice, so it is left out. Read on 2026-12-31.

## Settings tab (P12)

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| ustg-27-abs-38.txt | Umsatzsteuergesetz § 27 Abs. 38 (transition for invoices not in the form of § 14 Abs. 1 Satz 6), copied from the full UStG text saved at `Tax sources/Sales tax sources/DE/ustg-full.txt` | UStG as published on gesetze-im-internet.de | 2026-12-31 | https://www.gesetze-im-internet.de/ustg_1980/__27.html |

What it settles: a business whose total turnover (§ 19 Abs. 2) was at most EUR 800,000 in the previous calendar year may send paper or, with the recipient's consent, other electronic invoices for supplies made in 2027 (Nr. 2); above that, only until the end of 2026 (Nr. 1). The tab's turnover switch and its EUR 800,000 line (`GermanTurnover.Threshold`) come from here.
