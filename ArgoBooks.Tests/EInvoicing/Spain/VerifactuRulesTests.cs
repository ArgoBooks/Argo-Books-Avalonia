using System.Globalization;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Spanish;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Spain;

/// <summary>The parts of VERI*FACTU that are the same for every business, checked against the AEAT's published examples.</summary>
public class VerifactuRulesTests
{
    // Veri-Factu_especificaciones_huella_hash_registros.pdf, examples 1 and 2 (RegistroAlta) and 3 (RegistroAnulacion).
    private const string FirstHuella = "3C464DAF61ACB827C65FDA19F352A4E3BDC2C640E9E9FC4CC058073F38F12F60";
    private const string SecondHuella = "F7B94CFD8924EDFF273501B01EE5153E4CE8F259766F88CF6ACB8935802A2B97";
    private const string CancellationHuella = "177547C0D57AC74748561D054A9CEC14B4C4EA23D1BEFD6F2E69E3A388F90C68";

    [Fact]
    public void AltaHuella_OfTheFirstRecord_MatchesTheAeatsExample() =>
        Assert.Equal(FirstHuella, Verifactu.AltaHuella("89890001K", "12345678/G33", new DateTime(2024, 1, 1), "F1", 12.35m, 123.45m, null,
            "2024-01-01T19:20:30+01:00"));

    [Fact]
    public void AltaHuella_ChainedToTheFirst_MatchesTheAeatsExample() =>
        Assert.Equal(SecondHuella, Verifactu.AltaHuella("89890001K", "12345679/G34", new DateTime(2024, 1, 1), "F1", 12.35m, 123.45m, FirstHuella,
            "2024-01-01T19:20:35+01:00"));

    [Fact]
    public void AnulacionHuella_ChainedToTheSecond_MatchesTheAeatsExample() =>
        Assert.Equal(CancellationHuella, Verifactu.AnulacionHuella("89890001K", "12345679/G34", new DateTime(2024, 1, 1), SecondHuella,
            "2024-01-01T19:20:40+01:00"));

    [Fact]
    public void AltaHuella_TrimsTheNifAndNumber_AsTheSpecificationAsks() =>
        Assert.Equal(FirstHuella, Verifactu.AltaHuella(" 89890001K ", " 12345678/G33 ", new DateTime(2024, 1, 1), "F1", 12.35m, 123.45m, null,
            "2024-01-01T19:20:30+01:00"));

    [Fact]
    public void RecordXml_CarriesTheFingerprintOfItsOwnFields_ChainedToThePreviousRecord()
    {
        var system = new VerifactuSystem(new VerifactuParty("Evan Di Placido", null, "CA", "06", "123456789"), "2.0.28", "01", MultipleTaxpayers: true);
        var alta = new VerifactuAlta
        {
            Id = new VerifactuInvoiceId("89890001K", "12345679/G34", new DateTime(2024, 1, 1)),
            IssuerName = "CERTIFICADO UNO TELEMATICAS",
            InvoiceType = "F1",
            Description = "Descripc",
            Recipients = [new VerifactuParty("Certificado Dos Telematicas", "99999910G")],
            Lines = [new VerifactuLine("01", "S1", null, 21m, 58.79m, 12.35m)],
            CuotaTotal = 12.35m,
            ImporteTotal = 123.45m,
            Previous = (new VerifactuInvoiceId("89890001K", "12345678/G33", new DateTime(2024, 1, 1)), FirstHuella),
            System = system,
            RecordTime = "2024-01-01T19:20:35+01:00"
        };

        var huella = VerifactuXml.Huella(alta);
        var xml = VerifactuXml.Alta(alta, huella);

        Assert.Equal(SecondHuella, huella);
        Assert.Equal(SecondHuella, xml.Element(VerifactuXml.Sf + "Huella")!.Value);
        var previous = xml.Element(VerifactuXml.Sf + "Encadenamiento")!.Element(VerifactuXml.Sf + "RegistroAnterior")!;
        Assert.Equal(["89890001K", "12345678/G33", "01-01-2024", FirstHuella], previous.Elements().Select(e => e.Value));
        Assert.Equal("01", xml.Element(VerifactuXml.Sf + "TipoHuella")!.Value);
        Assert.Equal(["CuotaTotal", "ImporteTotal", "Encadenamiento", "SistemaInformatico", "FechaHoraHusoGenRegistro", "TipoHuella", "Huella"],
            xml.Elements().SkipWhile(e => e.Name.LocalName != "CuotaTotal").Select(e => e.Name.LocalName));
        Assert.Empty(VerifactuSchemas.Validate(xml));
    }

