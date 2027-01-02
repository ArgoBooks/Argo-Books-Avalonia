using System.Globalization;
using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Brazil;

/// <summary>
/// The DANFSe, the printed form of a national NFS-e, drawn by the app because the national DANFSe service was suspended on
/// 03/08/2026. It follows the blocks of NT 008 v1.03.01 and prints in Portuguese; a draft prints as a preview with no number or key.
/// </summary>
public static class DanfseHtml
{
    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    public static string Money(decimal value) => "R$ " + value.ToString("N2", Br);

    public static string Percent(decimal value, int places = 2) => value.ToString("N" + places, Br) + "%";

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

    private static string Dash(string? text) => string.IsNullOrWhiteSpace(text) ? "-" : E(text);

    /// <summary>The NFS-e XML, which is the legal document, to attach to the invoice's email once the Sefin Nacional has issued it.</summary>
    public static InvoiceEmailFiles? EmailFiles(CompanyData data, Invoice invoice) =>
        BrazilRelease.IsOn(data) && invoice.EInvoice is { Country: EInvoiceCountry.Brazil, Status: EInvoiceStatus.Accepted, File: { Length: > 0 } file } record
            ? new InvoiceEmailFiles(null, null, file, record.FileName)
            : null;

    public static string Render(CompanyData data, Invoice invoice)
    {
        var company = data.Settings.Company;
        var nfse = BrazilCompany.Nfse(data);
        var customer = data.GetCustomer(invoice.CustomerId);
        var facts = invoice.Brazil ?? BrazilCompany.Facts(data, invoice, nfse?.MainServiceCode ?? BrazilServices.Advertising, null);
        var record = invoice.EInvoice;
        var issued = record is { Status: EInvoiceStatus.Accepted } ? record : null;
        var ids = issued?.Ids;
        var test = record?.Environment == EInvoiceEnvironment.Test;
        var cancelled = ids?.NfseCancelledAt != null;
        var replaced = ids?.NfseReplacedBy != null;
        var service = BrazilServices.Find(facts.ServiceCode);
        var simples = BrazilCompany.SimplesFigures(data, invoice);
        var mei = nfse?.Simples == EInvoicing.Settings.BrazilSimplesOption.Mei;
        var reform = invoice.IssueDate >= SimplesNacional.ReformStart;
        var home = BrazilCities.NameOf(BrazilCompany.HomeCity(data));
        var withheld = facts.IssWithheld ? facts.IssAmount : 0m;
        var net = invoice.Subtotal - withheld;
        var description = string.Join("; ", invoice.LineItems.Select(l => l.Description.Trim()).Where(d => d.Length > 0));

        var html = new StringBuilder();
        html.Append("""
            <!DOCTYPE html><html lang="pt-BR"><head><meta charset="utf-8"><title>DANFSe</title><style>
            @page { size: A4; margin: 6mm; }
            * { box-sizing: border-box; }
            body { margin: 0; background: #fff; color: #111; font-family: Arial, 'Microsoft Sans Serif', sans-serif; font-size: 7pt; line-height: 1.15; }
            .page { position: relative; width: 198mm; max-width: 100%; margin: 0 auto; background: #fff; }
            table { width: 100%; border-collapse: collapse; table-layout: fixed; }
            table + table { margin-top: -0.6pt; }
            td { border: 0.6pt solid #444; padding: 0.7mm 1.4mm; vertical-align: top; }
            .l { display: block; font-size: 5.6pt; color: #444; text-transform: uppercase; letter-spacing: 0.1pt; margin-bottom: 0.2mm; }
            .v { font-size: 7.6pt; font-weight: bold; overflow-wrap: anywhere; }
            .n { font-weight: normal; }
            .mail { font-weight: normal; font-size: 6.6pt; letter-spacing: -0.1pt; }
            .h { background: #e9e9e9; font-weight: bold; font-size: 7pt; padding: 0.5mm 1.4mm; letter-spacing: 0.3pt; }
            .sep { height: 1.4mm; border: none; padding: 0; }
            .r { text-align: right; }
            .key { font-family: 'Courier New', monospace; font-size: 9.6pt; font-weight: bold; letter-spacing: 0.2pt; }
            .title { font-size: 13pt; font-weight: bold; }
            .logo { font-size: 17pt; font-weight: bold; color: #1b4f8a; letter-spacing: -0.5pt; }
            .logo small { display: block; font-size: 6pt; color: #444; font-weight: normal; letter-spacing: 0; }
            .red { color: #c00000; font-weight: bold; }
            .note { font-size: 6.6pt; color: #333; }
            .total td { font-size: 8pt; }
            .big { font-size: 10pt; font-weight: bold; }
            .mark { position: absolute; left: 0; right: 0; top: 118mm; text-align: center; font-size: 70pt; font-weight: bold;
                    color: rgba(200, 0, 0, 0.16); transform: rotate(-28deg); pointer-events: none; }
            .preview { color: #b45309; font-weight: bold; }
            </style></head><body><div class="page">
            """);

        if (cancelled)
            html.Append("<div class=\"mark\">CANCELADA</div>");
        else if (replaced)
            html.Append("<div class=\"mark\">SUBSTITUÍDA</div>");

        // Header: the NFS-e mark, the document's name, the city and environment, and the QR code.
        var qr = ids?.NfseKey is { } key ? "data:image/png;base64," + Convert.ToBase64String(QrCodes.Png(NfseKeys.PublicLookupUrl(key), 6)) : null;
        html.Append("<table><tr>");
        html.Append("<td style=\"width:30mm;border-right:none;\"><div class=\"logo\">NFS-e<small>Nota Fiscal de Serviço eletrônica</small></div></td>");
        html.Append("<td style=\"border-left:none;border-right:none;\"><div class=\"title\">DANFSe v2.1</div><div>Documento Auxiliar da NFS-e</div>");
        if (test)
            html.Append("<div class=\"red\" style=\"margin-top:1mm;\">NFS-e SEM VALIDADE JURÍDICA</div>");
        else if (issued == null)
            html.Append("<div class=\"preview\" style=\"margin-top:1mm;\">PRÉVIA · NFS-e ainda não emitida</div>");
        html.Append("</td>");
        html.Append($"<td style=\"width:56mm;border-left:none;border-right:none;\"><span class=\"l\">Município emissor</span><span class=\"v\">{E(home)}</span>"
                    + "<span class=\"l\" style=\"margin-top:1mm;\">Ambiente gerador</span>Sefin Nacional (Sistema Nacional NFS-e)"
                    + $"<span class=\"l\" style=\"margin-top:1mm;\">Tipo de ambiente</span>{(test ? "Produção restrita (homologação)" : "Produção")}</td>");
        html.Append("<td style=\"width:30mm;border-left:none;text-align:center;\">");
        html.Append(qr != null ? $"<img src=\"{qr}\" style=\"width:19mm;height:19mm;\" alt=\"QR\">" : "<div style=\"width:19mm;height:19mm;margin:0 auto;border:0.6pt dashed #999;\"></div>");
        html.Append("</td></tr>");
        html.Append("<tr><td colspan=\"2\"><span class=\"l\">Chave de acesso da NFS-e</span>");
        html.Append(ids?.NfseKey is { } printedKey ? $"<span class=\"key\">{E(printedKey)}</span>" : "<span class=\"preview\">Gerada pela Sefin Nacional ao emitir</span>");
        html.Append("</td><td colspan=\"2\" class=\"note\">A autenticidade desta NFS-e pode ser verificada pela leitura deste código QR ou pela consulta da chave de acesso no portal nacional da NFS-e.</td></tr></table>");

        Sep(html);
        Head(html, "Identificação da NFS-e");
        var dhEmi = (issued?.IssuedAt ?? invoice.IssueDate).ToString("dd/MM/yyyy HH:mm:ss", Br);
        var dhProc = issued?.DecidedAt?.ToString("dd/MM/yyyy HH:mm:ss", Br);
        var situation = cancelled ? "Cancelada" : replaced ? "Substituída" : issued != null ? "Gerada" : "Não emitida";
        Row(html, ("Número da NFS-e", ids?.NfseNumber ?? "-"), ("Competência da NFS-e", (facts.Competence ?? invoice.IssueDate).ToString("MM/yyyy", Br)),
            ("Data e hora da emissão da NFS-e", dhProc ?? "-"), ("Situação da NFS-e", situation));
        Row(html, ("Número da DPS", issued == null || string.IsNullOrEmpty(invoice.InvoiceNumber) ? "-" : invoice.InvoiceNumber), ("Série da DPS", nfse?.DpsSeries ?? "00001"),
            ("Data e hora da emissão da DPS", issued != null ? dhEmi : "-"), ("Finalidade", "NFS-e regular"));
        var replacing = ids?.NfseReplaces != null ? $"Substitui a NFS-e de chave {ids.NfseReplaces}" : ids?.NfseReplacedBy != null ? $"NFS-e Subst.: {ids.NfseReplacedBy}" : "-";
        Row(html, ("Emitente da NFS-e", "Prestador do serviço"), ("Substituição", replacing, 3));

        Sep(html);
        Head(html, "Prestador do serviço / fornecedor");
        var cnpj = BrazilCompany.FormatDocument(BrazilCompany.Cnpj(data));
        Row(html, ("CNPJ", cnpj), ("Inscrição municipal", nfse?.MunicipalRegistration ?? "-"), ("Telefone", BrazilCompany.FormatPhone(company.Phone)), ("E-mail", company.Email ?? "-"));
        Row(html, ("Nome / razão social", nfse?.LegalName ?? company.Name, 2), ("Endereço", $"{company.Address}", 2));
        Row(html, ("Município", home), ("CEP", company.PostalCode ?? "-"), ("Simples Nacional", SimplesText(nfse?.Simples), 2));
        Row(html, ("Regime de apuração tributária pelo Simples Nacional",
                mei ? "Valores fixos mensais recolhidos pelo SIMEI (DAS-MEI)" : "Tributos federais e municipal apurados pelo Simples Nacional", 2),
            ("Apuração do IBS e da CBS", mei ? "Pelo SIMEI, no DAS-MEI" : "Pelo Simples Nacional, no DAS", 2));

        Sep(html);
        Head(html, "Tomador do serviço / adquirente");
        Row(html, (BrazilCompany.IsCompany(customer) ? "CNPJ" : "CPF", BrazilCompany.FormatDocument(customer?.TaxNumber)),
            ("Inscrição municipal", customer?.Brazil?.MunicipalRegistration ?? "-"), ("Telefone", BrazilCompany.FormatPhone(customer?.Phone)), ("E-mail", customer?.Email ?? "-"));
        Row(html, ("Nome / razão social", CustomerName(customer), 2), ("Endereço", customer?.Address.Street ?? "-", 2));
        Row(html, ("Município", BrazilCities.NameOf(BrazilCompany.CityOf(customer))), ("CEP", customer?.Address.ZipCode ?? "-"),
            ("Destinatário", "O próprio tomador / adquirente", 2));
        Row(html, ("Intermediário da operação", "Não há intermediário nesta NFS-e.", 4));

        Sep(html);
        Head(html, "Serviço prestado");
        Row(html, ("Código de tributação nacional", service != null ? $"{service.Dotted} · {service.Description}" : facts.ServiceCode, 3),
            ("Código NBS", service?.DottedNbs ?? facts.Nbs ?? "-"));
        Row(html, ("Código de tributação municipal", "-"), ("Local da prestação", BrazilCities.NameOf(facts.PlaceCode)), ("País da prestação", "Brasil"),
            ("Atividade no Simples Nacional", mei ? "MEI · valores fixos do SIMEI" : "9 · Serviços sujeitos ao Fator R"));
        html.Append($"<table><tr><td><span class=\"l\">Descrição do serviço</span><span class=\"n\" style=\"font-size:8pt;\">{E(description)}</span></td></tr></table>");

        Sep(html);
        Head(html, "Tributação municipal (ISSQN)");
        Row(html, ("Tributação do ISSQN", "Operação tributável"), ("Município de incidência do ISSQN", BrazilCities.NameOf(facts.IssCityCode)),
            ("Regime especial de tributação", "Nenhum"), ("Suspensão da exigibilidade", "Não"));
        Row(html, ("Valor do serviço", Money(invoice.Subtotal)), ("Desconto incondicionado", Money(0m)), ("Dedução / redução da BC", "-"),
            ("Base de cálculo do ISSQN", facts.IssWithheld ? Money(invoice.Subtotal) : "-"));
        Row(html, ("Retenção do ISSQN", facts.IssWithheld ? "Retido pelo tomador" : "Não retido"),
            ("Alíquota aplicada", facts.IssRate is { } rate ? Percent(rate) : "-"),
            ("ISSQN retido", facts.IssWithheld ? Money(facts.IssAmount) : "-"),
            ("ISSQN apurado", facts.IssWithheld ? "Recolhido pelo tomador" : mei ? "No DAS-MEI (valor fixo mensal)" : "No DAS (Simples Nacional)"));

        Sep(html);
        Head(html, "Tributação federal (exceto CBS)");
        Row(html, ("IRRF retido", "-"), ("Contribuição previdenciária retida", "-"), ("CSLL retida", "-"), ("PIS / Cofins", "-"));
        html.Append(mei
            ? "<table><tr><td class=\"note\">Os tributos deste microempreendedor individual são recolhidos em valores fixos mensais pelo SIMEI (DAS-MEI); não há retenção na fonte.</td></tr></table>"
            : "<table><tr><td class=\"note\">Os tributos federais deste prestador são apurados e recolhidos pelo Simples Nacional; não há retenção na fonte.</td></tr></table>");

        Sep(html);
        Head(html, "Tributação IBS / CBS");
        Row(html, ("CST / classificação tributária", $"{facts.Cst} · {facts.ClassTrib} (tributação integral)"), ("Indicador da operação (cIndOp)", facts.OperationIndicator),
            ("Local de incidência do IBS / CBS", BrazilCities.NameOf(BrazilCompany.CityOf(customer) is { Length: > 0 } c ? c : BrazilCompany.HomeCity(data))),
            ("Operação com consumidor final", customer?.Brazil?.FinalConsumer == true ? "Sim" : "Não"));
        if (reform && mei)
            html.Append("<table><tr><td class=\"note\">IBS e CBS recolhidos pelo SIMEI em valor fixo mensal no DAS-MEI, sem destaque nesta NFS-e.</td></tr></table>");
        else if (reform)
            Row(html, ("Apuração", "IBS e CBS apurados pelo Simples Nacional (DAS)"),
                ("CBS (Simples Nacional)", $"{Percent(simples.CbsPercent, 4)} · {Money(simples.CbsAmount)}"),
                ("IBS (Simples Nacional)", $"{Percent(simples.IbsPercent, 4)} · {Money(simples.IbsAmount)}"),
                ("Receita bruta para o Simples Nacional", Money(invoice.Subtotal)));
        else
            html.Append("<table><tr><td class=\"note\">Optante pelo Simples Nacional sem opção pelo regime regular: IBS e CBS não destacados até 28/02/2027 (Comunicado Conjunto RFB/CGIBS de dezembro de 2026).</td></tr></table>");

        Sep(html);
        Head(html, "Valor total da NFS-e");
        html.Append("<table class=\"total\"><tr>");
        Cell(html, "Valor do serviço", Money(invoice.Subtotal));
        Cell(html, "Descontos", Money(0m));
        Cell(html, "Total das retenções", Money(withheld));
        Cell(html, "IBS e CBS (no DAS)", reform && !mei ? Money(simples.CbsAmount + simples.IbsAmount) : "-");
        html.Append($"<td><span class=\"l\">Valor líquido da NFS-e</span><span class=\"big\">{Money(net)}</span></td>");
        html.Append("</tr></table>");

        Sep(html);
        Head(html, "Informações complementares");
        // A MEI pays fixed monthly amounts rather than a rate, so it has no effective rate to print the approximate taxes from.
        var info = mei
            ? new List<string> { "Documento emitido por microempreendedor individual (MEI) optante pelo SIMEI." }
            : new List<string>
            {
                $"Valor aproximado dos tributos: {Money(simples.TotalTaxes)} ({Percent(simples.TotalPercent)}), alíquota efetiva do Simples Nacional (Lei 12.741/2012; Decreto 8.264/2014, art. 9º).",
                "Documento emitido por ME ou EPP optante pelo Simples Nacional."
            };
        if (facts.IssWithheld)
            info.Add($"ISSQN retido pelo tomador à alíquota efetiva de {Percent(facts.IssRate ?? 0m)} do mês anterior (LC 123/2006, art. 21, § 4º). Não há ISSQN a recolher no DAS sobre esta receita.");
        if (invoice.DueDate != default && !cancelled)
            info.Add($"Vencimento: {invoice.DueDate.ToString("dd/MM/yyyy", Br)}. Valor a pagar: {Money(net)}.");
        if (!string.IsNullOrWhiteSpace(invoice.Notes))
            info.Add(invoice.Notes.Trim());
        html.Append("<table><tr><td style=\"height:13mm;\">");
        html.Append(string.Join("<br>", info.Select(E)));
        html.Append("</td></tr></table>");
        html.Append("<div class=\"note\" style=\"margin-top:1.2mm;text-align:right;\">DANFSe gerado pelo Argo Books a partir do XML da NFS-e. O XML é o documento fiscal; este é apenas sua representação impressa.</div>");
        html.Append("</div></body></html>");
        return html.ToString();
    }

