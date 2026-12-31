# Germany e-invoice sources

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| xrechnung-3.0.2-spezifikation.txt | KoSIT, Spezifikation Standard XRechnung, CIUS und Extension, text extracted with pdftotext | Version 3.0.2, published 20.06.2024 (still current; the latest 3.0.2 bundle is dated 2026-08-31) | 2026-12-31 | https://xeinkauf.de/app/uploads/2024/07/XRechnung-v3.0.2.pdf |

What it settles:

- Section 13.3 "Umgang mit der Steuerbefreiung von Kleinunternehmern": a § 19 UStG invoice uses VAT category code E (BT-118) at rate 0 (BT-119) with the reason text "Kein Ausweis von Umsatzsteuer, da Kleinunternehmer gemäß § 19 UStG" (BT-120). BT-121 is not sent, because no VATEX code exists for it.
- The specification gives no special treatment for the § 24 flat rates or the § 12 Abs. 3 zero rate, so the EN 16931 categories apply as written: S for any rate above zero and Z for a zero rate.

The UStG already saved on disk (`Tax sources/Sales tax sources/DE/ustg-full.txt`, official source gesetze-im-internet.de) gave § 19 Abs. 1 (small business sales are "steuerfrei"), § 24 Abs. 1 (the tax is set at 5.5 or 7.8 percent and the invoice states the average rate), § 12 Abs. 3 (the tax falls to 0 percent for solar modules), § 4 Nr. 14 (medical care, Directive 2006/112/EC art. 132(1)(b) and (c)) and § 4 Nr. 21 (schools and private teachers, art. 132(1)(i) and (j)).

The BMF letter of 15 October 2024 on e-invoicing was not read: bundesfinanzministerium.de answered every request from this machine with a security check page (HTTP 503).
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

## Settings tab (P12)

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| ustg-27-abs-38.txt | Umsatzsteuergesetz § 27 Abs. 38 (transition for invoices not in the form of § 14 Abs. 1 Satz 6), copied from the full UStG text saved at `Tax sources/Sales tax sources/DE/ustg-full.txt` | UStG as published on gesetze-im-internet.de | 2026-12-31 | https://www.gesetze-im-internet.de/ustg_1980/__27.html |

What it settles: a business whose total turnover (§ 19 Abs. 2) was at most EUR 800,000 in the previous calendar year may send paper or, with the recipient's consent, other electronic invoices for supplies made in 2027 (Nr. 2); above that, only until the end of 2026 (Nr. 1). The tab's turnover switch and its EUR 800,000 line (`GermanTurnover.Threshold`) come from here.
