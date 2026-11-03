using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace OetLearner.Api.Services;

/// <summary>
/// Everything the one-to-two page campaign summary prints. The figures are the same objects the report JSON and the CSV/Excel export are
/// built from (<see cref="DiscountReportSummary"/> and <see cref="DiscountFailedAttempts"/>), so the three can never disagree; the rest is
/// the campaign's own terms, already worded for an admin (UK time with GMT or BST).
/// </summary>
public sealed record DiscountCampaignSummaryModel(
    string Code,
    string Name,
    string Mode,
    string Offer,
    string Status,
    string ProductScope,
    IReadOnlyList<string> Products,
    int ProductsNotShown,
    string Starts,
    string Ends,
    string Uses,
    string PerCandidate,
    string MinimumOrder,
    string DateRange,
    string Filters,
    bool Truncated,
    int MaxRows,
    DiscountReportSummary Summary,
    DiscountFailedAttempts Failed,
    string GeneratedAt,
    string GeneratedBy);

/// <summary>Renders the campaign summary PDF (QuestPDF, Community licence, default Lato font: pure managed output, nothing stored).</summary>
public static class DiscountCampaignSummaryPdf
{
    private const string Ink = "#1F2937";
    private const string Grey = "#6B7280";
    private const string Brand = "#5B21B6";
    private const string Rule = "#E5E7EB";
    private const string HeadBackground = "#F3F4F6";
    private const string Warning = "#B45309";
    private const int TopProducts = 5;

    static DiscountCampaignSummaryPdf()
    {
        // QuestPDF Community licence is free for organisations under USD 1M ARR; accepted explicitly like the other PDF writers.
        QuestPDF.Settings.License = LicenseType.Community;
    }

    private static string Money(decimal amount, string currency)
        => $"{currency} {amount.ToString("N2", CultureInfo.InvariantCulture)}";