    public static string CustomerName(Customer? customer) =>
        customer == null ? "-" : string.IsNullOrWhiteSpace(customer.CompanyName) ? customer.Name : customer.CompanyName!;

    private static string SimplesText(EInvoicing.Settings.BrazilSimplesOption? option) => option switch
    {
        EInvoicing.Settings.BrazilSimplesOption.Mei => "Optante · MEI",
        EInvoicing.Settings.BrazilSimplesOption.NotOptant => "Não optante",
        _ => "Optante · Microempresa ou Empresa de Pequeno Porte (ME/EPP)"
    };

    private static void Sep(StringBuilder html) => html.Append("<div style=\"height:0.9mm;\"></div>");

    private static void Head(StringBuilder html, string title) =>
        html.Append($"<table><tr><td class=\"h\">{E(title.ToUpper(Br))}</td></tr></table>");

    // An e-mail address prints lighter and smaller, so a long one fits its box on one line.
    private static void Cell(StringBuilder html, string label, string value, int span = 1) =>
        html.Append($"<td colspan=\"{span}\"><span class=\"l\">{E(label)}</span><span class=\"{(value.Contains('@') ? "v mail" : "v")}\">{Dash(value)}</span></td>");

    private static void Row(StringBuilder html, params Field[] cells)
    {
        html.Append("<table><tr>");
        foreach (var cell in cells)
            Cell(html, cell.Label, cell.Value, cell.Span);
        html.Append("</tr></table>");
    }

    /// <summary>A labelled box of a row, as wide as <see cref="Span"/> of the row's columns.</summary>
    private readonly record struct Field(string Label, string Value, int Span)
    {
        public static implicit operator Field((string Label, string Value) cell) => new(cell.Label, cell.Value, 1);

        public static implicit operator Field((string Label, string Value, int Span) cell) => new(cell.Label, cell.Value, cell.Span);
    }
}
