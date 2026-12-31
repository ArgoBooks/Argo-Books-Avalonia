# Slovakia e-invoice sources

Slovakia has no national CIUS: e-invoices are Peppol BIS Billing 3.0, so the Peppol code lists decide the category and VATEX values.

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| peppol-bis3-codelist-UNCL5305.txt | OpenPeppol, Peppol BIS Billing 3.0, code list "Duty or tax or fee category code (Subset of UNCL5305)" | May 2026 release | 2026-12-31 | https://docs.peppol.eu/poacc/billing/3.0/codelist/UNCL5305/ |
| peppol-bis3-codelist-vatex.txt | OpenPeppol, Peppol BIS Billing 3.0, VATEX exemption reason code list | May 2026 release | 2026-12-31 | https://docs.peppol.eu/poacc/billing/3.0/codelist/vatex/ |
| peppol-bis3-release-notes.txt | OpenPeppol, release notes for Peppol BIS Billing 3.0 | Up to 3.0.22-hotfix of 2026-10-28 (EN 16931 artefacts 1.3.16) | 2026-12-31 | https://docs.peppol.eu/poacc/billing/3.0/release-notes/ |

What each file settles:

- The category list allows AE, B, E, G, K, L, M, O, S and Z. Z means "zero rated goods", a rate of 0 percent.
- The VATEX list holds VATEX-EU-132, VATEX-EU-132-1I, VATEX-EU-135-1, VATEX-EU-IC, VATEX-EU-G, VATEX-EU-AE and VATEX-EU-O.
- The release notes show the only Slovak additions: scheme 0245 for the DIČ, and invoice type 384 between two Slovak parties.

The VAT Act already saved on disk (`Tax sources/Sales tax sources/SK/zz-222-2004-20270101.txt`, version in force from 1.1.2027) gave § 27 (only the rates 23, 19 and 5 percent, so no domestic zero rate), § 74(1)(h) (an exemption is shown by the legal reference or the words "dodanie je oslobodené od dane"), § 29 (health care, which spans Directive 2006/112/EC art. 132(1)(b), (c), (d), (e) and (p)), § 31 (education, art. 132(1)(i)), § 37, § 38 and § 39.
