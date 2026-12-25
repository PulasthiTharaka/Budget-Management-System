using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TripFundPro.Application.Common;
using TripFundPro.Application.Features.Activity;
using TripFundPro.Application.Features.Advances;
using TripFundPro.Application.Features.Budgets;
using TripFundPro.Application.Features.Categories;
using TripFundPro.Application.Features.Events;
using TripFundPro.Application.Features.Expenses;
using TripFundPro.Application.Features.Members;
using TripFundPro.Application.Features.PaymentDetails;
using TripFundPro.Application.Features.Receipts;
using TripFundPro.Application.Features.Reports;
using TripFundPro.Application.Features.Settlements;
using TripFundPro.Application.Features.Sharing;
using TripFundPro.Application.Features.Sync;

namespace TripFundPro.Application;

public static class DependencyInjection
{
    /// <summary>Registers application services. Hosts must also register <c>ICurrentUser</c> and call <c>AddInfrastructure</c>.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);

        services.AddScoped<EventAccess>();
        services.AddScoped<IEventService, EventService>();
        services.AddScoped<IMemberService, MemberService>();
        services.AddScoped<IAdvanceService, AdvanceService>();
        services.AddScoped<IExpenseService, ExpenseService>();
        services.AddScoped<IReceiptService, ReceiptService>();
        services.AddScoped<ISettlementService, SettlementService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<ICategoryService, CategoryService>();
        services.AddScoped<ISyncService, SyncService>();
        services.AddScoped<IBudgetService, BudgetService>();
        services.AddScoped<IPaymentDetailService, PaymentDetailService>();
        services.AddScoped<IShareLinkService, ShareLinkService>();
        services.AddScoped<IPublicEventService, PublicEventService>();
        services.AddScoped<IActivityService, ActivityService>();
        return services;
    }
}
