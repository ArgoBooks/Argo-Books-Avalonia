# KSeF FA(3) schemas, vendored

The Ministry of Finance's FA(3) schema, version 1-0E, unmodified, with the three shared type files it reaches: `schemat_FA3_v1-0E.xsd`, `StrukturyDanych_v10-0E.xsd`, `ElementarneTypyDanych_v10-0E.xsd` and `KodyKrajow_v10-0E.xsd`. Taken from CIRFMF/ksef-docs at commit ac7de0f7 (22 December 2026).

`schemat_FA3_v1-0E.xsd` imports `StrukturyDanych_v10-0E.xsd` from an absolute crd.gov.pl address. `Fa3SchemaTests` maps that address to the copy here, so the tests run offline and never depend on the Ministry's site being up.

## Updating

1. Download the new schema and the shared type files it imports from CIRFMF/ksef-docs or crd.gov.pl.
2. Replace the `.xsd` files here. Do not edit them.
3. If the namespace or version changes, update `Fa3Codes.Namespace` and `Fa3Codes.SchemaVersion`, then the commit named above.
4. Run the tests. A schema change that breaks the writer fails here rather than in KSeF.
