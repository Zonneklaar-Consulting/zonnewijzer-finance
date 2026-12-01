using Backend;
using Backend.Contracts;
using Backend.Controllers;
using Backend.Data;
using Backend.Models;
using Backend.Services;
using Backend.Tests.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Moq;
using System.Threading;

namespace Backend.Tests.Controllers;

public class InvoicesControllerTests : IDisposable
{
    private readonly ApplicationDbContext _db;
    private readonly Mock<IJwtService> _jwtMock;
    private readonly Mock<IPdfService> _pdfMock;
    private readonly Mock<IMollieService> _mollieMock;
    private readonly Mock<IConfiguration> _configMock;
    private readonly InvoiceComputationService _invoiceComputation;
    private readonly Mock<IEmailService> _emailMock;

    public InvoicesControllerTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new ApplicationDbContext(options);
        _jwtMock = new Mock<IJwtService>();
        _pdfMock = new Mock<IPdfService>();
        _mollieMock = new Mock<IMollieService>();
        _configMock = new Mock<IConfiguration>();
        _invoiceComputation = new InvoiceComputationService(_db, new DbBackedCombinedInvoiceSessionSource(_db));
        _emailMock = new Mock<IEmailService>();
        _emailMock.Setup(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<EmailAttachment?>(), It.IsAny<string?>()))
            .Returns(Task.CompletedTask);
    }

    public void Dispose() => _db.Dispose();

    private InvoicesController BuildController(string? userId = "1", HttpContext? httpContext = null)
    {
        _jwtMock.Setup(j => j.ValidateToken(It.IsAny<string>())).Returns(userId);
        var ctx = httpContext ?? new DefaultHttpContext();
        ctx.Request.Headers.Authorization = "Bearer t";
        ctx.Request.Scheme = "http";
        ctx.Request.Host = new HostString("localhost", 5293);

        var controller = new InvoicesController(
            _db,
            _jwtMock.Object,
            _pdfMock.Object,
            _mollieMock.Object,
            _invoiceComputation,
            _emailMock.Object,
            _configMock.Object,
            NullLogger<InvoicesController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = ctx }
        };
        return controller;
    }

    private async Task<int> AddChargeCardAsync(string value, string? street = null, string? houseNumber = null)
    {
        var c = new ChargeCard { Value = value, Street = street, HouseNumber = houseNumber };
        _db.ChargeCards.Add(c);
        await _db.SaveChangesAsync();
        return c.Id;
    }

    private async Task SeedAdminAsync()
    {
        _db.Users.Add(new User { Id = 1, Email = "admin@test.com", Name = "Admin", GoogleId = "g1", Role = UserRole.Admin });
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task GetInvoicesGrid_InvalidToken_ReturnsUnauthorized()
    {
        var result = await BuildController(userId: null).GetInvoicesGrid(CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(result);
    }

    [Fact]
    public async Task GetInvoicesGrid_NonAdmin_ReturnsForbid()
    {
        await SeedAdminAsync();
        var regular = new User { Id = 2, Email = "u@test.com", Name = "U", GoogleId = "g2", Role = UserRole.Base };
        _db.Users.Add(regular);
        await _db.SaveChangesAsync();

        var result = await BuildController(userId: "2").GetInvoicesGrid(CancellationToken.None);
        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task GetInvoicesGrid_Admin_ReturnsOkWithGrid()
    {
        await SeedAdminAsync();
        var cid = await AddChargeCardAsync("inv-grid");
        var t = new DateTime(2024, 2, 5, 10, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, t, t.AddHours(1), 12));
        _db.EnergyPrices.Add(new EnergyPrice { Year = 2024, Month = 2, PricePerKwh = 0.3m });
        await _db.SaveChangesAsync();

        var result = await BuildController().GetInvoicesGrid(CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(result);
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("GridData", out _));
        Assert.True(doc.RootElement.TryGetProperty("Months", out _));
    }

    [Fact]
    public async Task GetInvoicesGrid_AddsCorrectionToMonthTotal()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "cardholder@test.com", Name = "Card Holder", GoogleId = "g2", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("corr-grid");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        var t = new DateTime(2024, 4, 8, 9, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, t, t.AddHours(1), 10));
        _db.EnergyPrices.Add(new EnergyPrice { Year = 2024, Month = 4, PricePerKwh = 0.30m });
        _db.InvoiceCorrections.Add(new InvoiceCorrection
        {
            UserId = appUserId,
            Date = new DateOnly(2024, 4, 9),
            Description = "Extra",
            Amount = 1.25m
        });
        await _db.SaveChangesAsync();

        var result = await BuildController().GetInvoicesGrid(CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(result);
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var cell = doc.RootElement.GetProperty("GridData")[0].GetProperty("Invoices")
            .EnumerateArray()
            .Single(item => item.GetProperty("Year").GetInt32() == 2024 && item.GetProperty("Month").GetInt32() == 4);
        Assert.Equal(3.00m, cell.GetProperty("EnergyAmount").GetDecimal());
        Assert.Equal(1.25m, cell.GetProperty("CorrectionAmount").GetDecimal());
        Assert.Equal(4.25m, cell.GetProperty("TotalAmount").GetDecimal());
        Assert.True(cell.GetProperty("HasInvoice").GetBoolean());
        var correction = Assert.Single(cell.GetProperty("Corrections").EnumerateArray());
        Assert.Equal("Extra", correction.GetProperty("Description").GetString());
        Assert.Equal(1.25m, correction.GetProperty("Amount").GetDecimal());
    }

    [Fact]
    public async Task DownloadMonthOverviewCsv_NonAdmin_ReturnsForbid()
    {
        await SeedAdminAsync();
        _db.Users.Add(new User { Id = 2, Email = "u@test.com", Name = "U", GoogleId = "g2", Role = UserRole.Base });
        await _db.SaveChangesAsync();

        var result = await BuildController(userId: "2").DownloadMonthOverviewCsv(2024, 4, CancellationToken.None);

        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task DownloadMonthOverviewCsv_NoSessions_ReturnsNotFound()
    {
        await SeedAdminAsync();

        var result = await BuildController().DownloadMonthOverviewCsv(2024, 1, CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task DownloadMonthOverviewCsv_WithSessions_ReturnsCsvWithVatColumns()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "cardholder@test.com", Name = "Card Holder", GoogleId = "g2", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("inv-csv");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        var t = new DateTime(2024, 4, 8, 9, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, t, t.AddHours(1), 10));
        _db.EnergyPrices.Add(new EnergyPrice { Year = 2024, Month = 4, PricePerKwh = 0.30m });
        await _db.SaveChangesAsync();

        var result = await BuildController().DownloadMonthOverviewCsv(2024, 4, CancellationToken.None);

        var file = Assert.IsType<FileContentResult>(result);
        Assert.Equal("text/csv; charset=utf-8", file.ContentType);
        Assert.Equal("InvoiceOverview_2024-04.csv", file.FileDownloadName);
        var csv = System.Text.Encoding.UTF8.GetString(file.FileContents);
        Assert.Contains("Factuurnummer;Gebruiker;kWh;Bedrag excl. BTW;BTW;Bedrag incl. BTW", csv);
        Assert.Contains("240501 zonnewijzer U2-1", csv);
        Assert.Contains("Card Holder", csv);
        Assert.Contains("10,00", csv); // kWh
        Assert.Contains("3,00", csv);  // incl. 10 * 0.30
        Assert.Contains("TOTAAL", csv);
    }

    [Fact]
    public async Task DownloadMonthInvoicesZip_NonAdmin_ReturnsForbid()
    {
        await SeedAdminAsync();
        _db.Users.Add(new User { Id = 2, Email = "u@test.com", Name = "U", GoogleId = "g2", Role = UserRole.Base });
        await _db.SaveChangesAsync();

        var result = await BuildController(userId: "2").DownloadMonthInvoicesZip(2024, 4, CancellationToken.None);

        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task DownloadMonthInvoicesZip_NoInvoices_ReturnsNotFound()
    {
        await SeedAdminAsync();

        var result = await BuildController().DownloadMonthInvoicesZip(2024, 1, CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task DownloadMonthInvoicesZip_WithSessions_ReturnsOnePdfPerInvoice()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "cardholder@test.com", Name = "Card Holder", GoogleId = "g2", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("inv-zip");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        var t = new DateTime(2024, 4, 8, 9, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, t, t.AddHours(1), 10));
        _db.EnergyPrices.Add(new EnergyPrice { Year = 2024, Month = 4, PricePerKwh = 0.30m });
        await _db.SaveChangesAsync();
        _pdfMock.Setup(p => p.GenerateInvoicePdf(It.IsAny<InvoiceData>())).Returns(new byte[] { 0x25, 0x50, 0x44, 0x46 });

        var result = await BuildController().DownloadMonthInvoicesZip(2024, 4, CancellationToken.None);

        var file = Assert.IsType<FileContentResult>(result);
        Assert.Equal("application/zip", file.ContentType);
        Assert.Equal("Invoices_2024-04.zip", file.FileDownloadName);
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(file.FileContents));
        var entry = Assert.Single(zip.Entries);
        Assert.Equal("240501 zonnewijzer U2-1.pdf", entry.Name);
        using var pdf = entry.Open();
        using var body = new MemoryStream();
        pdf.CopyTo(body);
        Assert.Equal(new byte[] { 0x25, 0x50, 0x44, 0x46 }, body.ToArray());
        _mollieMock.Verify(m => m.CreatePaymentAsync(
            It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task DownloadEboekhoudenCsv_WithSessions_ReturnsImportRows()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "cardholder@test.com", Name = "Card Holder", GoogleId = "g2", Role = UserRole.Base, EboekhoudenCode = "Card Holder" });
        var cid = await AddChargeCardAsync("ebh-csv");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        var t = new DateTime(2024, 4, 8, 9, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, t, t.AddHours(1), 10));
        _db.EnergyPrices.Add(new EnergyPrice { Year = 2024, Month = 4, PricePerKwh = 0.30m });
        await _db.SaveChangesAsync();

        var result = await BuildController().DownloadEboekhoudenCsv(2024, 4, CancellationToken.None);

        var file = Assert.IsType<FileContentResult>(result);
        Assert.Equal("eboekhouden_2024-04.csv", file.FileDownloadName);
        var csv = System.Text.Encoding.UTF8.GetString(file.FileContents);
        Assert.Contains("Datum;Mutatiesoort;Rekening;Omschrijving;Boekstuk;Bedrag excl;BTW-code;Bedrag incl;Tegenrekening;Relatie;Factuurnummer;Betalingstermijn;Kostenplaats", csv);
        Assert.Contains("1-5-2024;Factuur verstuurd;;Laadsessies april 2024, 10,00 kWh;;2,48;HOOG_VERK_21;3,00;4301;Card Holder;240501 zonnewijzer U2-1;30;PV Warmoestuin", csv);
        Assert.DoesNotContain("TOTAAL", csv);
    }

    [Fact]
    public async Task DownloadEboekhoudenCsv_OmitsInactiveUsers()
    {
        await SeedAdminAsync();
        var activeId = 2;
        var inactiveId = 3;
        _db.Users.Add(new User { Id = activeId, Email = "active@test.com", Name = "Active Member", GoogleId = "g2", Role = UserRole.Base, EboekhoudenCode = "ACTIVE" });
        _db.Users.Add(new User { Id = inactiveId, Email = "inactive@test.com", Name = "Inactive Member", GoogleId = "g3", Role = UserRole.Base, IsActive = false, EboekhoudenCode = "INACTIVE" });
        var activeCard = await AddChargeCardAsync("ebh-active");
        var inactiveCard = await AddChargeCardAsync("ebh-inactive");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = activeId, ChargeCardId = activeCard });
        _db.UserChargeCards.Add(new UserChargeCard { UserId = inactiveId, ChargeCardId = inactiveCard });
        var t = new DateTime(2024, 4, 8, 9, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(activeCard, 1, t, t.AddHours(1), 10));
        _db.ChargingSessions.Add(TestData.Session(inactiveCard, 1, t, t.AddHours(1), 4));
        _db.EnergyPrices.Add(new EnergyPrice { Year = 2024, Month = 4, PricePerKwh = 0.30m });
        await _db.SaveChangesAsync();

        var result = await BuildController().DownloadEboekhoudenCsv(2024, 4, CancellationToken.None);

        var file = Assert.IsType<FileContentResult>(result);
        var csv = System.Text.Encoding.UTF8.GetString(file.FileContents);
        Assert.Contains("ACTIVE", csv);
        Assert.DoesNotContain("INACTIVE", csv);
    }

    [Fact]
    public async Task GenerateInvoicePdf_NoSessions_ReturnsNotFound()
    {
        await SeedAdminAsync();

        var result = await BuildController().GenerateInvoicePdf(99, 2024, 1, CancellationToken.None);

        var notFound = Assert.IsType<NotFoundObjectResult>(result);
        Assert.Contains("No charging sessions", notFound.Value!.ToString());
    }

    [Fact]
    public async Task GenerateInvoicePdf_WithSessions_ReturnsPdfFile()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "cardholder@test.com", Name = "Card Holder", GoogleId = "g2", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("inv-pdf");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        var t = new DateTime(2024, 4, 8, 9, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, t, t.AddHours(1), 8));
        _db.EnergyPrices.Add(new EnergyPrice { Year = 2024, Month = 4, PricePerKwh = 0.25m });
        _db.MolliePayments.Add(new MolliePayment
        {
            AppUserId = appUserId,
            Year = 2024,
            Month = 4,
            MolliePaymentId = "tr_existing",
            CheckoutUrl = "https://checkout",
            Amount = 2,
            Status = "paid"
        });
        await _db.SaveChangesAsync();

        _pdfMock.Setup(p => p.GenerateInvoicePdf(It.IsAny<InvoiceData>())).Returns(new byte[] { 0x25, 0x50, 0x44, 0x46 });

        var result = await BuildController().GenerateInvoicePdf(appUserId, 2024, 4, CancellationToken.None);

        var file = Assert.IsType<FileContentResult>(result);
        Assert.Equal("application/pdf", file.ContentType);
        Assert.NotEmpty(file.FileContents);
        _pdfMock.Verify(p => p.GenerateInvoicePdf(It.Is<InvoiceData>(d =>
            d.UsePaymentRequestNotice && d.IsPaid && d.PaymentUrl == "https://checkout")), Times.Once);
        _mollieMock.Verify(m => m.CreatePaymentAsync(It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task GenerateInvoicePdf_WithoutExistingPayment_AddsMollieCheckoutUrl()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "pay@test.com", Name = "Pay", GoogleId = "g2", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("inv-pdf-mollie");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        var t = new DateTime(2024, 4, 8, 9, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, t, t.AddHours(1), 8));
        _db.EnergyPrices.Add(new EnergyPrice { Year = 2024, Month = 4, PricePerKwh = 0.25m, MollieSurchargeEur = 0.32m });
        await _db.SaveChangesAsync();

        _mollieMock.Setup(m => m.CreatePaymentAsync(It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(new MolliePaymentResult("tr_pdf", "https://checkout.mollie", "open"));
        _pdfMock.Setup(p => p.GenerateInvoicePdf(It.IsAny<InvoiceData>())).Returns(new byte[] { 0x25, 0x50, 0x44, 0x46 });

        var result = await BuildController().GenerateInvoicePdf(appUserId, 2024, 4, CancellationToken.None);

        Assert.IsType<FileContentResult>(result);
        _pdfMock.Verify(p => p.GenerateInvoicePdf(It.Is<InvoiceData>(d =>
            d.UsePaymentRequestNotice && !d.IsPaid && d.PaymentUrl == "https://checkout.mollie" && d.TotalAmount == 2m && d.MollieSurchargeEur == 0.32m)), Times.Once);
        _mollieMock.Verify(m => m.CreatePaymentAsync(2.32m, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Once);
        Assert.Equal(2.32m, (await _db.MolliePayments.SingleAsync()).Amount);
    }

    [Fact]
    public async Task GenerateInvoicePdf_WithOnlinePaymentLinksEnabled_UsesMollieCheckoutUrl()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "pay@test.com", Name = "Pay", GoogleId = "g2", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("inv-pdf-pay");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        var t = new DateTime(2024, 4, 8, 9, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, t, t.AddHours(1), 8));
        _db.EnergyPrices.Add(new EnergyPrice { Year = 2024, Month = 4, PricePerKwh = 0.25m });
        await _db.SaveChangesAsync();

        _configMock.Setup(c => c["Invoices:EnableOnlinePaymentLinks"]).Returns("true");
        _mollieMock.Setup(m => m.CreatePaymentAsync(It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(new MolliePaymentResult("tr_new", "https://checkout", "open"));
        _pdfMock.Setup(p => p.GenerateInvoicePdf(It.IsAny<InvoiceData>())).Returns(new byte[] { 0x25, 0x50, 0x44, 0x46 });

        var result = await BuildController().GenerateInvoicePdf(appUserId, 2024, 4, CancellationToken.None);

        Assert.IsType<FileContentResult>(result);
        _pdfMock.Verify(p => p.GenerateInvoicePdf(It.Is<InvoiceData>(d => !d.UsePaymentRequestNotice && d.PaymentUrl == "https://checkout")), Times.Once);
        _mollieMock.Verify(m => m.CreatePaymentAsync(2.32m, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Once);
    }

    [Fact]
    public async Task SendInvoiceEmail_NonAdmin_ReturnsForbid()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "u@test.com", Name = "U", GoogleId = "g2", Role = UserRole.Base });
        await _db.SaveChangesAsync();

        var result = await BuildController(userId: "2").SendInvoiceEmail(appUserId, 2024, 4, null, CancellationToken.None);

        Assert.IsType<ForbidResult>(result);
        _emailMock.Verify(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<EmailAttachment?>(), It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task SendInvoiceEmail_WithSessions_SendsPdfAttachment()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "cardholder@test.com", Name = "Card Holder", GoogleId = "g2", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("inv-email");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        var t = new DateTime(2024, 4, 8, 9, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, t, t.AddHours(1), 8));
        _db.EnergyPrices.Add(new EnergyPrice { Year = 2024, Month = 4, PricePerKwh = 0.25m });
        await _db.SaveChangesAsync();

        _pdfMock.Setup(p => p.GenerateInvoicePdf(It.IsAny<InvoiceData>())).Returns(new byte[] { 0x25, 0x50, 0x44, 0x46 });
        _configMock.Setup(c => c["Smtp:InvoiceBcc"]).Returns("zonnewijzer@warmoestuin.nl");

        var result = await BuildController().SendInvoiceEmail(appUserId, 2024, 4, null, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        _emailMock.Verify(e => e.SendAsync(
            "cardholder@test.com",
            It.Is<string>(s => s.Contains("Factuur")),
            It.Is<string>(body => body.Contains("PS: Je kunt met iDEAL betalen. De kosten van € 0,32 worden doorberekend.")),
            It.Is<EmailAttachment>(a => a.Content.Length == 4 && a.FileName.EndsWith(".pdf")),
            "zonnewijzer@warmoestuin.nl"), Times.Once);
        var log = await _db.EventLogs.SingleAsync();
        Assert.Contains("Invoice emailed", log.Action);
        Assert.NotNull(ok.Value);
    }

    [Fact]
    public async Task SendInvoiceEmail_IncludesTheNoteAndEncodesIt()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "cardholder@test.com", Name = "Card Holder", GoogleId = "g2", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("inv-email-note");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        var t = new DateTime(2024, 4, 8, 9, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, t, t.AddHours(1), 8));
        _db.EnergyPrices.Add(new EnergyPrice { Year = 2024, Month = 4, PricePerKwh = 0.25m });
        await _db.SaveChangesAsync();

        _pdfMock.Setup(p => p.GenerateInvoicePdf(It.IsAny<InvoiceData>())).Returns(new byte[] { 0x25, 0x50, 0x44, 0x46 });

        var result = await BuildController().SendInvoiceEmail(
            appUserId,
            2024,
            4,
            new SendInvoiceEmailBody { Message = "Betaal voor 15 december.\n<script>alert(1)</script>" },
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        _emailMock.Verify(e => e.SendAsync(
            "cardholder@test.com",
            It.IsAny<string>(),
            It.Is<string>(body =>
                body.Contains("Betaal voor 15 december.<br>")
                && body.Contains("&lt;script&gt;alert(1)&lt;/script&gt;")
                && !body.Contains("<script>")),
            It.IsAny<EmailAttachment>(),
            It.IsAny<string?>()), Times.Once);
    }

    [Fact]
    public async Task SendInvoiceEmail_NoSessions_ReturnsNotFound()
    {
        await SeedAdminAsync();
        _db.Users.Add(new User { Id = 2, Email = "u@test.com", Name = "U", GoogleId = "g2", Role = UserRole.Base });
        await _db.SaveChangesAsync();

        var result = await BuildController().SendInvoiceEmail(2, 2024, 1, null, CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task SendInvoiceEmail_OngoingMonth_ReturnsBadRequest()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "u@test.com", Name = "U", GoogleId = "g2", Role = UserRole.Base });
        await _db.SaveChangesAsync();

        var (year, month) = BrusselsTime.CurrentBrusselsYearMonth();
        var result = await BuildController().SendInvoiceEmail(appUserId, year, month, null, CancellationToken.None);

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("current month", bad.Value?.ToString(), StringComparison.OrdinalIgnoreCase);
        _emailMock.Verify(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<EmailAttachment?>(), It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task SendMonthInvoiceEmails_NonAdmin_ReturnsForbid()
    {
        await SeedAdminAsync();
        var regular = new User { Id = 2, Email = "u@test.com", Name = "U", GoogleId = "g2", Role = UserRole.Base };
        _db.Users.Add(regular);
        await _db.SaveChangesAsync();

        var result = await BuildController(userId: "2").SendMonthInvoiceEmails(
            new SendMonthInvoicesBody { Year = 2024, Month = 4 }, CancellationToken.None);

        Assert.IsType<ForbidResult>(result);
        _emailMock.Verify(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<EmailAttachment?>(), It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task SendMonthInvoiceEmails_OngoingMonth_ReturnsBadRequest()
    {
        await SeedAdminAsync();
        var (year, month) = BrusselsTime.CurrentBrusselsYearMonth();

        var result = await BuildController().SendMonthInvoiceEmails(
            new SendMonthInvoicesBody { Year = year, Month = month }, CancellationToken.None);

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("current month", bad.Value?.ToString(), StringComparison.OrdinalIgnoreCase);
        _emailMock.Verify(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<EmailAttachment?>(), It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task SendMonthInvoiceEmails_NoSessions_ReturnsNotFound()
    {
        await SeedAdminAsync();

        var result = await BuildController().SendMonthInvoiceEmails(
            new SendMonthInvoicesBody { Year = 2024, Month = 1 }, CancellationToken.None);

        var notFound = Assert.IsType<NotFoundObjectResult>(result);
        Assert.Contains("No charging sessions", notFound.Value!.ToString());
    }

    [Fact]
    public async Task SendMonthInvoiceEmails_SendsAllUsersWithSessions()
    {
        await SeedAdminAsync();
        _db.Users.Add(new User { Id = 2, Email = "one@test.com", Name = "One", GoogleId = "g2", Role = UserRole.Base });
        _db.Users.Add(new User { Id = 3, Email = "two@test.com", Name = "Two", GoogleId = "g3", Role = UserRole.Base });
        var cid1 = await AddChargeCardAsync("bulk-email-1");
        var cid2 = await AddChargeCardAsync("bulk-email-2");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = 2, ChargeCardId = cid1 });
        _db.UserChargeCards.Add(new UserChargeCard { UserId = 3, ChargeCardId = cid2 });
        var t = new DateTime(2024, 4, 8, 9, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid1, 1, t, t.AddHours(1), 8));
        _db.ChargingSessions.Add(TestData.Session(cid2, 1, t, t.AddHours(1), 5));
        _db.EnergyPrices.Add(new EnergyPrice { Year = 2024, Month = 4, PricePerKwh = 0.25m });
        await _db.SaveChangesAsync();

        _pdfMock.Setup(p => p.GenerateInvoicePdf(It.IsAny<InvoiceData>())).Returns(new byte[] { 0x25, 0x50, 0x44, 0x46 });

        var result = await BuildController().SendMonthInvoiceEmails(
            new SendMonthInvoicesBody { Year = 2024, Month = 4 }, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        _emailMock.Verify(e => e.SendAsync(
            "one@test.com",
            It.Is<string>(s => s.Contains("Factuur")),
            It.IsAny<string>(),
            It.Is<EmailAttachment>(a => a.FileName.EndsWith(".pdf")),
            It.IsAny<string?>()), Times.Once);
        _emailMock.Verify(e => e.SendAsync(
            "two@test.com",
            It.Is<string>(s => s.Contains("Factuur")),
            It.IsAny<string>(),
            It.Is<EmailAttachment>(a => a.FileName.EndsWith(".pdf")),
            It.IsAny<string?>()), Times.Once);

        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(2, doc.RootElement.GetProperty("sent").GetInt32());
        Assert.Equal(0, doc.RootElement.GetProperty("failed").GetInt32());
        Assert.Contains(_db.EventLogs, l => l.Action.Contains("Invoices emailed for"));
    }

    [Fact]
    public async Task SendMonthInvoiceEmails_SkipsUsersWithoutEmail()
    {
        await SeedAdminAsync();
        _db.Users.Add(new User { Id = 2, Email = "has@test.com", Name = "Has", GoogleId = "g2", Role = UserRole.Base });
        _db.Users.Add(new User { Id = 3, Email = " ", Name = "NoMail", GoogleId = "g3", Role = UserRole.Base });
        var cid1 = await AddChargeCardAsync("bulk-skip-1");
        var cid2 = await AddChargeCardAsync("bulk-skip-2");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = 2, ChargeCardId = cid1 });
        _db.UserChargeCards.Add(new UserChargeCard { UserId = 3, ChargeCardId = cid2 });
        var t = new DateTime(2024, 4, 8, 9, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid1, 1, t, t.AddHours(1), 8));
        _db.ChargingSessions.Add(TestData.Session(cid2, 1, t, t.AddHours(1), 5));
        _db.EnergyPrices.Add(new EnergyPrice { Year = 2024, Month = 4, PricePerKwh = 0.25m });
        await _db.SaveChangesAsync();

        _pdfMock.Setup(p => p.GenerateInvoicePdf(It.IsAny<InvoiceData>())).Returns(new byte[] { 0x25, 0x50, 0x44, 0x46 });

        var result = await BuildController().SendMonthInvoiceEmails(
            new SendMonthInvoicesBody { Year = 2024, Month = 4 }, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        _emailMock.Verify(e => e.SendAsync(
            "has@test.com",
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<EmailAttachment?>(),
            It.IsAny<string?>()), Times.Once);
        _emailMock.Verify(e => e.SendAsync(
            It.Is<string>(addr => addr != "has@test.com"),
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<EmailAttachment?>(),
            It.IsAny<string?>()), Times.Never);

        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(1, doc.RootElement.GetProperty("sent").GetInt32());
        Assert.Equal(1, doc.RootElement.GetProperty("skippedNoEmail").GetInt32());
    }

    [Fact]
    public async Task CreatePaymentLink_OngoingMonth_ReturnsBadRequest()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "p@test.com", Name = "P", GoogleId = "g2", Role = UserRole.Base });
        await _db.SaveChangesAsync();

        var (year, month) = BrusselsTime.CurrentBrusselsYearMonth();
        var result = await BuildController().CreatePaymentLink(appUserId, year, month, CancellationToken.None);

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("current month", bad.Value?.ToString(), StringComparison.OrdinalIgnoreCase);
        _mollieMock.Verify(m => m.CreatePaymentAsync(It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task CreatePaymentLink_WhenExists_ReturnsExistingWithoutMollieCreate()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "p@test.com", Name = "P", GoogleId = "g2", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("inv-pay-exists");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        _db.MolliePayments.Add(new MolliePayment
        {
            AppUserId = appUserId,
            Year = 2024,
            Month = 3,
            MolliePaymentId = "tr_old",
            CheckoutUrl = "https://old",
            Amount = 10,
            Status = "open"
        });
        await _db.SaveChangesAsync();
        _mollieMock.Setup(m => m.GetPaymentStatusAsync("tr_old")).ReturnsAsync("open");

        var result = await BuildController().CreatePaymentLink(appUserId, 2024, 3, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result);
        _mollieMock.Verify(m => m.CreatePaymentAsync(It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal("tr_old", doc.RootElement.GetProperty("paymentId").GetString());
    }

    [Fact]
    public async Task CreatePaymentLink_WhenOpenIdealUrl_ReplacesItWithPaymentLink()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "p2@test.com", Name = "P2", GoogleId = "g2", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("inv-pay-ideal");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        var t = new DateTime(2024, 3, 10, 0, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, t, t.AddHours(1), 4));
        _db.MolliePayments.Add(new MolliePayment
        {
            AppUserId = appUserId,
            Year = 2024,
            Month = 3,
            MolliePaymentId = "tr_ideal",
            CheckoutUrl = "https://pay.ideal.nl/transactions/abc",
            Amount = 1.20m,
            Status = "open"
        });
        await _db.SaveChangesAsync();

        _configMock.Setup(c => c["Mollie:RedirectUrl"]).Returns((string?)null);
        _configMock.Setup(c => c["Mollie:BaseUrl"]).Returns((string?)null);
        _mollieMock.Setup(m => m.GetPaymentStatusAsync("tr_ideal")).ReturnsAsync("open");
        _mollieMock
            .Setup(m => m.CreatePaymentAsync(It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(new MolliePaymentResult("pl_durable", "https://payment-links.mollie.com/payment/abc", "open"));

        var result = await BuildController().CreatePaymentLink(appUserId, 2024, 3, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        var payment = await _db.MolliePayments.SingleAsync();
        Assert.Equal("pl_durable", payment.MolliePaymentId);
        Assert.Equal("https://payment-links.mollie.com/payment/abc", payment.CheckoutUrl);
    }

    [Fact]
    public async Task CreatePaymentLink_WhenPaymentLinkStillOpen_ReusesIt()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "p3@test.com", Name = "P3", GoogleId = "g3", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("inv-pay-link");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        var t = new DateTime(2024, 3, 10, 0, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, t, t.AddHours(1), 4));
        _db.MolliePayments.Add(new MolliePayment
        {
            AppUserId = appUserId,
            Year = 2024,
            Month = 3,
            MolliePaymentId = "pl_keep",
            CheckoutUrl = "https://payment-links.mollie.com/payment/keep",
            Amount = 1.20m,
            Status = "open"
        });
        await _db.SaveChangesAsync();
        _mollieMock.Setup(m => m.GetPaymentStatusAsync("pl_keep")).ReturnsAsync("open");

        var result = await BuildController().CreatePaymentLink(appUserId, 2024, 3, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        _mollieMock.Verify(m => m.CreatePaymentAsync(It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        Assert.Equal("pl_keep", (await _db.MolliePayments.SingleAsync()).MolliePaymentId);
    }

    [Fact]
    public async Task CreatePaymentLink_WhenExistingExpired_CreatesFreshPayment()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "p2@test.com", Name = "P2", GoogleId = "g2", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("inv-pay-exp");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        var t = new DateTime(2024, 3, 10, 0, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, t, t.AddHours(1), 4));
        _db.MolliePayments.Add(new MolliePayment
        {
            AppUserId = appUserId,
            Year = 2024,
            Month = 3,
            MolliePaymentId = "tr_old_expired",
            CheckoutUrl = "https://old",
            Amount = 10,
            Status = "expired"
        });
        await _db.SaveChangesAsync();

        _configMock.Setup(c => c["Mollie:RedirectUrl"]).Returns((string?)null);
        _configMock.Setup(c => c["Mollie:BaseUrl"]).Returns((string?)null);
        _mollieMock.Setup(m => m.GetPaymentStatusAsync("tr_old_expired")).ReturnsAsync("expired");
        _mollieMock
            .Setup(m => m.CreatePaymentAsync(It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(new MolliePaymentResult("tr_new_after_expired", "https://new", "open"));

        var result = await BuildController().CreatePaymentLink(appUserId, 2024, 3, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal(1, await _db.MolliePayments.CountAsync());
        var payment = await _db.MolliePayments.FirstAsync();
        Assert.Equal("tr_new_after_expired", payment.MolliePaymentId);
    }

    [Fact]
    public async Task CreatePaymentLink_NoSessions_ReturnsNotFound()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "n@test.com", Name = "N", GoogleId = "g2", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("inv-pay-none");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        await _db.SaveChangesAsync();

        var result = await BuildController().CreatePaymentLink(appUserId, 2024, 3, CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task CreatePaymentLink_New_CallsMollieAndPersists()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "n2@test.com", Name = "N2", GoogleId = "g2", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("inv-pay-new");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        var t = new DateTime(2024, 3, 10, 0, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, t, t.AddHours(1), 4));
        await _db.SaveChangesAsync();

        _configMock.Setup(c => c["Mollie:RedirectUrl"]).Returns((string?)null);
        _configMock.Setup(c => c["Mollie:BaseUrl"]).Returns((string?)null);

        _mollieMock
            .Setup(m => m.CreatePaymentAsync(It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(new MolliePaymentResult("tr_new", "https://new", "open"));

        var result = await BuildController().CreatePaymentLink(appUserId, 2024, 3, CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal(1, await _db.MolliePayments.CountAsync());
        var p = await _db.MolliePayments.FirstAsync();
        Assert.Equal("tr_new", p.MolliePaymentId);
    }

    [Fact]
    public async Task GetPaymentLink_NotFound_WhenMissing()
    {
        await SeedAdminAsync();

        var result = await BuildController().GetPaymentLink(1, 2024, 1, CancellationToken.None);
        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task GetPaymentLink_RefreshesOpenStatus()
    {
        await SeedAdminAsync();
        var appUserId = 2;
        _db.Users.Add(new User { Id = appUserId, Email = "g@test.com", Name = "G", GoogleId = "g2", Role = UserRole.Base });
        await _db.SaveChangesAsync();
        _ = await AddChargeCardAsync("inv-getpay");
        _db.MolliePayments.Add(new MolliePayment
        {
            AppUserId = appUserId,
            Year = 2024,
            Month = 1,
            MolliePaymentId = "tr_open",
            CheckoutUrl = "https://c",
            Amount = 5,
            Status = "open"
        });
        await _db.SaveChangesAsync();

        _mollieMock.Setup(m => m.GetPaymentStatusAsync("tr_open")).ReturnsAsync("paid");

        var result = await BuildController().GetPaymentLink(appUserId, 2024, 1, CancellationToken.None);
        Assert.IsType<OkObjectResult>(result);

        var p = await _db.MolliePayments.FirstAsync();
        Assert.Equal("paid", p.Status);
    }

    [Fact]
    public async Task GetAllPayments_NonAdmin_ReturnsForbid()
    {
        _db.Users.Add(new User { Id = 2, Email = "u@test.com", Name = "U", GoogleId = "g2", Role = UserRole.Base });
        await _db.SaveChangesAsync();

        var result = await BuildController(userId: "2").GetAllPayments();
        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task GetAllPayments_Admin_ReturnsPayments()
    {
        await SeedAdminAsync();
        _db.MolliePayments.Add(new MolliePayment
        {
            AppUserId = 1,
            Year = 2024,
            Month = 1,
            MolliePaymentId = "tr_p",
            CheckoutUrl = "https://x",
            Amount = 1,
            Status = "paid"
        });
        await _db.SaveChangesAsync();

        var result = await BuildController().GetAllPayments();
        var ok = Assert.IsType<OkObjectResult>(result);
        var list = Assert.IsAssignableFrom<IEnumerable<object>>(ok.Value).ToList();
        Assert.Single(list);
    }

    [Fact]
    public async Task GetAllPayments_RefreshesExpiredStatus()
    {
        await SeedAdminAsync();
        _db.MolliePayments.Add(new MolliePayment
        {
            AppUserId = 1,
            Year = 2024,
            Month = 1,
            MolliePaymentId = "tr_expired",
            CheckoutUrl = "https://x",
            Amount = 1,
            Status = "expired"
        });
        await _db.SaveChangesAsync();
        _mollieMock.Setup(m => m.GetPaymentStatusAsync("tr_expired")).ReturnsAsync("paid");

        var result = await BuildController().GetAllPayments();

        Assert.IsType<OkObjectResult>(result);
        var payment = await _db.MolliePayments.FirstAsync();
        Assert.Equal("paid", payment.Status);
    }

    [Fact]
    public async Task DeletePayment_NonAdmin_ReturnsForbid()
    {
        _db.Users.Add(new User { Id = 1, Email = "a@test.com", Name = "A", GoogleId = "g1", Role = UserRole.Admin });
        _db.Users.Add(new User { Id = 2, Email = "u@test.com", Name = "U", GoogleId = "g2", Role = UserRole.Base });
        _db.ChargeCards.Add(new ChargeCard { Value = "inv-del-nc" });
        await _db.SaveChangesAsync();
        _db.MolliePayments.Add(new MolliePayment
        {
            AppUserId = 1,
            Year = 2024,
            Month = 1,
            MolliePaymentId = "tr_del",
            CheckoutUrl = "https://x",
            Amount = 1,
            Status = "paid"
        });
        await _db.SaveChangesAsync();

        var result = await BuildController(userId: "2").DeletePayment((await _db.MolliePayments.FirstAsync()).Id);
        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task DeletePayment_Admin_RemovesPayment()
    {
        await SeedAdminAsync();
        _db.MolliePayments.Add(new MolliePayment
        {
            AppUserId = 1,
            Year = 2024,
            Month = 2,
            MolliePaymentId = "tr_del2",
            CheckoutUrl = "https://x",
            Amount = 1,
            Status = "paid"
        });
        await _db.SaveChangesAsync();
        var paymentId = (await _db.MolliePayments.FirstAsync()).Id;

        var result = await BuildController().DeletePayment(paymentId);

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(0, await _db.MolliePayments.CountAsync());
    }

    [Fact]
    public async Task MollieWebhook_MissingId_ReturnsBadRequest()
    {
        var form = new FormCollection(new Dictionary<string, StringValues>());
        var ctx = new DefaultHttpContext();
        ctx.Features.Set<IFormFeature>(new FormFeature(form));

        var result = await BuildController(httpContext: ctx).MollieWebhook();
        Assert.IsType<BadRequestResult>(result);
    }

    [Fact]
    public async Task MollieWebhook_UnknownPayment_ReturnsOk()
    {
        var form = new FormCollection(new Dictionary<string, StringValues> { { "id", "tr_unknown" } });
        var ctx = new DefaultHttpContext();
        ctx.Features.Set<IFormFeature>(new FormFeature(form));

        _mollieMock.Setup(m => m.GetWebhookPaymentAsync("tr_unknown")).ReturnsAsync((MollieWebhookPayment?)null);

        var result = await BuildController(httpContext: ctx).MollieWebhook();
        Assert.IsType<OkResult>(result);
        _mollieMock.Verify(m => m.GetPaymentStatusAsync(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task MollieWebhook_PaidAttempt_MarksPaymentLinkPaid()
    {
        _db.Users.Add(new User { Id = 2, Email = "wh2@test.com", Name = "P", GoogleId = "g2", Role = UserRole.Base });
        _db.MolliePayments.Add(new MolliePayment
        {
            AppUserId = 2,
            Year = 2024,
            Month = 3,
            MolliePaymentId = "pl_link",
            CheckoutUrl = "https://payment-links.mollie.com/payment/link",
            Amount = 1.20m,
            Status = "open"
        });
        await _db.SaveChangesAsync();

        var description = $"Charging invoice {InvoiceNumbers.Format(2024, 3, 2, 1)} – P – March 2024";
        _mollieMock.Setup(m => m.GetWebhookPaymentAsync("tr_attempt"))
            .ReturnsAsync(new MollieWebhookPayment("paid", description));

        var form = new FormCollection(new Dictionary<string, StringValues> { { "id", "tr_attempt" } });
        var ctx = new DefaultHttpContext();
        ctx.Features.Set<IFormFeature>(new FormFeature(form));

        var result = await BuildController(httpContext: ctx).MollieWebhook();
        Assert.IsType<OkResult>(result);

        var payment = await _db.MolliePayments.SingleAsync();
        Assert.Equal("paid", payment.Status);
        Assert.Equal("pl_link", payment.MolliePaymentId);
    }

    [Fact]
    public async Task MollieWebhook_ExpiredAttempt_LeavesPaymentLinkOpen()
    {
        _db.MolliePayments.Add(new MolliePayment
        {
            AppUserId = 2,
            Year = 2024,
            Month = 3,
            MolliePaymentId = "pl_link",
            CheckoutUrl = "https://payment-links.mollie.com/payment/link",
            Amount = 1.20m,
            Status = "open"
        });
        await _db.SaveChangesAsync();

        var description = $"Charging invoice {InvoiceNumbers.Format(2024, 3, 2, 1)} – P – March 2024";
        _mollieMock.Setup(m => m.GetWebhookPaymentAsync("tr_expired_attempt"))
            .ReturnsAsync(new MollieWebhookPayment("expired", description));

        var form = new FormCollection(new Dictionary<string, StringValues> { { "id", "tr_expired_attempt" } });
        var ctx = new DefaultHttpContext();
        ctx.Features.Set<IFormFeature>(new FormFeature(form));

        var result = await BuildController(httpContext: ctx).MollieWebhook();
        Assert.IsType<OkResult>(result);

        var payment = await _db.MolliePayments.SingleAsync();
        Assert.Equal("open", payment.Status);
        _mollieMock.Verify(m => m.GetPaymentStatusAsync(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task MollieWebhook_UpdatesPaymentStatus()
    {
        _db.Users.Add(new User { Id = 1, Email = "wh@test.com", Name = "Wh", GoogleId = "g1", Role = UserRole.Base });
        _db.MolliePayments.Add(new MolliePayment
        {
            AppUserId = 1,
            Year = 2024,
            Month = 6,
            MolliePaymentId = "tr_wh",
            CheckoutUrl = "https://c",
            Amount = 3,
            Status = "open"
        });
        await _db.SaveChangesAsync();

        _mollieMock.Setup(m => m.GetPaymentStatusAsync("tr_wh")).ReturnsAsync("paid");

        var form = new FormCollection(new Dictionary<string, StringValues> { { "id", "tr_wh" } });
        var ctx = new DefaultHttpContext();
        ctx.Features.Set<IFormFeature>(new FormFeature(form));

        var result = await BuildController(httpContext: ctx).MollieWebhook();
        Assert.IsType<OkResult>(result);

        var p = await _db.MolliePayments.FirstAsync();
        Assert.Equal("paid", p.Status);
    }

    private async Task SeedCombinedInvoiceUserAsync(int appUserId = 2)
    {
        _db.Users.Add(new User { Id = appUserId, Email = "combined@test.com", Name = "Combined User", GoogleId = "gc", Role = UserRole.Base });
        var cid = await AddChargeCardAsync("combined-inv");
        _db.UserChargeCards.Add(new UserChargeCard { UserId = appUserId, ChargeCardId = cid });
        var april = new DateTime(2026, 4, 10, 10, 0, 0, DateTimeKind.Utc);
        _db.ChargingSessions.Add(TestData.Session(cid, 1, april, april.AddHours(1), 10));
        _db.EnergyPrices.Add(new EnergyPrice { Year = 2026, Month = 4, PricePerKwh = 0.25m });
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task GetCombinedInvoices_NonAdmin_ReturnsForbid()
    {
        await SeedAdminAsync();
        var regular = new User { Id = 2, Email = "u@test.com", Name = "U", GoogleId = "g2", Role = UserRole.Base };
        _db.Users.Add(regular);
        await _db.SaveChangesAsync();

        var result = await BuildController(userId: "2").GetCombinedInvoices(2026, 4, 2026, 5, CancellationToken.None);
        Assert.IsType<ForbidResult>(result);
    }

    [Fact]
    public async Task GetCombinedInvoices_Admin_ReturnsUsers()
    {
        await SeedAdminAsync();
        await SeedCombinedInvoiceUserAsync();

        var result = await BuildController().GetCombinedInvoices(2026, 4, 2026, 5, CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(result);
        var json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal("April – Mei 2026", doc.RootElement.GetProperty("PeriodLabel").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("Users").GetArrayLength());
    }

    [Fact]
    public async Task GenerateCombinedInvoicePdf_WithSessions_ReturnsPdfFile()
    {
        await SeedAdminAsync();
        await SeedCombinedInvoiceUserAsync();
        _pdfMock.Setup(p => p.GenerateInvoicePdf(It.IsAny<InvoiceData>())).Returns(new byte[] { 0x25, 0x50, 0x44, 0x46 });

        var result = await BuildController().GenerateCombinedInvoicePdf(2, 2026, 4, 2026, 5, CancellationToken.None);

        var file = Assert.IsType<FileContentResult>(result);
        Assert.Equal("application/pdf", file.ContentType);
        _pdfMock.Verify(p => p.GenerateInvoicePdf(It.Is<InvoiceData>(d => d.UsePaymentRequestNotice)), Times.Once);
    }

    [Fact]
    public async Task GenerateCombinedInvoicePdf_NoSessions_ReturnsNotFound()
    {
        await SeedAdminAsync();

        var result = await BuildController().GenerateCombinedInvoicePdf(99, 2026, 4, 2026, 5, CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(result);
    }
}
