namespace GamaEdtech.Application.Service
{
    using System;
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.ContentPurchase;
    using GamaEdtech.Data.Dto.Practice;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// The theme shop. Free and earned themes cost nothing; a premium theme is pay-once content
    /// (<see cref="PurchasableContentType.PracticeTheme"/>, plan quota first, then points) and is open to anyone with an
    /// active plan. See docs/business/practice-game.md, "Themes".
    /// </summary>
    public sealed partial class PracticeService
    {
        public async Task<ResultData<IReadOnlyList<PracticeThemeDto>>> GetThemesAsync(long userId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var player = await uow.GetRepository<PracticePlayer>().GetManyQueryable(t => t.UserId == userId).FirstOrDefaultAsync();
                return new(OperationResult.Succeeded) { Data = await BuildThemesAsync(uow, userId, player) };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<PracticeThemeDto>> PurchaseThemeAsync(long userId, [NotNull] string code)
        {
            try
            {
                if (PracticeRules.FindTheme(code) is not { Kind: PracticeRules.ThemeKind.Premium } theme)
                {
                    return NotValid<PracticeThemeDto>("ThemeNotForSale");
                }

                var request = new ContentPurchaseRequestDto
                {
                    UserId = userId,
                    ContentType = PurchasableContentType.PracticeTheme,
                    ContentId = theme.Id,
                    Variant = string.Empty,
                    Points = theme.Price,
                    SpendContentType = ContentType.PracticeTheme,
                };
                var charge = await contentPurchaseService.Value.ChargeAsync(request);
                if (charge.OperationResult is not OperationResult.Succeeded || charge.Data is null)
                {
                    return new(charge.OperationResult) { Errors = charge.Errors ?? [new() { Message = Localizer.Value["ThemePurchaseRefused"] },] };
                }

                if (!charge.Data.AlreadyPurchased)
                {
                    // Nothing to deliver but ownership: the purchase row is the theme.
                    _ = await contentPurchaseService.Value.CompletePurchaseAsync(request, charge.Data);
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var player = await uow.GetRepository<PracticePlayer>().GetManyQueryable(t => t.UserId == userId).FirstOrDefaultAsync();
                var themes = await BuildThemesAsync(uow, userId, player);
                return new(OperationResult.Succeeded) { Data = themes.First(t => t.Code == theme.Code) };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> EquipThemeAsync(long userId, [NotNull] string code)
        {
            try
            {
                if (PracticeRules.FindTheme(code) is not { } theme)
                {
                    return NotValid<bool>("ThemeNotFound");
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var player = await GetOrCreatePlayerAsync(uow, userId, DateTimeOffset.UtcNow);
                var themes = await BuildThemesAsync(uow, userId, player);
                if (!themes.First(t => t.Code == theme.Code).Unlocked)
                {
                    return NotValid<bool>("ThemeLocked");
                }

                player.Theme = theme.Code;
                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        private static async Task<IReadOnlyList<PracticeThemeDto>> BuildThemesAsync(IUnitOfWork uow, long userId, PracticePlayer? player)
        {
            var now = DateTimeOffset.UtcNow;
            var owned = await uow.GetRepository<ContentPurchase>()
                .GetManyQueryable(t => t.UserId == userId && t.ContentType == PurchasableContentType.PracticeTheme)
                .Select(t => t.ContentId).ToListAsync();
            var subscribed = await HasActivePlanAsync(uow, userId, now);
            var level = PracticeRules.LevelOf(player?.Xp ?? 0);
            var longest = player?.LongestStreak ?? 0;
            var equipped = player?.Theme ?? PracticeRules.Themes[0].Code;
            return [.. PracticeRules.Themes.Select(t =>
            {
                var bought = owned.Contains(t.Id);
                return new PracticeThemeDto
                {
                    Code = t.Code,
                    Name = t.Name,
                    Kind = t.Kind.ToString().ToLowerInvariant(),
                    RequiredLevel = t.RequiredLevel,
                    RequiredStreak = t.RequiredStreak,
                    Price = t.Price,
                    Owned = bought,
                    IncludedInPlan = t.Kind == PracticeRules.ThemeKind.Premium && subscribed,
                    Unlocked = PracticeRules.IsUnlocked(t, level, longest, bought, subscribed),
                    Equipped = t.Code == equipped,
                };
            })];
        }

        /// <summary>An active, unexpired subscription to any plan: premium themes come with it.</summary>
        private static Task<bool> HasActivePlanAsync(IUnitOfWork uow, long userId, DateTimeOffset now) =>
            uow.GetRepository<UserSubscription>().AnyAsync(t => t.UserId == userId && t.Status == UserSubscriptionStatus.Active
                && (t.ExpirationDate == null || t.ExpirationDate > now));
    }
}