    [Fact]
    public void FirstRecord_SaysSo_InsteadOfQuotingAnEarlierOne()
    {
        var system = new VerifactuSystem(new VerifactuParty("Evan Di Placido", null, "CA", "06", "123456789"), "2.0.28", "01", MultipleTaxpayers: true);
        var cancellation = new VerifactuAnulacion
        {
            Id = new VerifactuInvoiceId("89890001K", "12345679/G34", new DateTime(2024, 1, 1)),
            System = system,
            RecordTime = "2024-01-01T19:20:40+01:00"
        };

        var xml = VerifactuXml.Anulacion(cancellation, VerifactuXml.Huella(cancellation));

        Assert.Equal("S", xml.Element(VerifactuXml.Sf + "Encadenamiento")!.Element(VerifactuXml.Sf + "PrimerRegistro")!.Value);
        Assert.Equal("12345679/G34", xml.Descendants(VerifactuXml.Sf + "NumSerieFacturaAnulada").Single().Value);
        Assert.Empty(VerifactuSchemas.Validate(xml));
    }

    [Fact]
    public void QrUrl_MatchesTheAeatsExample()
    {
        // DetalleEspecificacTecnCodigoQRfactura.pdf gives this address for a VERI*FACTU invoice in production.
        const string example = "https://www2.agenciatributaria.gob.es/wlpl/TIKE-CONT/ValidarQR?nif=89890001K&numserie=12345678-G33&fecha=01-09-2024&importe=241.4";

        var url = Verifactu.QrUrl("89890001K", "12345678-G33", new DateTime(2024, 9, 1), 241.4m, EInvoiceEnvironment.Production);

        Assert.Equal(example[..example.IndexOf("&importe=", StringComparison.Ordinal)], url[..url.IndexOf("&importe=", StringComparison.Ordinal)]);
        Assert.Equal(241.4m, decimal.Parse(url[(url.IndexOf("&importe=", StringComparison.Ordinal) + 9)..], CultureInfo.InvariantCulture));
    }

    [Fact]
    public void QrUrl_EncodesTheNumber_AndUsesTheTestHostForTestRecords()
    {
        // The same document's example: an ampersand in the number goes as %26.
        var url = Verifactu.QrUrl("89890001K", "12345678&G33", new DateTime(2024, 9, 1), 241.4m, EInvoiceEnvironment.Test);

        Assert.StartsWith("https://prewww2.aeat.es/wlpl/TIKE-CONT/ValidarQR?nif=89890001K&numserie=12345678%26G33&fecha=01-09-2024&importe=", url);
    }

    [Theory]
    [InlineData(2024, 1, 1, 18, 20, 30, "2024-01-01T19:20:30+01:00")]
    [InlineData(2026, 7, 15, 8, 0, 0, "2026-07-15T10:00:00+02:00")]
    [InlineData(2027, 3, 28, 0, 30, 0, "2027-03-28T01:30:00+01:00")]
    [InlineData(2027, 3, 28, 1, 30, 0, "2027-03-28T03:30:00+02:00")]
    [InlineData(2026, 10, 25, 0, 30, 0, "2026-10-25T02:30:00+02:00")]
    [InlineData(2026, 10, 25, 1, 30, 0, "2026-10-25T02:30:00+01:00")]
    public void RecordTime_GivesSpainsOffsetAtTheMoment_EvenInTheHourThatRepeats(int year, int month, int day, int hour, int minute, int second, string expected) =>
        Assert.Equal(expected, Verifactu.RecordTime(new DateTimeOffset(year, month, day, hour, minute, second, TimeSpan.Zero)));