    public static byte[] Build(DiscountCampaignSummaryModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(34);
                page.DefaultTextStyle(text => text.FontSize(9.5f).FontFamily("Lato").FontColor(Ink));

                page.Header().Column(header =>
                {
                    header.Item().Text("Discount code campaign summary").FontSize(9).FontColor(Grey);
                    header.Item().Text($"{model.Code}: {model.Name}").FontSize(17).SemiBold().FontColor(Brand);
                    header.Item().PaddingTop(2).Text($"{model.Status}. {model.Offer}.").FontSize(10).FontColor(Ink);
                    header.Item().PaddingTop(6).LineHorizontal(1).LineColor(Brand);
                });

                page.Content().PaddingVertical(10).Column(body =>
                {
                    body.Spacing(11);

                    Section(body, "Campaign", section =>
                    {
                        Pair(section, "Code", model.Code);
                        Pair(section, "Campaign name", model.Name);
                        Pair(section, "Discount mode", model.Mode);
                        Pair(section, "Offer", model.Offer);
                        Pair(section, "Eligible products", model.ProductScope);
                        Pair(section, "Status", model.Status);
                    });

                    if (model.Products.Count > 0)
                    {
                        Section(body, "Selected products", section =>
                        {
                            section.Item().Text(string.Join("; ", model.Products)).FontSize(9);
                            if (model.ProductsNotShown > 0)
                            {
                                section.Item().Text($"and {model.ProductsNotShown} more (the full list is on the campaign page).").FontSize(8.5f).FontColor(Grey);
                            }
                        });
                    }

                    Section(body, "Schedule (UK time, Europe/London)", section =>
                    {
                        Pair(section, "Starts", model.Starts);
                        Pair(section, "Ends", model.Ends);
                    });

                    Section(body, "Usage limits and use counts", section =>
                    {
                        Pair(section, "Total uses", model.Uses);
                        Pair(section, "Per candidate", model.PerCandidate);
                        Pair(section, "Minimum order", model.MinimumOrder);
                    });

                    Section(body, "Results", section =>
                    {
                        Pair(section, "Report period", model.DateRange);
                        Pair(section, "Filters", model.Filters);
                        if (model.Truncated)
                        {
                            section.Item().Text($"This summary covers the newest {model.MaxRows} redemptions only; the limit is set in Admin > Settings > All backend tunables.")
                                .FontSize(8.5f).FontColor(Warning);
                        }

                        if (model.Summary.Totals.Count == 0)
                        {
                            section.Item().PaddingTop(3).Text("No redemptions in this period.");
                        }

                        foreach (var totals in model.Summary.Totals)
                        {
                            section.Item().PaddingTop(4).Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.RelativeColumn(1.1f);
                                    columns.RelativeColumn(1.1f);
                                    columns.RelativeColumn(1.4f);
                                    columns.RelativeColumn(1.4f);
                                    columns.RelativeColumn(1.4f);
                                });

                                table.Header(header =>
                                {
                                    foreach (var title in new[] { "Redemptions", "Confirmed orders", $"Gross sales ({totals.Currency})", $"Discount given ({totals.Currency})", $"Net revenue ({totals.Currency})" })
                                    {
                                        header.Cell().Background(HeadBackground).PaddingVertical(3).PaddingHorizontal(4).Text(title).FontSize(8.5f).SemiBold();
                                    }
                                });

                                table.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(4).PaddingHorizontal(4).Text(totals.Redemptions.ToString(CultureInfo.InvariantCulture));
                                table.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(4).PaddingHorizontal(4).Text(totals.ConfirmedOrders.ToString(CultureInfo.InvariantCulture));
                                table.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(4).PaddingHorizontal(4).Text(Money(totals.GrossOriginalSales, totals.Currency));
                                table.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(4).PaddingHorizontal(4).Text(Money(totals.TotalDiscountGiven, totals.Currency));
                                table.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(4).PaddingHorizontal(4).Text(Money(totals.NetSales, totals.Currency)).SemiBold();
                            });

                            section.Item().Text($"Not counted as sales: {totals.IncompleteOrders} not paid yet, {totals.RefundedOrders} refunded ({Money(totals.RefundedAmount, totals.Currency)}), {totals.ReleasedUses} given back.")
                                .FontSize(8.5f).FontColor(Grey);
                        }
                    });

                    var topProducts = model.Summary.ByProduct.Take(TopProducts).ToList();
                    if (topProducts.Count > 0)
                    {
                        Section(body, "Top products", section =>
                        {
                            section.Item().Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.RelativeColumn(3f);
                                    columns.RelativeColumn(0.8f);
                                    columns.RelativeColumn(1.3f);
                                    columns.RelativeColumn(1.3f);
                                    columns.RelativeColumn(1.3f);
                                });

                                table.Header(header =>
                                {
                                    foreach (var title in new[] { "Product", "Orders", "Gross", "Discount", "Net" })
                                    {
                                        header.Cell().Background(HeadBackground).PaddingVertical(3).PaddingHorizontal(4).Text(title).FontSize(8.5f).SemiBold();
                                    }
                                });

                                foreach (var product in topProducts)
                                {
                                    table.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(3).PaddingHorizontal(4).Text(string.IsNullOrWhiteSpace(product.Name) ? product.Code : product.Name);
                                    table.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(3).PaddingHorizontal(4).Text(product.Orders.ToString(CultureInfo.InvariantCulture));
                                    table.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(3).PaddingHorizontal(4).Text(Money(product.Gross, product.Currency));
                                    table.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(3).PaddingHorizontal(4).Text(Money(product.Discount, product.Currency));
                                    table.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(3).PaddingHorizontal(4).Text(Money(product.Net, product.Currency));
                                }
                            });
                        });
                    }

                    Section(body, "Failed code attempts", section =>
                    {
                        if (!model.Failed.Recording)
                        {
                            section.Item().Text("Recording of refused code entries is switched off in Admin > Settings > All backend tunables; the counts cover the time it was on.")
                                .FontSize(8.5f).FontColor(Warning);
                        }

                        if (model.Failed.ByReason.Count == 0)
                        {
                            section.Item().Text("No refused entries of this code in this period.");
                        }
                        else
                        {
                            section.Item().Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.RelativeColumn(4f);
                                    columns.RelativeColumn(1f);
                                });

                                table.Header(header =>
                                {
                                    header.Cell().Background(HeadBackground).PaddingVertical(3).PaddingHorizontal(4).Text("Reason").FontSize(8.5f).SemiBold();
                                    header.Cell().Background(HeadBackground).PaddingVertical(3).PaddingHorizontal(4).Text("Attempts").FontSize(8.5f).SemiBold();
                                });

                                foreach (var reason in model.Failed.ByReason)
                                {
                                    table.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(3).PaddingHorizontal(4).Text(reason.Label);
                                    table.Cell().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(3).PaddingHorizontal(4).Text(reason.Count.ToString(CultureInfo.InvariantCulture));
                                }

                                table.Cell().PaddingVertical(3).PaddingHorizontal(4).Text("Total for this code").SemiBold();
                                table.Cell().PaddingVertical(3).PaddingHorizontal(4).Text(model.Failed.Total.ToString(CultureInfo.InvariantCulture)).SemiBold();
                            });
                        }

                        section.Item().Text($"Unknown codes (typed codes that match no campaign, all codes in the same dates): {model.Failed.UnknownCodes}").FontSize(8.5f).FontColor(Grey);
                        if (model.Failed.Truncated)
                        {
                            section.Item().Text("Only the newest entries were counted by reason (the export limit).").FontSize(8.5f).FontColor(Warning);
                        }
                    });

                    body.Item().Text(model.Summary.Definition).FontSize(8).FontColor(Grey);
                });

                page.Footer().Row(footer =>
                {
                    footer.RelativeItem().Text($"Generated {model.GeneratedAt} by {model.GeneratedBy}. Times are UK time (GMT or BST).").FontSize(7.5f).FontColor(Grey);
                    footer.AutoItem().Text(text =>
                    {
                        text.Span("Page ").FontSize(7.5f);
                        text.CurrentPageNumber().FontSize(7.5f);
                        text.Span(" of ").FontSize(7.5f);
                        text.TotalPages().FontSize(7.5f);
                    });
                });
            });
        }).GeneratePdf();
    }

    private static void Section(ColumnDescriptor parent, string title, Action<ColumnDescriptor> content)
    {
        parent.Item().Column(section =>
        {
            section.Spacing(3);
            section.Item().Text(title).FontSize(11).SemiBold().FontColor(Brand);
            section.Item().LineHorizontal(0.6f).LineColor(Rule);
            content(section);
        });
    }

    private static void Pair(ColumnDescriptor section, string label, string value)
    {
        section.Item().Row(row =>
        {
            row.ConstantItem(120).Text(label).FontColor(Grey);
            row.RelativeItem().Text(string.IsNullOrWhiteSpace(value) ? "-" : value);
        });
    }
}
