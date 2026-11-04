using Azure.Storage.Blobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using QuestPDF.Infrastructure;
using TripFundPro.Application.Abstractions;
using TripFundPro.Application.Features.Reports;
using TripFundPro.Infrastructure.Identity;
using TripFundPro.Infrastructure.Persistence;
using TripFundPro.Infrastructure.Reports;
using TripFundPro.Infrastructure.Storage;

namespace TripFundPro.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers EF Core (SQL Server), file storage, report renderers and the user directory.
    /// The host registers ASP.NET Identity itself (cookie vs. JWT differ per host) using <see cref="AppDbContext"/>.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var connectionString = configuration.GetConnectionString("TripFundDb")
                               ?? throw new InvalidOperationException("Connection string 'TripFundDb' is not configured.");

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<AuditInterceptor>();

        // Scoped factory: the per-request/per-circuit AuditInterceptor (which needs ICurrentUser) is attached to every
        // context it creates. AppDbContext itself is also resolvable (Identity stores need it).
        services.AddDbContextFactory<AppDbContext>((sp, options) =>
        {
            options.UseSqlServer(connectionString, sql =>
            {
                sql.EnableRetryOnFailure(maxRetryCount: 5);
                sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
            });
            options.AddInterceptors(sp.GetRequiredService<AuditInterceptor>());
            if (environment.IsDevelopment()) options.EnableSensitiveDataLogging();
        }, ServiceLifetime.Scoped);
        services.TryAddScoped(sp => sp.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext());

        services.AddScoped<IAppDbContextFactory, AppDbContextFactory>();
        services.AddScoped<IUserDirectory, UserDirectory>();

        // File storage
        var storage = configuration.GetSection(FileStorageOptions.Section).Get<FileStorageOptions>() ?? new FileStorageOptions();
        if (string.Equals(storage.Provider, "AzureBlob", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(storage.AzureConnectionString))
                throw new InvalidOperationException("FileStorage:AzureConnectionString is required for the AzureBlob provider.");
            services.AddSingleton<IFileStorage>(new AzureBlobFileStorage(
                new BlobContainerClient(storage.AzureConnectionString, storage.AzureContainer)));
        }
        else
        {
            var root = Path.IsPathRooted(storage.LocalRootPath)
                ? storage.LocalRootPath
                : Path.Combine(environment.ContentRootPath, storage.LocalRootPath);
            services.AddSingleton<IFileStorage>(new LocalFileStorage(root));
        }

        // Reports. QuestPDF Community licence is free for organisations under USD 1M annual revenue;
        // switch to Professional/Enterprise if that does not apply to you.
        QuestPDF.Settings.License = LicenseType.Community;
        services.AddSingleton<IPdfReportRenderer, QuestPdfReportRenderer>();
        services.AddSingleton<IExcelReportRenderer, ClosedXmlReportRenderer>();

        return services;
    }
}