    [Theory]
    [InlineData("F2027-0001", true)]
    [InlineData("12345678/G33", true)]
    [InlineData("12345678&G33", true)]
    [InlineData("", false)]
    [InlineData("F2027<1>", false)]
    [InlineData("F2027=1", false)]
    [InlineData("Nº 1", false)]
    public void IsValidNumber_TakesPrintableAsciiWithoutTheAeatsForbiddenCharacters(string number, bool valid) =>
        Assert.Equal(valid, SpainModule.IsValidNumber(number));

    [Fact]
    public void IsValidNumber_StopsAtSixtyCharacters()
    {
        Assert.True(SpainModule.IsValidNumber(new string('1', 60)));
        Assert.False(SpainModule.IsValidNumber(new string('1', 61)));
    }

    [Theory]
    [InlineData(21, 2027, 3, 10, true)]
    [InlineData(10, 2027, 3, 10, true)]
    [InlineData(4, 2027, 3, 10, true)]
    [InlineData(0, 2027, 3, 10, true)]
    [InlineData(5, 2023, 6, 1, true)]
    [InlineData(5, 2027, 3, 10, false)]
    [InlineData(7.5, 2024, 11, 15, true)]
    [InlineData(2, 2025, 1, 1, false)]
    [InlineData(16, 2027, 3, 10, false)]
    public void IsAllowedRate_FollowsTheRatesInForceOnTheDay(decimal rate, int year, int month, int day, bool allowed) =>
        Assert.Equal(allowed, SpainModule.IsAllowedRate(rate, new DateOnly(year, month, day)));

    [Fact]
    public void Fault_FromTheAeatsExample_IsTheBusinesssToFix_WithItsCode()
    {
        // Veri-Factu_Descripcion_SWeb.pdf, the SOAP fault for a NIF the census doesn't know.
        var answer = XDocument.Parse(FakeAeat.Fault(false, "Codigo[4104].El NIF del titular en la cabecera no está identificado. NIF:iii. NOMBRE_RAZON:xxx"));

        var fault = VerifactuXml.Fault(answer)!;
        var problem = VerifactuMessages.Problem(VerifactuMessages.CodeInFault(fault.Text), fault.Text);

        Assert.False(fault.ServerSide);
        Assert.Equal("4104", VerifactuMessages.CodeInFault(fault.Text));
        Assert.Equal("AEAT 4104", problem.Code);
        Assert.Equal(VerifactuMessages.OwnNifUnknown, problem.Meaning);
        Assert.StartsWith("Codigo[4104]", problem.SystemText);
    }

    [Fact]
    public void Fault_OnTheAeatsSide_IsMarkedForSendingAgain()
    {
        var fault = VerifactuXml.Fault(XDocument.Parse(FakeAeat.Fault(true, "Codigo[3500].Error técnico de base de datos")))!;

        Assert.True(fault.ServerSide);
        Assert.True(VerifactuMessages.IsTechnical(VerifactuMessages.CodeInFault(fault.Text)));
        Assert.False(VerifactuMessages.IsTechnical("4104"));
    }

    [Fact]
    public void Answer_ReadsTheReceiptThePauseAndEachLine()
    {
        var answer = VerifactuXml.Answer(XDocument.Parse(AnswerWithTwoLines))!;

        Assert.Equal(("A-YDSW8NLFLANWPM", 90, "ParcialmenteCorrecto"), (answer.Csv, answer.WaitSeconds, answer.SendState));
        Assert.Equal(2, answer.Lines.Count);
        Assert.Equal(("89890001K", "12345678/G33", "01-01-2024", false, "AceptadoConErrores", "2001"),
            (answer.Lines[0].Nif, answer.Lines[0].Number, answer.Lines[0].IssueDate, answer.Lines[0].Cancellation, answer.Lines[0].State, answer.Lines[0].Code));
        Assert.Equal((true, "Incorrecto", "3000", "Correcta"),
            (answer.Lines[1].Cancellation, answer.Lines[1].State, answer.Lines[1].Code, answer.Lines[1].DuplicateState));
        Assert.Contains("RespuestaLinea", answer.Lines[0].Xml);
    }

