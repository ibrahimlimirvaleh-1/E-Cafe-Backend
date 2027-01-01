using System.Globalization;
using System.Text;
using ECafe.Application.DTOs.Dashboard;
using ECafe.Domain.Constants;
using ECafe.Domain.Enums;
using ECafe.Domain.Policies;

namespace ECafe.Application.Mappings;

public static class DashboardReportCsvMapper
{
    /// <summary>Hesabatı CSV-yə çevirir; dəqiq vaxt sütunlarını yalnız açıq aralıqla istənmiş ixraca əlavə edir.</summary>
    public static DashboardReportFile Map(DashboardReportResponse report, bool includeEffectiveWindow = false)
    {
        if (!DashboardReportCatalog.TryGet(report.Kind, out var definition))
            throw new ArgumentException("Unsupported report kind.", nameof(report));
        var csv = new StringBuilder();
        var context = new object?[] { report.Kind, report.TimeZone, report.From, report.To,
            definition.UsesPaymentMode ? report.PaymentMode : DashboardFilterCodes.PaymentMode.NotApplicable, report.DayStartHour };
        var headings = new[] { "report_kind", "time_zone", "period_from", "period_to", "payment_mode", "day_start_hour" };
        if (includeEffectiveWindow && report.EffectiveWindow is { } window)
        {
            headings = [.. headings, "period_start_utc", "period_end_utc_exclusive"];
            context = [.. context, window.StartUtc, window.EndUtc];
        }
        if (definition.Kind == DashboardReportKind.ProductSales)
        {
            headings = [.. headings, "product_view"];
            context = [.. context, report.ProductView == DashboardFilterCodes.ProductView.NeverSold ? "never-sold-all-time" : "period-sales"];
        }
        switch (definition.Kind)
        {
            case DashboardReportKind.Orders:
                WriteOrders(csv, headings, context, report.Orders);
                break;
            case DashboardReportKind.Reservations:
                WriteReservations(csv, headings, context, report.Reservations);
                break;
            case DashboardReportKind.Payments:
                WritePayments(csv, headings, context, report.Payments);
                break;
            default:
                if (report.Detail == null) throw new ArgumentException("Unsupported report kind.", nameof(report));
                WriteDetail(csv, headings, context, report.Detail);
                break;
        }
        var content = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        var mode = definition.UsesPaymentMode ? "-" + report.PaymentMode : "";
        var view = report.ProductView == DashboardFilterCodes.ProductView.NeverSold ? "-never-sold" : "";
        return new(content, $"ecafe-{report.Kind}{view}-{report.From:yyyy-MM-dd}-{report.To:yyyy-MM-dd}{mode}.csv");
    }

    /// <summary>Sifariş ixracının sabit sütun sırasını və snapshot qiymətlərini qoruyur; ümumi təhlükəsiz yazı funksiyasından istifadə edir.</summary>
    private static void WriteOrders(StringBuilder csv, IEnumerable<string> headings, IEnumerable<object?> context, IEnumerable<DashboardOrderReportRow> rows)
    {
        Append(csv, headings.Concat(["order_id", "restaurant_id", "restaurant", "table", "session_id", "source_id", "status_id", "opened_at_utc", "sent_to_kitchen_at_utc", "served_at_utc", "item_quantity", "item_subtotal_azn", "confirmed_amount_azn"]));
        foreach (var row in rows)
            Append(csv, context.Concat([row.Id, row.RestaurantId, row.RestaurantName, row.TableName, row.TableSessionId,
                row.SourceId, row.StatusId, row.OpenedAtUtc, row.SentToKitchenAtUtc, row.ServedAtUtc, row.ItemQuantity, row.ItemSubtotal, row.ConfirmedAmount]));
    }

