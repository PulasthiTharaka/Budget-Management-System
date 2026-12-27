using System.Globalization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Common;
using TripFundPro.Domain.Common;
using TripFundPro.Domain.Enums;

namespace TripFundPro.WebUI.Services;

/// <summary>Formatting and error helpers shared by the Razor components.</summary>
public static class Ui
{
    private static readonly CultureInfo Num = CultureInfo.InvariantCulture;

    public static string Money(decimal value, string currency) => $"{currency} {value.ToString("#,##0.00", Num)}";
    public static string Amount(decimal value) => value.ToString("#,##0.00", Num);
    public static string Date(DateOnly d) => d.ToString("dd MMM yyyy", Num);
    public static string ShortDate(DateOnly d) => d.ToString("dd MMM", Num);

    public static string DateRange(DateOnly start, DateOnly? end) =>
        end is { } e && e != start ? $"{Date(start)} – {Date(e)}" : Date(start);

    public static string NetClass(decimal net) => net > 0 ? "text-success" : net < 0 ? "text-danger" : "text-body-secondary";

    public static string NetText(decimal net, string currency) =>
        net > 0 ? $"gets {Money(net, currency)}" : net < 0 ? $"owes {Money(-net, currency)}" : "settled";

    public static string StatusBadge(EventStatus s) => s switch
    {
        EventStatus.Planning => "text-bg-secondary",
        EventStatus.Active => "text-bg-success",
        EventStatus.Settling => "text-bg-warning",
        EventStatus.Closed => "text-bg-dark",
        _ => "text-bg-danger",
    };

    public static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "?",
            1 => parts[0][..1].ToUpperInvariant(),
            _ => (parts[0][..1] + parts[^1][..1]).ToUpperInvariant(),
        };
    }

    public static string FileSize(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / 1024d / 1024d:0.0} MB" : $"{Math.Max(1, bytes / 1024)} KB";

    /// <summary>Turns an exception from an application service into a message that is safe to show the user.</summary>
    public static string ErrorMessage(Exception ex) => ex switch
    {
        ValidationException v => string.Join(" ", v.Errors.Select(e => e.ErrorMessage).Distinct()),
        DomainException or ForbiddenException or NotFoundException or ConflictException => ex.Message,
        DbUpdateConcurrencyException => "Someone else changed this record. Close the form and try again.",
        _ => "Something went wrong. Please try again.",
    };

    public static readonly string[] AcceptedReceiptTypes = ["image/jpeg", "image/png", "image/webp", "image/heic", "application/pdf"];
    public const long MaxReceiptBytes = 10 * 1024 * 1024;

    /// <summary>Why a chosen file cannot be used as a receipt, or null when it can.</summary>
    public static string? ReceiptProblem(string name, long size, string contentType) =>
        size > MaxReceiptBytes ? $"{name} is larger than 10 MB."
        : !AcceptedReceiptTypes.Contains(contentType) ? $"{name} is not an image or PDF."
        : null;
}
