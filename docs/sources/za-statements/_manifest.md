# South African bank statement sources

The saved copies are in `C:\Users\evand\Desktop\Tax sources\File format sources\ZA bank statements\`, not in git. Read `docs/sources/za-statements/` in the paths below as that folder, and copy this manifest there again when you change it.

The banks' own help pages and file specifications behind the statement reader for Capitec, FNB, Standard Bank, Absa and Nedbank, saved as text. Only FNB publishes column layouts. For the other banks the pages say which file types can be downloaded, and the reader's column layouts are inferred, as listed at the end.

| File | Title | Date read | URL |
|---|---|---|---|
| capitec-business-accounting-software-integration.txt | Accounting software integration (Capitec Business) | 2026-12-31 | https://www.capitecbank.co.za/business/transact/accounting-package-integration/ |
| capitec-business-banking-app.txt | Capitec business banking app | 2026-12-31 | https://www.capitecbank.co.za/business/transact/bank-on-our-app/ |
| fnb-obe-templates-and-form-support-centre.txt | Templates and Form Support Centre, the list of FNB statement file specifications | 2026-12-31 | https://www.online.fnb.co.za/rhelp_0_15/Downloads/Templates_and_Form_Support_Centre.htm |
| fnb-statement-file-specification-csv.txt | File Specification: Statement Export, Statement Type: CSV (July 2012) | 2026-12-31 | https://www.online.fnb.co.za/rhelp_0_15/Downloads/Statement_File_Specifications/Statement_Type_-_CSV.pdf |
| fnb-statement-file-specification-ofx.txt | File Specification, Statement Type: OFX (July 2012) | 2026-12-31 | https://www.online.fnb.co.za/rhelp_0_15/Downloads/Statement_File_Specifications/Statement_Type_-_OFX.pdf |
| fnb-statement-file-specification-qif.txt | File Specification, Statement Type: QIF (July 2012) | 2026-12-31 | https://www.online.fnb.co.za/rhelp_0_15/Downloads/Statement_File_Specifications/Statement_Type_-_QIF.pdf |
| fnb-statement-file-specification-ofc.txt | File Specification, Statement Type: OFC (July 2012) | 2026-12-31 | https://www.online.fnb.co.za/rhelp_0_15/Downloads/Statement_File_Specifications/Statement_Type_-_OFC.pdf |
| standard-bank-ob4b-downloading-transaction-history.txt | Downloading transaction history and available file export formats on OB4B, how-to guide | 2026-12-31 | https://www.standardbank.co.za/static_file/South%20Africa/PDF/How%20To%20Guides/OB4B%20How-to%20guide%20-%20Downloading%20transaction%20history.pdf |
| absa-how-do-i-get-my-transaction-history-in-pdf-format.txt | How do I get my transaction history in PDF format? (Absa Online Banking help) | 2026-12-31 | https://onlinebanking.help.absa.co.za/en/help/transaction-history/statements/how-do-i-get-my-transaction-history-in-pdf-format/ |
| absa-where-can-i-see-my-transaction-history.txt | Where can I see my transaction history? (Absa Online Banking help) | 2026-12-31 | https://onlinebanking.help.absa.co.za/en/help/accounts/where-can-i-see-my-transaction-history/ |
| absa-online-banking-accounts-management.txt | Online banking accounts management (Absa) | 2026-12-31 | https://www.absa.co.za/self-service/digital-banking-services/online-banking/accounts-management/ |
| nedbank-online-banking-how-to-guide-sept-2020.txt | Nedbank Online Banking How To Guide (September 2020), section 4c: transaction listings in CSV, OFX, OFC, QIF and XLSX | 2026-12-31 | https://www.nedbank.co.za/content/dam/nedbank/site-assets/Personal/Digital/OnlineBanking/Nedbank%20Online%20Banking%20How%20To%20Guide%20Sept2020.pdf |
| nedbank-how-to-download-your-statements.txt | How to download your statements (Nedbank help centre) | 2026-12-31 | https://personal.nedbank.co.za/learn/help-centre/bank/download-statements.html |

## What rests on an official description

- FNB CSV statement: effective date as CCYYMMDD, description, reference, an accrued service fee, a signed amount and a balance. The service fee is accrued and charged later on its own line, so it is not taken off the transaction.
- FNB QIF: `!Type:Bank`, dates as MM/DD/CCYY, `T` amount with a minus for a debit, `N` count, `M` description and reference.
- FNB OFX and OFC: `DTPOSTED` as CCYYMMDD, signed `TRNAMT`, the text in `MEMO`, no `NAME`.
- Capitec Business: transaction history downloads as CSV or OFX. Standard Bank Online Banking for Business: CSV (with or without balances), XLSX, OFX, QFX, QBO and PDF. Nedbank Online Banking: CSV, OFX, OFC, QIF and XLSX. Absa's help pages describe PDF statements only.

## What is inferred

No bank but FNB publishes a column layout, so these come from the bank's on-screen columns and from open-source importers written against real downloads. Each should be checked against a real file.

- Capitec personal CSV: `Nr, Account, Posting Date, Transaction Date, Description, Original Description, Parent Category, Category, Money In, Money Out, Fee, Balance`, money out and fees as negative numbers.
- Capitec Business CSV: `Balance brought forward:` above `Account, Date, Description, Reference, Amount, Fees, Balance`, day-first dates, fee-only rows such as a monthly service fee, and a `Total:` row. Description holds the transaction type and Reference the other party.
- Capitec fees come off the balance on the same row, which the reader also checks against the running balance.
- FNB transaction history CSV: `ACCOUNT TRANSACTION HISTORY` above `Date, Amount, Balance, Description` (or with SERVICE FEE, REFERENCE and CHEQUE NUMBER), dates CCYY/MM/DD. The older numbered download: each row starts with a record number, values in single quotes, `'Number','Date','Description1','Description2','Description3','Amount','Balance','Accrued Charges'`.
- Standard Bank Internet Banking CSV: `ACC-NO`, `OPEN`, `HIST` and `CLOSE` records with no header; a `HIST` record holds the date as CCYYMMDD, an empty field, the signed amount, the description and the other party.
- Standard Bank Business Online statement CSV: account details above `Date, Value Date, Statement Number, Description, Amount, Balance, Type, Originator Reference, Customer Reference`, dates CCYY/MM/DD. OB4B's CSV is taken to follow its on-screen columns, `In` and `Out` for money in and out.
- Absa CSV: `Date, Description, Amount, Balance` with dates as CCYYMMDD.
- Nedbank CSV and Excel: `Statement Enquiry`, account number and description above rows with no header of their own: date as DDMonCCYY (01Mar2025), description, amount, balance. Balance-only rows such as BROUGHT FORWARD carry no amount.
