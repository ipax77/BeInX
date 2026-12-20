using beinx.db.Services;
using beinx.shared;
using beinx.shared.Interfaces;
using pax.XRechnung.NET;
using pax.XRechnung.NET.AnnotatedDtos;
using System.Globalization;
using System.Xml.Linq;

namespace beinx.Tests;

[TestClass]
public sealed class ZugferdValidationTests
{
    [TestMethod]
    public async Task XRechnungLocalValidationRejectsInvalidTaxScheme()
    {
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        invoice.GlobalTaxScheme = "VAT2";
        var xml = new BlazorInvoiceMapper().ToXml(invoice);

        Assert.IsTrue(XmlInvoiceValidator.Validate(xml).IsValid);
        var result = await XmlInvoiceValidator.ValidateSchematron(xml);

        Assert.IsFalse(result.IsValid);
        Assert.IsTrue(result.Validations.Any(v => v.Code == "BR-CO-04"));
    }

    [TestMethod]
    [DataRow(true, "VAT2")]
    [DataRow(false, "VAT2")]
    [DataRow(true, "VAT")]
    public async Task XRechnungExportUsesLocalValidationAndHonorsSetting(bool validate, string taxScheme)
    {
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        invoice.GlobalTaxScheme = taxScheme;
        var entity = new InvoiceEntity { Id = 1, Info = new InvoiceDtoInfo { InvoiceDto = invoice } };
        var repository = new Repository(entity);
        var config = new Config(new AppConfigDto
        {
            ExportType = ExportType.Xml, ExportValidate = validate, ExportFinalize = true,
            SchematronValidationUri = string.Empty
        });
        var service = new InvoiceService(config, repository, new Pdf(), null!, null!, null!);

        var result = await service.ExportInvoice(1);

        if (validate && taxScheme == "VAT2")
        {
            Assert.Contains("XML Schematron validation failed", result.Error!);
            Assert.Contains("BR-CO-04", result.Error!);
            Assert.IsNull(result.FinalizeResult);
            Assert.IsNull(entity.FinalizeResult);
            Assert.AreEqual(0, repository.Updates);
        }
        else
        {
            Assert.IsNull(result.Error, result.Error);
            Assert.IsNotNull(entity.FinalizeResult);
            Assert.AreEqual(1, repository.Updates);
        }
    }

    [TestMethod]
    [DataRow(19)]
    [DataRow(0)]
    public void GeneratedInvoicePassesFullValidation(int tax)
    {
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        invoice.GlobalTax = tax;
        var result = ZugferdMapper.ValidateZugferdXml(ZugferdMapper.MapToZugferd(invoice));
        Assert.IsTrue(result.IsValid, result.Error ?? string.Join("\n", result.Validations.Select(m => $"{m.Code}: {m.Message}")));
    }

