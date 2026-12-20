using System.Reflection;
using System.Text.Json;
using System.Xml.Serialization;
using System.Xml.Linq;
using beinx.db.Services;
using beinx.loc;
using beinx.shared;
using beinx.shared.Interfaces;
using beinx.web;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Localization;
using pax.BBToast;
using pax.XRechnung.NET;

namespace beinx.Tests;

[TestClass]
public sealed class InvoiceImportValidationTests
{
    [TestMethod]
    [DataRow(ZugferdRelease.V233, PdfComparison.Completed)]
    [DataRow(ZugferdRelease.V26, PdfComparison.Completed)]
    [DataRow(ZugferdRelease.V233, PdfComparison.Unavailable)]
    [DataRow(ZugferdRelease.V26, PdfComparison.Unavailable)]
    public async Task ReviewFollowsTheSelectedSourceAndGuardsTheSaveHandler(ZugferdRelease release, PdfComparison comparison)
    {
        var component = CreateComponent();
        var service = new RecordingService();
        SetProperty(component, "InvoiceService", service);
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        var xml = InvoiceWriter.Export(invoice.Snapshot(), release.Target()).Xml!;
        var pdf = new PdfInvoiceInspection(xml, comparison, comparison == PdfComparison.Completed
            ? [new("BT-10", "Buyer reference", invoice.BuyerParty.BuyerReference!)] : []);

        await Invoke(component, "ValidatePdf", pdf);
        await Invoke(component, "Import");
        await Invoke(component, "SelectSource", release.Target());
        await Invoke(component, "Import");
        Assert.IsEmpty(service.Saved);
        SetProperty(component, "Confirmed", true);
        await Invoke(component, "Import");
        var saved = service.Saved.Single();
        Assert.AreEqual(xml, saved.Source!.Xml);
        Assert.AreSame(release.Target(), saved.Source.Target);

        // Changing the selected release or replacing the input invalidates confirmation.
        await Invoke(component, "SelectSource", release.Target());
        await Invoke(component, "Import");
        SetProperty(component, "Confirmed", true);
        await Invoke(component, "ValidatePdf", pdf);
        await Invoke(component, "SelectSource", release.Target());
        await Invoke(component, "Import");
        Assert.HasCount(1, service.Saved);
        await Invoke(component, "ValidatePdf", pdf with { Comparison = PdfComparison.Completed, Findings = [] });
        await Invoke(component, "SelectSource", release.Target());
        await Invoke(component, "Import");
        Assert.HasCount(2, service.Saved);
    }

    [TestMethod]
    public async Task EarlierFileCannotReenableImportAfterResetOrReplacement()
    {
        var component = CreateComponent();
        var file = new DelayedFile(System.Text.Encoding.UTF8.GetBytes(CreateXml(false).ToString()));
        var read = Invoke(component, "LoadFile", new InputFileChangeEventArgs([file]));
        Assert.IsFalse(read.IsCompleted);
        var replacement = new DelayedFile([]) { Name = "unsupported.txt" };
        await Invoke(component, "LoadFile", new InputFileChangeEventArgs([replacement]));
        file.Resume.SetResult();
        await read;
        Assert.AreEqual("ImportUnsupported", ResultProperty(component, "Message"));
        await AssertImportBlocked(component);
    }

    [TestMethod]
    public async Task ConfirmationCannotOverrideInvalidXmlOrMissingAttachment()
    {
        var component = CreateComponent();
        var service = new RecordingService();
        SetProperty(component, "InvoiceService", service);
        var invalid = CreateXml(true);
        invalid.Descendants().Single(e => e.Name.LocalName == "GrandTotalAmount").Value = "999.00";
        await Invoke(component, "ValidatePdf", new PdfInvoiceInspection(invalid.ToString(), PdfComparison.Unavailable, []));
        await Invoke(component, "SelectSource", InvoiceTargets.Zugferd.V233.En16931);
        Assert.IsFalse(Validation(component).IsValid);
        SetProperty(component, "Confirmed", true);
        await Invoke(component, "Import");
        await Invoke(component, "ValidatePdf", new PdfInvoiceInspection(null, PdfComparison.MissingInvoice, []));
        await Invoke(component, "Import");
        Assert.IsEmpty(service.Saved);
    }

