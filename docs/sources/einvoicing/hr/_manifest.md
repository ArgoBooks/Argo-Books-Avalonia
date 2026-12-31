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
