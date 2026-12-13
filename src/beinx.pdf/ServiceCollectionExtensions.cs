using beinx.shared.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace beinx.pdf;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddPdfGenerator(this IServiceCollection services)
    {
        services.AddScoped<IPdfJsInterop, PdfJsInterop>();
        return services;
    }
}