    [TestMethod]
    [DataRow("VAT")]
    [DataRow("VAT2")]
    public async Task ImportAndEditReportSameXRechnungFindings(string scheme)
    {
        var component = CreateComponent();
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        invoice.GlobalTaxScheme = scheme;
        var xmlInvoice = new BlazorInvoiceMapper().ToXml(invoice);
        var editResult = await XmlInvoiceValidator.ValidateSchematron(xmlInvoice);

        await Invoke(component, "ValidateXml", XmlInvoiceWriter.Serialize(xmlInvoice));
        var importResult = Validation(component);

        CollectionAssert.AreEquivalent(
            editResult.Validations.Select(v => $"{v.Code}: {v.Severity}: {v.Message}").ToArray(),
            importResult.Validations.Select(v => $"{v.Code}: {v.Severity}: {v.Message}").ToArray());
        Assert.IsFalse(importResult.Validations.Any(v => v.Code is "UBL-CR-520" or "UBL-CR-521"));
        var generated = XDocument.Parse(XmlInvoiceWriter.Serialize(xmlInvoice));
        Assert.HasCount(2, generated.Descendants().Where(e => e.Name.LocalName is "StartDate" or "EndDate").ToList());
        Assert.IsFalse(generated.Descendants().Any(e => e.Name.LocalName is "StartTime" or "EndTime"));
        if (scheme == "VAT2")
        {
            CollectionAssert.AreEquivalent(
                new[] { "BR-S-02", "BR-47", "BR-48", "BR-CO-17", "BR-CO-04" },
                importResult.Validations.Where(v => v.Severity == System.Xml.Schema.XmlSeverityType.Error)
                    .Select(v => v.Code).ToArray());
        }
        else
            Assert.IsTrue(importResult.IsValid);
    }

