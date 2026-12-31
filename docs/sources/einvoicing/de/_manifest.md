# Germany e-invoice sources

| File | Title | Edition or version | Read | URL |
|---|---|---|---|---|
| xrechnung-3.0.2-spezifikation.txt | KoSIT, Spezifikation Standard XRechnung, CIUS und Extension, text extracted with pdftotext | Version 3.0.2, published 20.06.2024 (still current; the latest 3.0.2 bundle is dated 2026-08-31) | 2026-12-31 | https://xeinkauf.de/app/uploads/2024/07/XRechnung-v3.0.2.pdf |

What it settles:

- Section 13.3 "Umgang mit der Steuerbefreiung von Kleinunternehmern": a § 19 UStG invoice uses VAT category code E (BT-118) at rate 0 (BT-119) with the reason text "Kein Ausweis von Umsatzsteuer, da Kleinunternehmer gemäß § 19 UStG" (BT-120). BT-121 is not sent, because no VATEX code exists for it.
- The specification gives no special treatment for the § 24 flat rates or the § 12 Abs. 3 zero rate, so the EN 16931 categories apply as written: S for any rate above zero and Z for a zero rate.

The UStG already saved on disk (`Tax sources/Sales tax sources/DE/ustg-full.txt`, official source gesetze-im-internet.de) gave § 19 Abs. 1 (small business sales are "steuerfrei"), § 24 Abs. 1 (the tax is set at 5.5 or 7.8 percent and the invoice states the average rate), § 12 Abs. 3 (the tax falls to 0 percent for solar modules), § 4 Nr. 14 (medical care, Directive 2006/112/EC art. 132(1)(b) and (c)) and § 4 Nr. 21 (schools and private teachers, art. 132(1)(i) and (j)).

The BMF letter of 15 October 2024 on e-invoicing was not read: bundesfinanzministerium.de answered every request from this machine with a security check page (HTTP 503).
