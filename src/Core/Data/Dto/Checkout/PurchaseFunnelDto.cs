namespace GamaEdtech.Data.Dto.Checkout
{
    using System;
    using System.Collections.Generic;

    public sealed class PurchaseFunnelRequestDto
    {
        public DateOnly? StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
        public TimeZoneInfo? TimeZone { get; set; }
        public string? Country { get; set; }
        public string? Device { get; set; }
        public string? Platform { get; set; }
        public string? Channel { get; set; }
        public long? SubscriptionPlanId { get; set; }
    }

    /// <summary>One first-subscription checkout, as the report counts it.</summary>
    public sealed class CheckoutRowDto
    {
        public required long UserId { get; set; }
        public required DateTimeOffset CreationDate { get; set; }

        /// <summary>The money came in, including a payment refunded later.</summary>
        public bool Paid { get; set; }

        /// <summary>The customer submitted a card, paid or not.</summary>
        public bool TriedCard { get; set; }

        /// <summary>The checkout is closed and unpaid.</summary>
        public bool Failed { get; set; }

        /// <summary>Kept revenue in USD: zero for an unpaid or refunded payment.</summary>
        public decimal Usd { get; set; }

        public string? DeclineCode { get; set; }
        public string? Country { get; set; }
        public string? Device { get; set; }
        public string? Platform { get; set; }
        public string? Channel { get; set; }
        public string? Campaign { get; set; }
        public string? ContentType { get; set; }
        public long? ContentId { get; set; }
        public long? SubscriptionPlanId { get; set; }
        public string? PlanTitle { get; set; }
        public string? BillingInterval { get; set; }
    }

    /// <summary>People at each step. A person who opened five checkouts is one person; <see cref="Checkouts"/> counts all five.</summary>
    public sealed class FunnelCountsDto
    {
        public int Checkouts { get; set; }
        public int People { get; set; }
        public int TriedCard { get; set; }
        public int Paid { get; set; }

        /// <summary>Tried a card and never managed to pay in the range.</summary>
        public int CouldNotPay { get; set; }

        /// <summary>First payments only, in USD, without refunded ones.</summary>
        public decimal RevenueUsd { get; set; }
    }

    public sealed class FunnelGroupDto
    {
        /// <summary>The value grouped by; null when it wasn't recorded.</summary>
        public string? Key { get; set; }
        public string? Title { get; set; }
        public required FunnelCountsDto Counts { get; set; }

        /// <summary>The commonest decline code in this group.</summary>
        public string? TopDeclineCode { get; set; }

        /// <summary>Everything paid in the range (first payments, renewals and plan switches), in USD. Countries only.</summary>
        public decimal? TotalRevenueUsd { get; set; }
    }

    public sealed class FunnelContentDto
    {
        public required string ContentType { get; set; }
        public required long ContentId { get; set; }
        public string? Title { get; set; }
        public string? Board { get; set; }
        public required FunnelCountsDto Counts { get; set; }
    }

    public sealed class DeclineReasonDto
    {
        public required string Code { get; set; }
        public int People { get; set; }
        public IReadOnlyList<DeclineCountryDto> Countries { get; set; } = [];
    }

    public sealed class DeclineCountryDto
    {
        public string? Country { get; set; }
        public int People { get; set; }
    }

    public sealed class FunnelDayDto
    {
        public required DateOnly Date { get; set; }
        public int People { get; set; }
        public int Paid { get; set; }
    }

    public sealed class PurchaseFunnelDto
    {
        public DateTimeOffset From { get; set; }
        public DateTimeOffset ToExclusive { get; set; }
        public required FunnelCountsDto Totals { get; set; }

        /// <summary>The same number of days right before the range, with the same filters.</summary>
        public required FunnelCountsDto Previous { get; set; }

        /// <summary>Closed checkouts the gateway hasn't been asked about yet; their "tried a card" isn't known.</summary>
        public int NotChecked { get; set; }

        public IReadOnlyList<FunnelGroupDto> Countries { get; set; } = [];
        public IReadOnlyList<FunnelGroupDto> Devices { get; set; } = [];
        public IReadOnlyList<FunnelGroupDto> Platforms { get; set; } = [];
        public IReadOnlyList<FunnelGroupDto> Channels { get; set; } = [];
        public IReadOnlyList<FunnelGroupDto> Campaigns { get; set; } = [];
        public IReadOnlyList<FunnelGroupDto> Plans { get; set; } = [];
        public IReadOnlyList<FunnelGroupDto> Boards { get; set; } = [];
        public IReadOnlyList<FunnelContentDto> Content { get; set; } = [];
        public IReadOnlyList<DeclineReasonDto> DeclineReasons { get; set; } = [];
        public IReadOnlyList<FunnelDayDto> Daily { get; set; } = [];
    }
}
