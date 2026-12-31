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
