namespace GamaEdtech.Data.Dto.Checkout
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>How the purchase funnel counts. Pure, so the rules are tested without a database. See docs/business/purchase-funnel.md.</summary>
    public static class PurchaseFunnelRules
    {
        public static FunnelCountsDto Count(IReadOnlyCollection<CheckoutRowDto> rows)
        {
            ArgumentNullException.ThrowIfNull(rows);

            var paid = rows.Where(t => t.Paid).Select(t => t.UserId).ToHashSet();
            // Paying means a card was tried, also before the gateway has been asked about that checkout.
            var tried = rows.Where(t => t.TriedCard || t.Paid).Select(t => t.UserId).ToHashSet();
            return new()
            {
                Checkouts = rows.Count,
                People = rows.Select(t => t.UserId).Distinct().Count(),
                TriedCard = tried.Count,
                Paid = paid.Count,
                CouldNotPay = tried.Count(t => !paid.Contains(t)),
                RevenueUsd = rows.Sum(t => t.Usd),
            };
        }

        /// <summary>Groups by a value, the groups with the most people first.</summary>
        public static IReadOnlyList<FunnelGroupDto> Group(IReadOnlyCollection<CheckoutRowDto> rows, Func<CheckoutRowDto, string?> key, Func<CheckoutRowDto, string?>? title = null) =>
            [.. rows.GroupBy(key)
                .Select(g => new FunnelGroupDto
                {
                    Key = g.Key,
                    Title = title is null ? null : title(g.First()),
                    Counts = Count([.. g]),
                    TopDeclineCode = Declines([.. g]) is [var top, ..] ? top.Code : null,
                })
                .OrderByDescending(t => t.Counts.People).ThenByDescending(t => t.Counts.Paid).ThenBy(t => t.Key, StringComparer.Ordinal)];

        /// <summary>Why people who never paid were refused. Someone refused twice for the same reason counts once; someone who paid in the end doesn't count.</summary>
        public static IReadOnlyList<DeclineReasonDto> Declines(IReadOnlyCollection<CheckoutRowDto> rows)
        {
            ArgumentNullException.ThrowIfNull(rows);

            var paid = rows.Where(t => t.Paid).Select(t => t.UserId).ToHashSet();
            return [.. rows.Where(t => t.DeclineCode is not null && !paid.Contains(t.UserId))
                .GroupBy(t => t.DeclineCode!)
                .Select(g => new DeclineReasonDto
                {
                    Code = g.Key,
                    People = g.Select(t => t.UserId).Distinct().Count(),
                    Countries = [.. g.GroupBy(t => t.Country)
                        .Select(c => new DeclineCountryDto { Country = c.Key, People = c.Select(t => t.UserId).Distinct().Count() })
                        .OrderByDescending(t => t.People).ThenBy(t => t.Country, StringComparer.Ordinal)
                        .Take(5)],
                })
                .OrderByDescending(t => t.People).ThenBy(t => t.Code, StringComparer.Ordinal)];
        }
    }
}
