# Brazil (BR) sales tax sources

Fetched 2026-12-22. Official sources only: the federal Constitution, constitutional amendment, complementary laws, laws and decree as compiled by the Presidência da República (planalto.gov.br). Each `.htm` is the page as downloaded; each `.txt` beside it is the same page with the markup stripped (UTF-8), and line numbers below refer to the `.txt`.

Brazil is dropped under drop rule (a). These sources are what the drop reason rests on; no figure from them is put in a rules file.

| File | Title | Edition | URL |
|---|---|---|---|
| planalto-ConstituicaoFederal.htm / .txt | Constituição da República Federativa do Brasil de 1988 | Compiled text, read 2026-12-22 | https://www.planalto.gov.br/ccivil_03/constituicao/constituicao.htm |
| planalto-EC132-2023.htm / .txt | Emenda Constitucional nº 132, de 20 de dezembro de 2023 (tax reform) | Compiled text, read 2026-12-22 | https://www.planalto.gov.br/ccivil_03/constituicao/emendas/emc/emc132.htm |
| planalto-LC87-1996-ICMS.htm / .txt | Lei Complementar nº 87, de 13 de setembro de 1996 (ICMS, "Lei Kandir") | Compiled text, read 2026-12-22 (last change shown: LC 190/2022) | https://www.planalto.gov.br/ccivil_03/leis/lcp/lcp87.htm |
| planalto-LC116-2003-ISS.htm / .txt | Lei Complementar nº 116, de 31 de julho de 2003 (ISS) | Compiled text, read 2026-12-22 (art. 8-A from LC 157/2016) | https://www.planalto.gov.br/ccivil_03/leis/lcp/lcp116.htm |
| planalto-LC123-2006-Simples-Nacional.htm / .txt | Lei Complementar nº 123, de 14 de dezembro de 2006 (Simples Nacional) | Compiled text, read 2026-12-22 (changes up to LC 214/2025) | https://www.planalto.gov.br/ccivil_03/leis/lcp/lcp123.htm |
| planalto-LC214-2025-IBS-CBS.htm / .txt | Lei Complementar nº 214, de 16 de janeiro de 2025 (IBS, CBS and Imposto Seletivo) | Compiled text, read 2026-12-22 (changes up to LC 227/2026) | https://www.planalto.gov.br/ccivil_03/leis/lcp/lcp214.htm |
| planalto-Lei10637-2002-PIS.htm / .txt | Lei nº 10.637, de 30 de dezembro de 2002 (non-cumulative PIS/Pasep) | Compiled text, read 2026-12-22 | https://www.planalto.gov.br/ccivil_03/leis/2002/l10637.htm |
| planalto-Lei10833-2003-COFINS.htm / .txt | Lei nº 10.833, de 29 de dezembro de 2003 (non-cumulative Cofins) | Compiled text, read 2026-12-22 | https://www.planalto.gov.br/ccivil_03/leis/2003/l10.833.htm |
| planalto-Lei9718-1998-PIS-COFINS-cumulativo.htm / .txt | Lei nº 9.718, de 27 de novembro de 1998 (cumulative PIS/Cofins, Cofins 3%) | Compiled text, read 2026-12-22 | https://www.planalto.gov.br/ccivil_03/leis/l9718compilada.htm |
| planalto-Decreto11158-2022-TIPI.htm / .txt | Decreto nº 11.158, de 29 de julho de 2022 (approves the TIPI, the IPI rate table) | Read 2026-12-22 (decree text only; the table itself is the annex) | https://www.planalto.gov.br/ccivil_03/_ato2019-2022/2022/decreto/d11158.htm |

## What each source shows (original wording, then its meaning)

### ICMS, the state tax on goods (LC 87/1996; Constitution art. 155 §2)

- LC 87/1996 art. 13 §1º I (txt line 542): "Integra a base de cálculo do imposto ... I - o montante do próprio imposto, constituindo o respectivo destaque mera indicação para fins de controle". Meaning: ICMS is part of its own base, so the tax is the rate times a price that already contains the tax, not the rate times the price before tax.
- LC 87/1996 art. 13 §2º (txt line 554): "Não integra a base de cálculo do imposto o montante do Imposto sobre Produtos Industrializados, quando a operação, realizada entre contribuintes e relativa a produto destinado à industrialização ou à comercialização ...". Meaning: whether IPI is inside the ICMS base depends on who the buyer is and what the goods are for.
- LC 87/1996 art. 8º II c) (txt line 176): the base for tax collected in advance by substitution ("substituição tributária") includes "a margem de valor agregado, inclusive lucro, relativa às operações ou prestações subseqüentes". Meaning: for goods under substitution the seller also pays tax on a presumed later resale value, a margin set per product.
- Constitution art. 155 §2 III (txt line 7266): ICMS "poderá ser seletivo, em função da essencialidade das mercadorias e dos serviços". Meaning: each state may set different internal rates by product.
- Constitution art. 155 §2 IV (txt line 7268): "resolução do Senado Federal ... estabelecerá as alíquotas aplicáveis às operações e prestações, interestaduais e de exportação". Meaning: interstate rates are set by the Senate, apart from each state's internal rates.
- Constitution art. 155 §2 VII (EC 87/2015 wording, txt line 7287): "nas operações e prestações que destinem bens e serviços a consumidor final, contribuinte ou não do imposto, localizado em outro Estado, adotar-se-á a alíquota interestadual e caberá ao Estado de localização do destinatário o imposto correspondente à diferença entre a alíquota interna do Estado destinatário e a alíquota interestadual". Meaning: one interstate sale to a final consumer owes the interstate rate to the seller's state and the difference ("DIFAL") to the buyer's state, so the split depends on both states' rates for that product.