    [TestMethod]
    [DataRow("0.335")]
    [DataRow("0.345")]
    public void MultipleRoundingSensitiveLinesPassAndTotalsMatch(string price)
    {
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        var unitPrice = decimal.Parse(price, CultureInfo.InvariantCulture);
        invoice.InvoiceLines = Enumerable.Range(1, 30).Select(i => new InvoiceLineAnnotationDto
        {
            Id = i.ToString(CultureInfo.InvariantCulture), Name = "Service", QuantityCode = "HUR",
            UnitPrice = unitPrice, Quantity = 1m
        }).ToList();
        var text = ZugferdMapper.MapToZugferd(invoice);
        var result = ZugferdMapper.ValidateZugferdXml(text);
        Assert.IsTrue(result.IsValid, result.Error ?? string.Join("\n", result.Validations.Select(m => $"{m.Code}: {m.Message}")));
        XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
        var xml = XDocument.Parse(text);
        var sum = xml.Descendants(ram + "SpecifiedTradeSettlementLineMonetarySummation")
            .Sum(e => decimal.Parse(e.Element(ram + "LineTotalAmount")!.Value, CultureInfo.InvariantCulture));
        var total = xml.Descendants(ram + "SpecifiedTradeSettlementHeaderMonetarySummation").Single();
        Assert.AreEqual(invoice.InvoiceLines.Sum(line => line.LineTotal), sum);
        Assert.AreEqual(sum, decimal.Parse(total.Element(ram + "LineTotalAmount")!.Value, CultureInfo.InvariantCulture));
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    public async Task ExportValidatesBeforePdfAndHonorsSetting(bool validate, bool valid)
    {
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        if (!valid) invoice.SellerParty.RegistrationName = string.Empty;
        var entity = new InvoiceEntity { Id = 1, Info = new InvoiceDtoInfo { InvoiceDto = invoice } };
        var repository = new Repository(entity);
        var pdf = new Pdf();
        var config = new Config(new AppConfigDto
        {
            ExportType = ExportType.PdfA3, ExportValidate = validate, ExportFinalize = true,
            SchematronValidationUri = "https://unused.invalid"
        });
        var service = new InvoiceService(config, repository, pdf, null!, null!, null!);
        var expectedXml = ZugferdMapper.MapToZugferd(invoice);
        var result = await service.ExportInvoice(1);
        if (validate && !valid)
        {
            Assert.Contains("ZUGFeRD XML validation failed", result.Error!);
            Assert.Contains("BR-06", result.Error!);
            Assert.IsNull(result.FinalizeResult);
            Assert.IsNull(pdf.Xml);
            Assert.AreEqual(0, repository.Updates);
            Assert.IsNull(entity.FinalizeResult);
        }
        else
        {
            Assert.IsNull(result.Error);
            Assert.AreEqual(expectedXml, pdf.Xml);
            Assert.IsNotNull(entity.FinalizeResult);
            Assert.AreEqual(1, repository.Updates);
        }
    }

    [TestMethod]
    [DataRow(ExportType.Pdf)]
    [DataRow(ExportType.XmlAndPdf)]
    [DataRow(ExportType.PdfA3)]
    public async Task UnsupportedConversionsNeverFinalize(ExportType type)
    {
        var mapper = new BlazorInvoiceMapper();
        var xml = mapper.ToXml(ZugferdTests.GetInvoiceAnnDto());
        xml.LegalMonetaryTotal.PrepaidAmount = new() { CurrencyID = "EUR", Value = 119m };
        xml.LegalMonetaryTotal.PayableAmount.Value = 0;
        var dto = mapper.FromXml(xml);
        var entity = new InvoiceEntity { Id = 1, Info = new() { InvoiceDto = dto } };
        var repository = new Repository(entity);
        var config = new Config(new() { ExportType = type, ExportValidate = false, ExportFinalize = true });
        var service = new InvoiceService(config, repository, new Pdf(), null!, null!, null!);
        var result = await service.ExportInvoice(1);
        Assert.AreEqual("ConversionUnavailable", result.Error);
        Assert.IsNull(result.FinalizeResult);
        Assert.IsNull(entity.FinalizeResult);
        Assert.AreEqual(0, repository.Updates);
        Assert.AreEqual(0m, dto.PayableAmount);
    }

    [TestMethod]
    [DataRow(ExportType.Xml, false)]
    [DataRow(ExportType.Xml, true)]
    [DataRow(ExportType.Pdf, false)]
    [DataRow(ExportType.Pdf, true)]
    [DataRow(ExportType.XmlAndPdf, false)]
    [DataRow(ExportType.XmlAndPdf, true)]
    [DataRow(ExportType.PdfA3, false)]
    [DataRow(ExportType.PdfA3, true)]
    public async Task ArchivesExactOutputAfterEmbedding(ExportType type, bool finalize)
    {
        var dto = ZugferdTests.GetInvoiceAnnDto();
        var entity = new InvoiceEntity { Id = 1, Info = new() { InvoiceDto = dto } };
        var pdf = new Pdf();
        var config = new Config(new()
        {
            ExportType = type, ExportFinalize = finalize, ZugferdRelease = ZugferdRelease.V26, PdfLayout = InvoiceLayout.Minimal,
            ShowPaymentQrCode = true
        });
        var service = new InvoiceService(config, new Repository(entity), pdf, null!, null!, null!);
        var output = await service.ExportInvoice(1);
        Assert.IsNotNull(output.FinalizeResult, output.Error);
        Assert.AreEqual(finalize, entity.FinalizeResult != null);
        Assert.AreEqual(type == ExportType.Xml ? null : InvoiceLayout.Minimal, pdf.Layout);
        Assert.AreEqual(type != ExportType.Xml, pdf.ShowPaymentQrCode);
        var bytes = output.FinalizeResult.Blob;
        if (type == ExportType.XmlAndPdf)
        {
            using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
            Assert.HasCount(2, zip.Entries);
            using var xml = zip.Entries.Single(e => e.Name.EndsWith(".xml")).Open();
            using var copy = new MemoryStream();
            await xml.CopyToAsync(copy);
            bytes = copy.ToArray();
        }
        if (type == ExportType.PdfA3) bytes = System.Text.Encoding.UTF8.GetBytes(pdf.Xml!);
        if (type == ExportType.Pdf)
        {
            if (!finalize) return;
            bytes = entity.FinalizeResult!.Blob;
        }
        if (finalize)
        {
            CollectionAssert.AreEqual(bytes, entity.FinalizeResult!.Blob);
            Assert.AreEqual(Convert.ToBase64String(System.Security.Cryptography.SHA1.HashData(bytes)), entity.FinalizeResult.Sha1Hash);
        }
        var target = type == ExportType.PdfA3 ? ZugferdRelease.V26.Target() : InvoiceTargets.XRechnung.V302.Ubl;
        var read = InvoiceReader.ReadModel(System.Text.Encoding.UTF8.GetString(bytes), target);
        Assert.IsNotNull(read.Model, string.Join("\n", read.Diagnostics));
        Assert.AreEqual(119m, read.Model.Totals.PayableAmount.Value);
        if (type is ExportType.Pdf or ExportType.XmlAndPdf)
            Assert.AreEqual("AQID", read.Model.Documents.Single().Attachment!.EmbeddedFile!.Content);
    }

    [TestMethod]
    public async Task NewReleaseRequiresValidationEvenWithLegacySettingOff()
    {
        var dto = ZugferdTests.GetInvoiceAnnDto();
        dto.SellerParty.RegistrationName = "";
        var entity = new InvoiceEntity { Id = 1, Info = new() { InvoiceDto = dto } };
        var pdf = new Pdf();
        var config = new Config(new() { ExportValidate = false, ZugferdRelease = ZugferdRelease.V26 });
        var service = new InvoiceService(config, new Repository(entity), pdf, null!, null!, null!);
        var result = await service.ExportInvoice(1);
        Assert.IsNull(result.FinalizeResult);
        Assert.IsNull(entity.FinalizeResult);
        Assert.IsNull(pdf.Xml);
    }

    [TestMethod]
    public async Task RemoteUblFailurePreventsFinalizationOnlyWhenEnabled()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var entity = new InvoiceEntity { Id = 1, Info = new() { InvoiceDto = ZugferdTests.GetInvoiceAnnDto() } };
        var settings = new AppConfigDto { ExportType = ExportType.Xml, SchematronValidationUri = $"http://127.0.0.1:{port}/" };
        var service = new InvoiceService(new Config(settings), new Repository(entity), new Pdf(), null!, null!, null!);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var request = service.ExportInvoice(1);
        using (var client = await listener.AcceptTcpClientAsync(timeout.Token))
        {
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream);
            Assert.StartsWith("POST ", (await reader.ReadLineAsync(timeout.Token))!);
            await stream.WriteAsync("HTTP/1.1 503 Service Unavailable\r\nContent-Length: 0\r\n\r\n"u8.ToArray());
        }
        Assert.IsNull((await request).FinalizeResult);
        Assert.IsNull(entity.FinalizeResult);
        listener.Stop();
        settings.ExportValidate = false;
        Assert.IsNotNull((await service.ExportInvoice(1)).FinalizeResult);
    }

    [TestMethod]
    [DataRow(ExportType.Pdf)]
    [DataRow(ExportType.XmlAndPdf)]
    [DataRow(ExportType.PdfA3)]
    public async Task PaidInvoicesSuppressPaymentQr(ExportType type)
    {
        var entity = new InvoiceEntity { Id = 1, IsPaid = true, Info = new() { InvoiceDto = ZugferdTests.GetInvoiceAnnDto() } };
        var pdf = new Pdf();
        var config = new Config(new() { ExportType = type, ShowPaymentQrCode = true });
        var service = new InvoiceService(config, new Repository(entity), pdf, null!, null!, null!);
        var output = await service.ExportInvoice(1);
        Assert.IsNotNull(output.FinalizeResult, output.Error);
        Assert.IsFalse(pdf.ShowPaymentQrCode);
    }

    private sealed class Pdf : IPdfJsInterop
    {
        public string? Xml { get; private set; }
        public InvoiceLayout? Layout { get; private set; }
        public bool ShowPaymentQrCode { get; private set; }
        public ValueTask<byte[]> CreateInvoicePdfA3Bytes(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText,
            InvoiceConversion? amounts, InvoiceOptions options)
        {
            Xml = xmlText;
            return CreateInvoicePdfBytes(invoice, cultureName, amounts, options);
        }
        public ValueTask<string> CreateInvoicePdf(BlazorInvoiceDto invoice, string cultureName, InvoiceOptions options) => throw new NotSupportedException();
        public ValueTask<byte[]> CreateInvoicePdfBytes(BlazorInvoiceDto invoice, string cultureName,
            InvoiceConversion? amounts, InvoiceOptions options)
        {
            Layout = options.Layout;
            ShowPaymentQrCode = options.ShowPaymentQrCode;
            return ValueTask.FromResult(new byte[] { 1, 2, 3 });
        }
        public ValueTask<string> CreateInvoicePdfA3(BlazorInvoiceDto invoice, string cultureName, string hexId, string xmlText, InvoiceOptions options) => throw new NotSupportedException();
        public ValueTask<string?> GetXmlString(byte[] pdfBytes) => throw new NotSupportedException();
        public ValueTask<PdfInvoiceInspection> InspectInvoice(byte[] pdfBytes) => throw new NotSupportedException();
    }

    private sealed class Config(AppConfigDto config) : IConfigService
    {
        public event Action<AppConfigDto>? OnUpdate { add { } remove { } }
        public Task<AppConfigDto> GetConfig() => Task.FromResult(config);
        public List<CultureInfo> GetSupportedCultures() => [];
        public Task UpdateConfig(AppConfigDto configDto) => throw new NotSupportedException();
        public Task Reload() => throw new NotSupportedException();
        public Task<bool> IsBackupNeeded() => throw new NotSupportedException();
    }

    private sealed class Repository(InvoiceEntity entity) : IInvoiceRepository
    {
        public int Updates { get; private set; }
        public Task<InvoiceEntity?> GetByIdAsync(int id) => Task.FromResult<InvoiceEntity?>(entity);
        public Task UpdateAsync(int id, InvoiceDtoInfo info) { Updates++; return Task.CompletedTask; }
        public Task<int> CreateAsync(InvoiceDtoInfo dto, bool isImported = false) => throw new NotSupportedException();
        public Task DeleteAsync(int id) => throw new NotSupportedException();
        public Task<List<InvoiceEntity>> GetAllAsync() => throw new NotSupportedException();
        public Task<List<InvoiceEntity>> FindByYearAsync(int year) => throw new NotSupportedException();
        public Task SetPaidAsync(int id, bool isPaid) => throw new NotSupportedException();
        public Task<InvoicePage> GetPageAsync(InvoicesRequest request) => throw new NotSupportedException();
        public Task FinalizeAsync(int id, FinalizeResult result)
        {
            entity.FinalizeResult = result;
            Updates++;
            return Task.CompletedTask;
        }
        public Task<List<InvoiceListItem>> GetListAsync(int limit = 50, int offset = 0) => throw new NotSupportedException();
        public Task<int> GetCountAsync() => throw new NotSupportedException();
        public Task<List<InvoiceListItem>> GetFilteredListAsync(InvoicesRequest request) => throw new NotSupportedException();
        public Task<int> GetFilteredListCountAsync(InvoicesRequest request) => throw new NotSupportedException();
        public Task<int> GetCountByYearAsync(int year) => throw new NotSupportedException();
        public Task<int> GetCountByPaidStatusAsync(bool isPaid) => throw new NotSupportedException();
        public Task ClearAsync() => throw new NotSupportedException();
    }
}
