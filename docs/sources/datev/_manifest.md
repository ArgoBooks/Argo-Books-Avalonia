# DATEV export sources

The saved copies are in `C:\Users\evand\Desktop\Tax sources\File format sources\DATEV\`, not in git. Read `docs/sources/datev/` in the paths below as that folder, and copy this manifest there again when you change it.

Read on 2026-12-30. The format pages are an app that loads its text from DATEV's content service, so the text was saved from that service's answer for the same pages, in English and German.

| File | Title | Edition | URL |
|---|---|---|---|
| format/*.en.txt, format/*.de.txt | DATEV-Format (DTVF): getting started, character set, header, booking batch, debitors/creditors, G/L account description, appendix and changelog, DATEV eG | Header version 700; booking batch format 13, debitors/creditors 5, account labels 3; changelog last entry March 2025 | https://developer.datev.de/datev/platform/en/dtvf (text from https://developer.datev.de/mediator/strapi/file-formats/edabeecu20kg6dhcbgxyews5) |
| sample/EXTF_Buchungsstapel.csv, sample/EXTF_DebKred_Stamm.csv, sample/EXTF_Sachkontobeschriftungen.csv | DATEV-Format sample data (Musterdaten), DATEV eG | Header version 700 | https://developer.datev.de/assets/Musterdaten_DATEV_Format_0_7f9322b9cc.zip |
| check-program/Format_Buchungsstapel.xml, Format_Debitoren_Kreditoren.xml, Format_Kontenbeschriftungen.xml | Field definitions shipped with the DATEV-Format check program (Prüfprogramm), DATEV eG | 2.2.3.0 | https://developer.datev.de/assets/Datev_Format_Pruefprogramm_2_2_3_0_76439824cb.zip |
| charts/skr03-2026.txt | DATEV-Kontenrahmen nach dem Bilanzrichtlinie-Umsetzungsgesetz, Standardkontenrahmen (SKR) 03 | Art.-Nr. 11174, gültig für 2026, 2026-01-01 | https://www.datev.de/content/dam/markenassets/themen-und-produktgruppen/zielgruppen/mandant/unternehmer/branche/bau/11174%20SKR03%20BilrUg.pdf (from https://www.datev.de/web/de/shop/produkt-details/11174) |
| charts/skr04-2026.txt | DATEV-Kontenrahmen nach dem Bilanzrichtlinie-Umsetzungsgesetz, Standardkontenrahmen (SKR) 04 | Art.-Nr. 11175, gültig für 2026, 2026-01-01 | https://www.datev.de/content/dam/markenassets/themen-und-produktgruppen/zielgruppen/mandant/unternehmer/branche/bau/11175%20SKR04%20BilrUg.pdf (from https://www.datev.de/web/de/shop/produkt-details/11175) |

## What each source settles

- File layout: header line, column headings line, then data; semicolons, CRLF, text in double quotes with quotes doubled, decimal comma, Windows-1252 unless the file starts with a UTF-8 byte order mark ("Getting started", "Character set").
- Header fields 1 to 31, Beraternummer 1001 to 9999999, Mandantennummer 1 to 99999, Sachkontenlänge, fiscal year start, Sachkontenrahmen "03" or "04" ("Header").
- Booking fields, their expressions and lengths: amount positive with two decimals, S or H relative to Konto, Belegdatum DDMM with the year from the header, Belegfeld 1 at most 36 characters from letters, digits and $ & % * + - /, Buchungstext at most 60 ("Booking batch", check program).
- Tax keys: the sample books 4930 with BU-Schlüssel "9" (19% input tax) and 8050 with "3" (19% output tax); an account marked AM or AV in the charts works its tax out by itself, so the export avoids those accounts and gives every taxed booking its key.
- Account numbers and names, the Debitoren 10000 to 69999 and Kreditoren 70000 to 99999 ranges for 4 digit G/L accounts: the SKR 03 and SKR 04 charts.
- Austria: DATEV's Austrian chart is SKR 07, which is not published, and the format marks some fields "only at SKR07 Austria", so the export is for German companies.
