using beinx.db.Services;
using Microsoft.EntityFrameworkCore;
using SqliteWasmBlazor;
using SqliteWasmBlazor.Crypto.Extensions;
using SqliteWasmBlazor.Crypto.Configuration;
using beinx.shared;
using beinx.shared.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using pax.XRechnung.NET.AnnotatedDtos;

namespace beinx.db;

[System.Runtime.Versioning.SupportedOSPlatform("browser")]
public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddBeinxDbServices(this IServiceCollection services, string baseHref)
    {
        services.AddDbContextFactory<BeInXDbContext>(options =>
            options.UseSqliteWasm(new SqliteWasmConnection("Data Source=" + BeInXDbContext.FileName)));
        services.AddSqliteWasm(o => o.BaseHref = baseHref);
        services.AddSqliteWasmDbContext<BeInXDbContext>();
        services.AddSqliteWasmBlazorCrypto(
            configurePrf: p => { p.RpName = "BeInX"; p.Salt = "BeInX/passkey/v1"; },
            configureCache: c => c.Strategy = KeyCacheStrategy.SESSION,
            configure: o => o.BaseHref = baseHref);
        services.AddScoped<InvoiceStore>();
        services.AddScoped<DraftCoordinator>();
        services.AddScoped<StorageSession>();
        services.AddScoped<IStorageSession>(sp => sp.GetRequiredService<StorageSession>());
        services.AddScoped<IDraftReader, DraftReader>();
        services.AddScoped<IConfigService, ConfigService>();
        services.AddScoped<IPaymentsRepository, PaymentsRepository>();
        services.AddScoped<IDraftRepository<BlazorPaymentAnnotationDto>>(sp =>
            (IDraftRepository<BlazorPaymentAnnotationDto>)sp.GetRequiredService<IPaymentsRepository>());

        // Seller repository and draft
        services.AddScoped<ISellerRepository, SellerRepository>();
        services.AddScoped<IDraftRepository<SellerAnnotationDto>>(sp =>
            (IDraftRepository<SellerAnnotationDto>)sp.GetRequiredService<ISellerRepository>());

        // Buyer repository and draft
        services.AddScoped<IBuyerRepository, BuyerRepository>();
        services.AddScoped<IDraftRepository<BlazorBuyerAnnotationDto>>(sp =>
            (IDraftRepository<BlazorBuyerAnnotationDto>)sp.GetRequiredService<IBuyerRepository>());

        services.AddScoped<IInvoiceRepository, InvoiceRepository>();
        services.AddScoped<IDraftRepository<InvoiceDtoInfo>>(sp =>
            (IDraftRepository<InvoiceDtoInfo>)sp.GetRequiredService<IInvoiceRepository>());

        services.AddScoped<IInvoiceService, InvoiceService>();
        return services;
    }
}