    [TestMethod]
    [DataRow(false, true)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    [DataRow(true, false)]
    public async Task XmlImportValidatesOriginalDocument(bool zugferd, bool valid)
    {
        var component = CreateComponent();
        var xml = CreateXml(zugferd);
        if (!valid)
        {
            foreach (var code in xml.Descendants().Where(e =>
                zugferd ? e.Name.LocalName == "TypeCode" && e.Value == "VAT"
                : e.Name.LocalName == "TaxScheme").ToList())
            {
                if (zugferd) code.Value = "VAT2";
                else code.Elements().Single(e => e.Name.LocalName == "ID").Value = "VAT2";
            }
        }

        await Invoke(component, "ValidateXml", xml.ToString());
        if (zugferd) await Invoke(component, "SelectSource", InvoiceTargets.Zugferd.V233.En16931);

        var result = Validation(component);
        Assert.AreEqual(valid, result.IsValid, result.Error ?? string.Join("\n", result.Validations.Select(v => v.Message)));
        Assert.Contains(zugferd ? "ZUGFeRD" : "XRechnung", result.Conformity!);
        if (valid)
            Assert.IsNotNull(ResultProperty(component, "InvoiceDto"));
        else
        {
            Assert.IsTrue(result.Validations.Any(v => v.Severity == System.Xml.Schema.XmlSeverityType.Error));
            Assert.IsNull(ResultProperty(component, "InvoiceDto"));
            await AssertImportBlocked(component);
        }
    }

    [TestMethod]
    public async Task ValidPrepaymentIsReadableButNotEditableInBeInX()
    {
        var component = CreateComponent();
        var model = new BlazorInvoiceMapper().ToXml(ZugferdTests.GetInvoiceAnnDto());
        model.LegalMonetaryTotal.PrepaidAmount = new() { CurrencyID = "EUR", Value = 119m };
        model.LegalMonetaryTotal.PayableAmount.Value = 0m;
        var xml = ZugferdXmlWriter.Serialize(model);
        Assert.IsTrue(ZugferdXmlReader.Read(xml).IsSuccess);
        await Invoke(component, "ValidateXml", xml);
        await Invoke(component, "SelectSource", InvoiceTargets.Zugferd.V233.En16931);
        Assert.IsTrue(Validation(component).IsValid);
        Assert.IsNull(ResultProperty(component, "InvoiceDto"));
        Assert.AreEqual("ConversionUnavailable", ResultProperty(component, "Message"));
        await AssertImportBlocked(component);
    }

    [TestMethod]
    public async Task ZugferdImportRejectsTotalsThatConversionWouldRecalculate()
    {
        var component = CreateComponent();
        var xml = CreateXml(true);
        xml.Descendants().Single(e => e.Name.LocalName == "GrandTotalAmount").Value = "999.00";

        await Invoke(component, "ValidateXml", xml.ToString());
        await Invoke(component, "SelectSource", InvoiceTargets.Zugferd.V233.En16931);

        Assert.IsFalse(Validation(component).IsValid);
        Assert.IsTrue(Validation(component).Validations.Any(v => v.Message.Contains("[BR-CO-16]", StringComparison.Ordinal)),
            string.Join("\n", Validation(component).Validations.Select(v => $"{v.Code}: {v.Message}")));
        Assert.IsNull(ResultProperty(component, "InvoiceDto"));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task SchemaErrorsAreReportedBeforeMapping(bool zugferd)
    {
        var component = CreateComponent();
        var xml = CreateXml(zugferd);
        xml.Root!.Add(new XElement(xml.Root.Name.Namespace + "UnexpectedElement"));

        await Invoke(component, "ValidateXml", xml.ToString());
        if (zugferd) await Invoke(component, "SelectSource", InvoiceTargets.Zugferd.V233.En16931);

        Assert.IsFalse(Validation(component).IsValid);
        Assert.IsTrue(Validation(component).Validations.Any(v => v.Severity == System.Xml.Schema.XmlSeverityType.Error));
        Assert.IsNull(ResultProperty(component, "InvoiceDto"));
    }

    [TestMethod]
    public async Task InvalidInputClearsPreviouslyValidatedInvoice()
    {
        var component = CreateComponent();
        await Invoke(component, "ValidateXml", CreateXml(false).ToString());
        Assert.IsNotNull(ResultProperty(component, "InvoiceDto"));

        await Invoke(component, "ValidateXml", "<unknown />");

        Assert.IsNull(ResultProperty(component, "InvoiceDto"));
        await AssertImportBlocked(component);
    }

    [TestMethod]
    [DataRow("VAT", true)]
    [DataRow("VAT2", false)]
    public async Task JsonImportUsesLocalXRechnungValidation(string scheme, bool valid)
    {
        var component = CreateComponent();
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        invoice.GlobalTaxScheme = scheme;

        invoice.PaymentMeans.BankName = "Example Bank";
        invoice.SellerParty.PdfSubtitle = "IT Dienstleistungen";
        await Invoke(component, "ValidateJson", invoice);

        Assert.AreEqual(valid, Validation(component).IsValid);
        var result = (BlazorInvoiceDto?)ResultProperty(component, "InvoiceDto");
        Assert.AreEqual(valid, result != null);
        if (valid)
        {
            Assert.AreEqual("Example Bank", result!.PaymentMeans.BankName);
            Assert.AreEqual("IT Dienstleistungen", result.SellerParty.PdfSubtitle);
            Assert.DoesNotContain("IT Dienstleistungen", (string)ResultProperty(component, "XmlText")!);
            Assert.AreEqual(invoice.PaymentMeans.Name, result.PaymentMeans.Name);
            Assert.DoesNotContain("Example Bank", (string)ResultProperty(component, "XmlText")!);
        }
    }

    [TestMethod]
    public async Task OriginalLineTimesStillTriggerWarnings()
    {
        var xml = CreateXml(false);
        var end = xml.Descendants().Single(e => e.Name.LocalName == "EndDate");
        end.AddBeforeSelf(new XElement(end.Name.Namespace + "StartTime", "08:00:00"));
        end.AddAfterSelf(new XElement(end.Name.Namespace + "EndTime", "09:00:00"));
        var component = CreateComponent();
        await Invoke(component, "ValidateXml", xml.ToString());
        var codes = Validation(component).Validations.Select(v => v.Code).ToList();
        CollectionAssert.Contains(codes, "UBL-CR-520");
        CollectionAssert.Contains(codes, "UBL-CR-521");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void SingleBoundaryIsADate(bool start)
    {
        var dto = ZugferdTests.GetInvoiceAnnDto();
        if (start) dto.InvoiceLines[0].EndDate = null;
        else dto.InvoiceLines[0].StartDate = null;
        var xml = XDocument.Parse(XmlInvoiceWriter.Serialize(new BlazorInvoiceMapper().ToXml(dto)));
        var period = xml.Descendants().Single(e => e.Name.LocalName == "InvoicePeriod");
        Assert.AreEqual(start ? "StartDate" : "EndDate", period.Elements().Single().Name.LocalName);
    }

    [TestMethod]
    public async Task MissingSellerIdentifiers()
    {
        var dto = ZugferdTests.GetInvoiceAnnDto();
        dto.SellerParty.PartyTaxSchemes.Clear();
        dto.SellerParty.CompanyId = null;
        var result = await XmlInvoiceValidator.ValidateSchematron(new BlazorInvoiceMapper().ToXml(dto));
        Assert.IsTrue(result.Validations.Any(v => v.Code == "BR-CO-26"));
    }

    [TestMethod]
    [DataRow(ZugferdRelease.V233)]
    [DataRow(ZugferdRelease.V26)]
    public async Task SharedIdentifierRequiresAChoiceAndKeepsTheOriginalRelease(ZugferdRelease release)
    {
        var component = CreateComponent();
        var model = ZugferdTests.GetInvoiceAnnDto().Snapshot();
        var xml = InvoiceWriter.Export(model, release.Target()).Xml!;
        await Invoke(component, "ValidateXml", xml);
        Assert.IsNull(ResultProperty(component, "InvoiceDto"));
        await AssertImportBlocked(component);
        await Invoke(component, "SelectSource", release.Target());
        var dto = (BlazorInvoiceDto)ResultProperty(component, "InvoiceDto")!;
        Assert.AreSame(release.Target(), dto.Source!.Target);
        var saved = JsonSerializer.Deserialize<BlazorInvoiceDto>(JsonSerializer.Serialize(dto, InvoiceJson.Options), InvoiceJson.Options)!;
        var snapshot = saved.Snapshot();
        Assert.AreEqual(InvoiceReader.ReadModel(xml, release.Target()).Model, snapshot);
        var other = release == ZugferdRelease.V26 ? ZugferdRelease.V233 : ZugferdRelease.V26;
        Assert.IsTrue(InvoiceWriter.Export(snapshot, other.Target()).IsSuccess);
        Assert.AreEqual(xml, InvoiceWriter.Export(snapshot, release.Target()).Xml);
        Assert.AreSame(release.Target(), saved.Source!.Target);
        await Invoke(component, "ValidateXml", "<unknown />");
        await Invoke(component, "SelectSource", release.Target());
        Assert.IsNull(ResultProperty(component, "InvoiceDto"));
    }

    [TestMethod]
    public async Task UnsupportedStandaloneRemittanceDoesNotFallBackOrLoseTheOriginal()
    {
        var dto = ZugferdTests.GetInvoiceAnnDto();
        dto.PaymentMeans.PaymentId = "Ref-83";
        var current = ZugferdRelease.V26.Target();
        var xml = XDocument.Parse(InvoiceWriter.Export(dto.Snapshot(), current).Xml!);
        xml.Descendants().Single(e => e.Name.LocalName == "SpecifiedTradeSettlementPaymentMeans").Remove();
        var source = xml.ToString();
        var read = InvoiceReader.ReadModel(source, current);
        Assert.IsNotNull(read.Model, string.Join("\n", read.Diagnostics));
        Assert.AreEqual("Ref-83", read.Model.StandalonePaymentReference);
        var older = InvoiceWriter.Export(read.Model, ZugferdRelease.V233.Target());
        Assert.IsNull(older.Xml);
        Assert.IsTrue(older.Diagnostics.Any(d => d.Term == "BT-83"));
        var again = InvoiceWriter.Export(read.Model, current);
        Assert.AreEqual(read.Model, InvoiceReader.ReadModel(again.Xml!, current).Model);

        var component = CreateComponent();
        await Invoke(component, "ValidateXml", source);
        await Invoke(component, "SelectSource", current);
        Assert.IsTrue(Validation(component).IsValid);
        Assert.IsNull(ResultProperty(component, "InvoiceDto"));
        await AssertImportBlocked(component);
    }

    [TestMethod]
    public async Task StandardInvoiceRoundTrips()
    {
        var folder = Environment.GetEnvironmentVariable("BEINX_UBL_SAMPLES");
        if (string.IsNullOrEmpty(folder))
            Assert.Inconclusive("Set BEINX_UBL_SAMPLES to the library’s standard UBL sample directory.");
        var mapper = new BlazorInvoiceMapper();
        var serializer = new XmlSerializer(typeof(pax.XRechnung.NET.XmlModels.XmlInvoice));
        var samples = Directory.GetFiles(folder, "*-INVOICE_ubl.xml");
        Assert.IsNotEmpty(samples);
        var previews = new List<string>();
        foreach (var file in samples)
        {
            var component = CreateComponent();
            var source = File.ReadAllText(file);
            await Invoke(component, "ValidateXml", source);
            var original = (pax.XRechnung.NET.XmlModels.XmlInvoice)serializer.Deserialize(new StringReader(source))!;
            var expected = original.LegalMonetaryTotal.PayableAmount.Value;
            var dto = (BlazorInvoiceDto?)ResultProperty(component, "InvoiceDto");
            Assert.IsNotNull(dto, file);
            var saved = JsonSerializer.Deserialize<BlazorInvoiceDto>(JsonSerializer.Serialize(dto, InvoiceJson.Options), InvoiceJson.Options)!;
            saved.UpdateAmount();
            Assert.AreEqual(InvoiceReader.ReadModel(source).Model, saved.Snapshot(), file);
            var xml = mapper.ToXml(saved);
            Assert.AreEqual(expected, xml.LegalMonetaryTotal.PayableAmount.Value, file);
            Assert.IsTrue((await XmlInvoiceValidator.ValidateSchematron(XmlInvoiceWriter.Serialize(xml))).IsValid, file);
            if (ResultProperty(component, "ZXmlText") is string { Length: > 0 } cii)
            {
                previews.Add(Path.GetFileName(file).Split('-')[0]);
                Assert.AreEqual(expected, (decimal)XDocument.Parse(cii).Descendants().Single(e => e.Name.LocalName == "DuePayableAmount"), file);
                var read = ZugferdXmlReader.Read(cii);
                Assert.IsTrue(read.IsSuccess, file + " " + string.Join(", ", read.Diagnostics));
                Assert.AreEqual(expected, read.Invoice!.LegalMonetaryTotal.PayableAmount.Value, file);
            }
        }
        Console.WriteLine($"{samples.Length} UBL invoices, {previews.Count} CII previews: {string.Join(", ", previews)}");
        string[] baseline = ["01.01a", "01.02a", "01.03a", "01.06a", "01.07a", "01.13a", "01.14a", "01.15a", "02.06a"];
        Assert.AreEqual(32, samples.Length);
        CollectionAssert.AreEquivalent(baseline, previews);
    }

    private static XDocument CreateXml(bool zugferd)
    {
        var invoice = ZugferdTests.GetInvoiceAnnDto();
        return XDocument.Parse(zugferd ? ZugferdMapper.MapToZugferd(invoice)
            : XmlInvoiceWriter.Serialize(new BlazorInvoiceMapper().ToXml(invoice)));
    }

    private static InvoiceImportComponent CreateComponent()
    {
        var component = new InvoiceImportComponent();
        // Mapping methods need no repositories; attempting to save would fail.
        SetProperty(component, "InvoiceService", new InvoiceService(null!, null!, null!, null!, null!, null!));
        SetProperty(component, "Loc", new Localizer());
        SetProperty(component, "ToastService", new ToastService());
        return component;
    }

    private static void SetProperty(object component, string name, object value) =>
        component.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(component, value);

    private static async Task Invoke(object component, string name, params object[] args) =>
        await (Task)component.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, args)!;

    private static object? ResultProperty(object component, string name)
    {
        var result = component.GetType().GetField("importResult", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
        return result?.GetType().GetProperty(name)!.GetValue(result);
    }

    private static InvoiceValidationResult Validation(object component) =>
        (InvoiceValidationResult)ResultProperty(component, "SchemaResult")!;

    private static async Task AssertImportBlocked(InvoiceImportComponent component)
    {
        var toast = (IToastService)component.GetType().GetProperty("ToastService", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component)!;
        string? message = null;
        toast.OnShow += options => message = options.Message;
        await Invoke(component, "Import");
        Assert.AreEqual("No invoice to import.", message);
    }

    private sealed class DelayedFile(byte[] bytes) : IBrowserFile
    {
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Name { get; init; } = "invoice.xml";
        public DateTimeOffset LastModified => default;
        public long Size => bytes.Length;
        public string ContentType => "application/xml";
        public Stream OpenReadStream(long maxAllowedSize, CancellationToken cancellationToken) =>
            new DelayedStream(bytes, Resume.Task);

        private sealed class DelayedStream(byte[] content, Task resume) : MemoryStream(content)
        {
            public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
            {
                await resume;
                await base.CopyToAsync(destination, bufferSize, cancellationToken);
            }
        }
    }

    private sealed class RecordingService : IInvoiceService
    {
        public List<BlazorInvoiceDto> Saved { get; } = [];
        public Task<ImportResult> ImportInvoice(BlazorInvoiceDto dto)
        {
            Saved.Add(dto);
            return Task.FromResult(new ImportResult(null, Saved.Count, null));
        }

        public Task<pax.XRechnung.NET.AnnotatedDtos.DocumentReferenceAnnotationDto?> AddReplaceOrDeletePdf(string? data, int id) => throw new NotSupportedException();
        public Task<ExportResult> ExportInvoice(int id) => throw new NotSupportedException();
        public Task<FinalizeResult> FinalizeInvoice(int id, pax.XRechnung.NET.XmlModels.XmlInvoice xml) => throw new NotSupportedException();
        public Task<StatsResponse> GetStats(int year) => throw new NotSupportedException();
        public BlazorInvoiceDto? GetDtoFromZugferdXmlString(string xml) => throw new NotSupportedException();
        public BlazorInvoiceDto GetDtoFromZugferd(ZugferdReadResult result) => throw new NotSupportedException();
        public string GetZugferdXmlString(BlazorInvoiceDto dto) => throw new NotSupportedException();
        public string GetZugferdXmlString(BlazorInvoiceDto dto, ZugferdRelease release) => throw new NotSupportedException();
        public Task<ImportResult> ImportSampleDto() => throw new NotSupportedException();
    }

    private sealed class Localizer : IStringLocalizer<InvoiceLoc>
    {
        public LocalizedString this[string name] => new(name, name);
        public LocalizedString this[string name, params object[] arguments] => new(name, string.Format(name, arguments));
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }
}