    /// <summary>Rezervasiya ixracında tələb olunan depoziti faktiki pul daxilolması ilə qarışdırmadan saxlayır.</summary>
    private static void WriteReservations(StringBuilder csv, IEnumerable<string> headings, IEnumerable<object?> context, IEnumerable<DashboardReservationReportRow> rows)
    {
        Append(csv, headings.Concat(["reservation_id", "restaurant_id", "restaurant", "table", "status_id", "reserved_at_utc", "people_count", "requested_deposit_azn", "arrived_at_utc", "seated_at_utc"]));
        foreach (var row in rows)
            Append(csv, context.Concat([row.Id, row.RestaurantId, row.RestaurantName, row.TableName, row.StatusId,
                row.ReservedAtUtc, row.PeopleCount, row.DepositAmount, row.ArrivedAtUtc, row.SeatedAtUtc]));
    }

    /// <summary>Ödəniş hadisəsini üsul, satış ofisiantı və ilkin qeydçi sütunları ilə, provayder rekviziti olmadan ixrac edir.</summary>
    private static void WritePayments(StringBuilder csv, IEnumerable<string> headings, IEnumerable<object?> context, IEnumerable<DashboardPaymentReportRow> rows)
    {
        Append(csv, headings.Concat(["event_id", "event", "restaurant_id", "restaurant", "occurred_at_utc", "amount_azn", "purpose", "reservation_id", "session_id", "status_id", "is_test", "payment_method_id", "sales_waiter_ids", "recorded_by_user_id"]));
        foreach (var row in rows)
            Append(csv, context.Concat([row.Id, row.Event, row.RestaurantId, row.RestaurantName, row.OccurredAtUtc,
                row.Amount, row.Purpose, row.ReservationId, row.TableSessionId, row.StatusId, row.IsTest,
                row.PaymentMethodId, string.Join(';', row.SalesWaiterUserIds ?? []), row.RecordedByUserId]));
    }

    /// <summary>Metadata əsaslı hesabatları eyni tipli hüceyrələrdən yazır; hər hesabat üçün yeni strategiya sinfi tələb etmir.</summary>
    private static void WriteDetail(StringBuilder csv, IEnumerable<string> headings, IEnumerable<object?> context, DashboardReportDetail detail)
    {
        Append(csv, headings.Concat(detail.Columns.Select(column => column.Key)));
        foreach (var row in detail.Rows)
            Append(csv, context.Concat(row.Cells.Select((cell, index) => DetailValue(cell, detail.Columns[index].Key))));
    }

    /// <summary>Faiz məbləğində kəsr qəpiyi saxlayır, CSV-də eyni dəyəri 2–6 kəsr mərtəbəsi ilə rəqəm kimi verir.</summary>
    private static object? DetailValue(DashboardReportCell cell, string key)
    {
        if (cell.Number is decimal amount)
        {
            if (key is "feeAmount" or "commissionAdjustment" && decimal.Round(amount, 6) == amount)
                return decimal.Parse(amount.ToString("0.00####", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            return amount;
        }
        return cell.Utc.HasValue ? cell.Utc.Value : cell.Text;
    }

    /// <summary>CSV sətrində hər xananı ayrıca qaçırır; vergül, dırnaq və yeni sətrin struktur pozmasına yol vermir.</summary>
    private static void Append(StringBuilder csv, IEnumerable<object?> values)
        => csv.AppendJoin(',', values.Select(Cell)).Append("\r\n");

    /// <summary>Etibarsız mətnin elektron cədvəldə formul kimi işləməsini bloklayır; rəqəm və UTC tarixlərini sabit formatda saxlayır.</summary>
    private static string Cell(object? value)
    {
        var text = value switch
        {
            null => "",
            DateTime time => DateTime.SpecifyKind(time, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture),
            DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            bool flag => flag ? "true" : "false",
            IFormattable formatted => formatted.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? ""
        };
        if (value is string)
        {
            var index = 0;
            while (index < text.Length && (char.IsWhiteSpace(text[index]) || char.IsControl(text[index]) ||
                char.GetUnicodeCategory(text[index]) == UnicodeCategory.Format)) index++;
            if (index < text.Length && text[index] is '=' or '+' or '-' or '@') text = "'" + text;
        }
        return "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
