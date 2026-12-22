using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;

namespace Gunwright;

[Injectable(TypePriority = OnLoadOrder.Routers - 1)]
public class GunwrightAssortRouter(
    JsonUtil jsonUtil,
    GunwrightRefresher refresher,
    ProfileHelper profileHelper,
    TradersTable tradersTable,
    ICloner cloner,
    ISptLogger<GunwrightAssortRouter> logger
) : DynamicRouter(
    jsonUtil,
    [
        new RouteAction<EmptyRequestData>(
            "/client/trading/api/getTraderAssort/",
            async (url, info, sessionID, output, cancellationToken) =>
            {
                var path = url.Split('?')[0];
                var traderId = path[(path.LastIndexOf('/') + 1)..];

                // Refresh() takes its own lock, so no external lock is needed here
                if (traderId == refresher.GetTraderIdString() && refresher.CanRefresh())
                {
                    refresher.Refresh(traderId);
                }

                if (traderId != refresher.GetTraderIdString())
                {
                    return RequireOutput(output);
                }

                var traderMongoId = new MongoId(traderId);
                if (!tradersTable.TryGetValue(traderMongoId, out var traderData))
                {
                    logger.Error($"[Gunwright]: Could not load trader assort for {traderId}");
                    throw new InvalidOperationException($"Could not load trader assort for {traderId}");
                }

                var pmcProfile = profileHelper.GetPmcProfile(sessionID);
                if (pmcProfile is null)
                {
                    logger.Error($"[Gunwright]: Could not load PMC profile for trader assort request {sessionID}");
                    throw new InvalidOperationException($"Could not load PMC profile for trader assort request {sessionID}");
                }

                var assort = cloner.Clone(traderData.Assort);
                if (assort is null)
                {
                    logger.Error($"[Gunwright]: Could not clone trader assort for {traderId}");
                    throw new InvalidOperationException($"Could not clone trader assort for {traderId}");
                }

                var loyaltyLevel = pmcProfile.TradersInfo?
                    .GetValueOrDefault(traderMongoId)?
                    .LoyaltyLevel ?? 1;
                var removedOffers = StripOffersAboveLoyaltyLevel(assort, loyaltyLevel);
                logger.Debug(
                    $"[Gunwright]: Returning {assort.Items.Count} assort items at LL{loyaltyLevel}; removed {removedOffers} locked offers");

                return jsonUtil.Serialize(assort)
                    ?? throw new InvalidOperationException($"Could not serialize trader assort for {traderId}");
            }
        ),
    ]
)
{
    private static string RequireOutput(string? output)
    {
        return output ?? throw new InvalidOperationException("Trader assort response was not available");
    }

    private static int StripOffersAboveLoyaltyLevel(TraderAssort assort, int loyaltyLevel)
    {
        var lockedOffers = assort.LoyalLevelItems
            .Where(offer => offer.Value > loyaltyLevel)
            .Select(offer => offer.Key)
            .ToHashSet();

        if (lockedOffers.Count == 0)
        {
            return 0;
        }

        var itemsToRemove = lockedOffers
            .Select(offerId => offerId.ToString())
            .ToHashSet(StringComparer.Ordinal);
        var expanded = true;
        while (expanded)
        {
            expanded = false;
            foreach (var item in assort.Items)
            {
                if (item.ParentId is { } parentId
                    && itemsToRemove.Contains(parentId.ToString())
                    && itemsToRemove.Add(item.Id.ToString()))
                {
                    expanded = true;
                }
            }
        }

        assort.Items.RemoveAll(item => itemsToRemove.Contains(item.Id.ToString()));
        foreach (var offerId in lockedOffers)
        {
            assort.BarterScheme.Remove(offerId);
            assort.LoyalLevelItems.Remove(offerId);
        }

        return lockedOffers.Count;
    }
}

[Injectable(TypePriority = OnLoadOrder.Routers - 1)]
public class GunwrightItemMovingRouter(
    JsonUtil jsonUtil,
    GunwrightRefresher refresher,
    ISptLogger<GunwrightItemMovingRouter> logger
) : StaticRouter(
    jsonUtil,
    [
        new RouteAction<ItemEventRouterRequest>(
            "/client/game/profile/items/moving",
            (url, info, sessionID, output, cancellationToken) =>
            {
                NotifyIfPurchaseFromTrader(info, refresher, logger);
                return ValueTask.FromResult(output);
            }
        ),
    ]
)
{
    private static void NotifyIfPurchaseFromTrader(
        ItemEventRouterRequest info,
        GunwrightRefresher refresher,
        ISptLogger<GunwrightItemMovingRouter> logger)
    {
        try
        {
            if (info.Data is not { Count: > 0 })
            {
                return;
            }

            var traderId = refresher.GetTraderIdString();
            if (string.IsNullOrEmpty(traderId))
            {
                return;
            }

            foreach (var evt in info.Data)
            {
                if (evt.ValueKind == JsonValueKind.Object
                    && evt.TryGetProperty("Action", out var actionEl)
                    && actionEl.GetString() == ItemEventActions.TRADING_CONFIRM
                    && evt.TryGetProperty("type", out var typeEl)
                    && typeEl.GetString() == "buy_from_trader"
                    && evt.TryGetProperty("tid", out var tidEl)
                    && tidEl.GetString() == traderId)
                {
                    RandomizePurchasedCrates(evt, refresher, logger);
                    logger.Debug(
                        $"[Gunwright]: Purchase detected from {traderId}, suppressing post-buy auto-refresh");
                    refresher.NotifyTrade();
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            logger.Error($"[Gunwright]: Failed to inspect item moving event: {ex}");
        }
    }

    private static void RandomizePurchasedCrates(
        JsonElement tradeEvent,
        GunwrightRefresher refresher,
        ISptLogger<GunwrightItemMovingRouter> logger)
    {
        if (!tradeEvent.TryGetProperty("items", out var items)
            || items.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var item in items.EnumerateArray())
        {
            string? offerId = null;
            if (item.ValueKind == JsonValueKind.String)
            {
                offerId = item.GetString();
            }
            else if (item.ValueKind == JsonValueKind.Object
                     && item.TryGetProperty("id", out var idElement)
                     && idElement.ValueKind == JsonValueKind.String)
            {
                offerId = idElement.GetString();
            }

            if (offerId is not null && refresher.TryRandomizeCrateOffer(offerId))
            {
                logger.Debug($"[Gunwright]: Randomized purchased crate offer {offerId}");
            }
        }
    }
}