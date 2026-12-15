# CRA XML schemas, vendored

CRA's schema package for the 2027 filing season, unmodified: `xmlschm1-27-1.zip`, `SchemasEFV-Published - 2027`, updated September 23 2026. 110 files, about 900 KB.

The whole package is here rather than the handful of files on the T4 path, because `complex.xsd` is shared across every return type CRA accepts and includes all of them. Following the imports from `T619_T4.xsd` reaches most of the 110 files, so trimming would mean editing CRA's own schemas, and a schema you have edited no longer tells you whether CRA will accept the file.

Committed rather than downloaded so `T4XmlSchemaTests` and `T4AXmlSchemaTests` run offline and deterministically. A test that fetches a live government URL fails when you have no connection, when CRA moves a page, or when their site is slow, and none of those are the failure it exists to catch.

## Updating, once a year

CRA publishes the new package in January, and it is listed in `docs/PayrollRateUpdates.md` under "What else needs a look each year".

1. Download the current package from CRA's XML specifications page.
2. Delete the `.xsd` files here and drop in the new ones. Do not edit them.
3. Update `SchemaVersion` in `T4XmlSchemaTests` to the `Version#` in the new file headers.
4. Update the specification version named in the `T4XmlWriter` and `T4AXmlWriter` class comments.
5. Run the tests. A schema change that breaks the writer fails here rather than at the deadline.

Steps 3 and 4 are checked against each other, so doing one without the other fails.

Current edition: **1.27**