    [Fact]
    public void Problem_ForACodeTheAppKnows_SaysWhatToFix_AndKeepsTheAeatsWords()
    {
        var problem = VerifactuMessages.Problem("2001", "El NIF del bloque Destinatarios no está identificado en el censo de la AEAT.");

        Assert.Equal(VerifactuMessages.CustomerNotInCensus, problem.Meaning);
        Assert.Equal(EInvoiceFieldTarget.Customer, problem.Field!.Target);
        Assert.Equal("El NIF del bloque Destinatarios no está identificado en el censo de la AEAT.", problem.SystemText);
    }

    [Fact]
    public void Problem_ForAnUnknownCode_FallsBackToTheAeatsText()
    {
        var problem = VerifactuMessages.Problem("1999", "Otro error.");

        Assert.Equal(VerifactuMessages.Refused, problem.Meaning);
        Assert.Equal("Otro error.", problem.SystemText);
    }

    // Modelled on RespuestaSuministro.xsd and the example answers in Veri-Factu_Descripcion_SWeb.pdf.
    private const string AnswerWithTwoLines = """
        <env:Envelope xmlns:env="http://schemas.xmlsoap.org/soap/envelope/"><env:Body>
        <tikR:RespuestaRegFactuSistemaFacturacion xmlns:tikR="https://www2.agenciatributaria.gob.es/static_files/common/internet/dep/aplicaciones/es/aeat/tike/cont/ws/RespuestaSuministro.xsd" xmlns:tik="https://www2.agenciatributaria.gob.es/static_files/common/internet/dep/aplicaciones/es/aeat/tike/cont/ws/SuministroInformacion.xsd">
        <tikR:CSV>A-YDSW8NLFLANWPM</tikR:CSV>
        <tikR:DatosPresentacion><tik:NIFPresentador>89890001K</tik:NIFPresentador><tik:TimestampPresentacion>2024-01-01T19:20:40+01:00</tik:TimestampPresentacion></tikR:DatosPresentacion>
        <tikR:Cabecera><tik:ObligadoEmision><tik:NombreRazon>CERTIFICADO UNO TELEMATICAS</tik:NombreRazon><tik:NIF>89890001K</tik:NIF></tik:ObligadoEmision></tikR:Cabecera>
        <tikR:TiempoEsperaEnvio>90</tikR:TiempoEsperaEnvio><tikR:EstadoEnvio>ParcialmenteCorrecto</tikR:EstadoEnvio>
        <tikR:RespuestaLinea><tikR:IDFactura><tik:IDEmisorFactura>89890001K</tik:IDEmisorFactura><tik:NumSerieFactura>12345678/G33</tik:NumSerieFactura><tik:FechaExpedicionFactura>01-01-2024</tik:FechaExpedicionFactura></tikR:IDFactura>
        <tikR:Operacion><tik:TipoOperacion>Alta</tik:TipoOperacion></tikR:Operacion><tikR:EstadoRegistro>AceptadoConErrores</tikR:EstadoRegistro>
        <tikR:CodigoErrorRegistro>2001</tikR:CodigoErrorRegistro><tikR:DescripcionErrorRegistro>El NIF del bloque Destinatarios no está identificado en el censo de la AEAT.</tikR:DescripcionErrorRegistro></tikR:RespuestaLinea>
        <tikR:RespuestaLinea><tikR:IDFactura><tik:IDEmisorFactura>89890001K</tik:IDEmisorFactura><tik:NumSerieFactura>12345679/G34</tik:NumSerieFactura><tik:FechaExpedicionFactura>01-01-2024</tik:FechaExpedicionFactura></tikR:IDFactura>
        <tikR:Operacion><tik:TipoOperacion>Anulacion</tik:TipoOperacion></tikR:Operacion><tikR:EstadoRegistro>Incorrecto</tikR:EstadoRegistro>
        <tikR:CodigoErrorRegistro>3000</tikR:CodigoErrorRegistro><tikR:DescripcionErrorRegistro>Registro de facturación duplicado.</tikR:DescripcionErrorRegistro>
        <tikR:RegistroDuplicado><tik:IdPeticionRegistroDuplicado>202401011234567</tik:IdPeticionRegistroDuplicado><tik:EstadoRegistroDuplicado>Correcta</tik:EstadoRegistroDuplicado></tikR:RegistroDuplicado></tikR:RespuestaLinea>
        </tikR:RespuestaRegFactuSistemaFacturacion></env:Body></env:Envelope>
        """;
}