### ISS, the municipal tax on services (LC 116/2003)

- Art. 8º II (txt line 313): "As alíquotas máximas do Imposto Sobre Serviços de Qualquer Natureza são as seguintes: ... II – demais serviços, 5% (cinco por cento)."
- Art. 8º-A (txt line 315): "A alíquota mínima do Imposto sobre Serviços de Qualquer Natureza é de 2% (dois por cento)."
- Art. 3º (txt line 46): "O serviço considera-se prestado e o imposto devido no local do estabelecimento prestador ... exceto nas hipóteses previstas nos incisos I a XXII". Meaning: each municipality sets its own ISS rate between 2% and 5% and the tax is owed to a municipality, not a state; the rules files go no finer than a state.

### IPI, the federal tax on manufactured goods (Decreto 11.158/2022)

- Art. 1º: "Fica aprovada a Tabela de Incidência do Imposto sobre Produtos Industrializados - TIPI, anexa a este Decreto." Art. 2º: "A TIPI tem por base a Nomenclatura Comum do Mercosul - NCM." Meaning: the IPI rate is set per product classification code, one rate per NCM code in the annex table.

### PIS/Pasep and Cofins (Laws 10.637/2002, 10.833/2003, 9.718/1998)

- Lei 10.637 art. 2º (txt line 222): non-cumulative PIS "alíquota de 1,65%". Lei 10.833 art. 2º (txt line 207): non-cumulative Cofins "alíquota de 7,6%".
- Lei 10.833 art. 10 II (txt line 1068) and Lei 10.637 art. 8º II (txt line 936): the non-cumulative rules do not apply to "as pessoas jurídicas tributadas pelo imposto de renda com base no lucro presumido ou arbitrado". Lei 9.718 art. 8º (txt line 574): "Fica elevada para três por cento a alíquota da COFINS" (the cumulative rate). Meaning: the rate a seller owes depends on how the seller is taxed on income, which a sale's tax code can't know.

### Simples Nacional (LC 123/2006)

- Art. 18 caput and §1º-A (txt lines 357 to 366): the monthly amount uses "alíquotas efetivas" worked out as "RBT12xAliq-PD / RBT12", where "RBT12: receita bruta acumulada nos doze meses anteriores ao período de apuração", "Aliq: alíquota nominal constante dos Anexos I a V" and "PD: parcela a deduzir constante dos Anexos I a V". Meaning: the rate changes every month with the business's own revenue for the previous twelve months.
- Annex I (Comércio) (txt lines 1555 onward): bands "Até 180.000,00 | 4,00%", "De 180.000,01 a 360.000,00 | 7,30% | 5.940,00", up to "De 3.600.000,01 a 4.800.000,00 | 19,00% | 378.000,00", shared out between IRPJ, CSLL, Cofins, PIS/Pasep, CPP and ICMS. Meaning: one payment covers income tax and payroll contributions as well as sales taxes.
- Art. 3º II (txt line 85): small company limit "R\$ 4.800.000,00" of gross revenue a calendar year.

### The reform: CBS and IBS (EC 132/2023; LC 214/2025)

- EC 132/2023 ADCT art. 125 (txt line 784) and LC 214/2025 arts. 343 and 346 (txt lines 11607, 11660): in 2026 IBS "alíquota estadual de 0,1%" and CBS "alíquota de 0,9%". LC 214 art. 348 §1º (txt line 11719): "Fica dispensado o recolhimento do IBS e da CBS relativo aos fatos geradores ocorridos no período indicado no caput em relação aos sujeitos passivos que cumprirem as obrigações acessórias". Meaning: the 2026 amounts are shown but not paid by a business that files its returns.
- EC 132/2023 ADCT art. 126 (txt line 814): "A partir de 2027: ... II - serão extintas as contribuições previstas no art. 195, I, "b", e IV, e a contribuição para o Programa de Integração Social ...; III - o imposto previsto no art. 153, IV ... terá suas alíquotas reduzidas a zero, exceto em relação aos produtos que tenham industrialização incentivada na Zona Franca de Manaus". Meaning: from 2027 PIS and Cofins end and IPI goes to zero except for Manaus Free Zone goods.
- EC 132/2023 ADCT art. 127 and LC 214/2025 arts. 344 and 347 (EC 132 txt line 833; LC 214 txt lines 11623, 11664): 2027 and 2028 IBS at 0.05% state and 0.05% municipal; CBS at the reference rate less 0.1 point.
- LC 214/2025 art. 349 I (txt lines 11749, 11753): "resolução do Senado Federal fixará: I - para os anos de 2027 a 2033, a alíquota de referência da CBS". Meaning: the CBS rate from 2027 is fixed by a Senate resolution, not by the law.
- EC 132/2023 ADCT arts. 128 and 129 (txt lines 841, 863): ICMS and ISS rates fall to 9/10, 8/10, 7/10 and 6/10 of their legislated rates from 2029 to 2032, and both taxes end in 2033.
